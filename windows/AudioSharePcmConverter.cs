/*
   Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
*/

// Modified for OscumaAudio Share: C# adaptation of set_format from
// mkckr0/audio-share, server-core/src/win32/audio_manager_impl.cpp,
// commit 342751fe675367483170b002ec6054e243966dc0 (v0.3.4).
// Added validated native PCM decoding, a stereo channel matrix, bounded packet
// conversion and continuous WDL sinc resampling to the existing OAS1 format.
using System.Buffers.Binary;
using System.Numerics;
using NAudio.Dsp;
using NAudio.Wave;

namespace OscumaAudioShare;

/// <summary>Single-worker native PCM to OAS1 converter; no network or device I/O.</summary>
internal sealed class AudioSharePcmConverter
{
    private static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");
    private const int OutputRate = 48000;
    private readonly int channels, bits, bytesPerSample;
    private readonly bool floatingPoint;
    private readonly float[] left, right, output;
    private readonly Action<byte[]> deliver;
    private readonly WdlResampler? resampler;

    public int BlockAlign { get; }
    public int ChunkFrames { get; }

    public AudioSharePcmConverter(WaveFormat format, Action<byte[]> deliver)
    {
        ArgumentNullException.ThrowIfNull(format);
        this.deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
        channels = format.Channels;
        bits = format.BitsPerSample;
        if (format.SampleRate is < 8000 or > 192000 || channels is < 1 or > 8)
            throw new NotSupportedException("La captura admite de 8 a 192 kHz y de uno a ocho canales.");

        uint channelMask = 0;
        int validBits = bits;
        if (format is WaveFormatExtensible extensible)
        {
            if (extensible.SubFormat == FloatSubFormat) floatingPoint = true;
            else if (extensible.SubFormat != PcmSubFormat)
                throw new NotSupportedException("El endpoint no proporciona PCM ni IEEE float.");
            // NAudio 2.2.1 exposes SubFormat but not these two fields. Read its
            // public WAVEFORMATEX serialization, not private fields/reflection.
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                extensible.Serialize(writer);
            ReadOnlySpan<byte> bytes = stream.ToArray();
            if (bytes.Length < 44 || BinaryPrimitives.ReadInt16LittleEndian(bytes[20..]) < 22)
                throw new InvalidDataException("WAVEFORMATEXTENSIBLE incompleto.");
            validBits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[22..]);
            channelMask = BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]);
        }
        else if (format.Encoding == WaveFormatEncoding.IeeeFloat) floatingPoint = true;
        else if (format.Encoding != WaveFormatEncoding.Pcm)
            throw new NotSupportedException("El endpoint no proporciona PCM ni IEEE float.");

        if (floatingPoint ? bits != 32 : bits is not (8 or 16 or 24 or 32))
            throw new NotSupportedException("Profundidad de captura PCM no compatible.");
        if (validBits != 0 && (validBits > bits || (floatingPoint && validBits != 32)))
            throw new InvalidDataException("Bits válidos de captura incoherentes.");
        bytesPerSample = bits / 8;
        BlockAlign = checked(channels * bytesPerSample);
        if (format.BlockAlign != BlockAlign || format.AverageBytesPerSecond != checked(format.SampleRate * BlockAlign))
            throw new InvalidDataException("Alineación del formato de captura incoherente.");
        if (channelMask != 0 && BitOperations.PopCount(channelMask) != channels)
            throw new InvalidDataException("La máscara de altavoces no coincide con el número de canales.");

        (left, right) = BuildStereoMatrix(channels, channelMask);
        ChunkFrames = Math.Max(1, format.SampleRate / 50); // At most 20 ms per feed.
        int outputFrames = checked((int)Math.Ceiling(ChunkFrames * (double)OutputRate / format.SampleRate) + 128);
        output = new float[outputFrames * 2];
        if (format.SampleRate != OutputRate)
        {
            resampler = new WdlResampler();
            resampler.SetMode(false, 0, true, 64, 32);
            resampler.SetFeedMode(true);
            resampler.SetRates(format.SampleRate, OutputRate);
        }
    }

    public void Reset() => resampler?.Reset();

    public void Convert(ReadOnlySpan<byte> pcm, CancellationToken cancellation = default)
    {
        if (pcm.Length % BlockAlign != 0)
            throw new InvalidDataException("El paquete de captura termina a mitad de una muestra.");
        int frames = pcm.Length / BlockAlign;
        for (int consumed = 0; consumed < frames && !cancellation.IsCancellationRequested;)
        {
            int count = Math.Min(ChunkFrames, frames - consumed);
            Feed(pcm.Slice(consumed * BlockAlign, count * BlockAlign), count, false, cancellation);
            consumed += count;
        }
    }

    public void ConvertSilence(int frames, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        while (frames > 0 && !cancellation.IsCancellationRequested)
        {
            int count = Math.Min(ChunkFrames, frames);
            Feed(default, count, true, cancellation);
            frames -= count;
        }
    }

    private void Feed(ReadOnlySpan<byte> pcm, int frames, bool silent, CancellationToken cancellation)
    {
        float[] input = output;
        int inputOffset = 0;
        if (resampler != null)
        {
            int requested = resampler.ResamplePrepare(frames, 2, out input, out inputOffset);
            if (requested != frames) throw new InvalidOperationException("El remuestreador no aceptó el bloque completo.");
        }

        if (silent) Array.Clear(input, inputOffset, frames * 2);
        else
        {
            for (int frame = 0; frame < frames; frame++)
            {
                float l = 0, r = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    float value = Decode(pcm.Slice(frame * BlockAlign + channel * bytesPerSample, bytesPerSample));
                    l += value * left[channel];
                    r += value * right[channel];
                }
                input[inputOffset + frame * 2] = l;
                input[inputOffset + frame * 2 + 1] = r;
            }
        }

        // Exact input-driven feeds never signal EOF on a short network/device
        // block. WDL retains its sinc history and the unrendered tail across feeds.
        int available = resampler == null ? frames
            : resampler.ResampleOut(output, 0, frames, output.Length / 2, 2);
        for (int offset = 0; offset < available && !cancellation.IsCancellationRequested;)
        {
            int packetFrames = Math.Min(Protocol.DesktopBytes / 4, available - offset);
            byte[] packet = new byte[packetFrames * 4];
            for (int i = 0; i < packetFrames * 2; i++)
                BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i * 2), Quantize(output[offset * 2 + i]));
            if (!cancellation.IsCancellationRequested) deliver(packet);
            offset += packetFrames;
        }
    }

    private float Decode(ReadOnlySpan<byte> bytes)
    {
        if (floatingPoint)
        {
            float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
            return float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
        }
        return bits switch
        {
            8 => (bytes[0] - 128) / 128f,
            16 => BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768f,
            24 => ((bytes[0] << 8 | bytes[1] << 16 | bytes[2] << 24) >> 8) / 8388608f,
            32 => (float)(BinaryPrimitives.ReadInt32LittleEndian(bytes) / 2147483648d),
            _ => throw new InvalidOperationException("Formato de captura no validado.")
        };
    }

    private static short Quantize(float value)
    {
        if (!float.IsFinite(value)) return 0;
        return (short)Math.Clamp((int)MathF.Round(Math.Clamp(value, -1f, 1f) * 32768f), short.MinValue, short.MaxValue);
    }

    private static (float[] Left, float[] Right) BuildStereoMatrix(int channels, uint mask)
    {
        if (channels == 1) return ([1f], [1f]);
        if (mask == 0) mask = channels switch
        { 2 => 0x3, 3 => 0x7, 4 => 0x33, 5 => 0x37, 6 => 0x3f, 7 => 0x70f, 8 => 0x63f, _ => 0 };
        var left = new float[channels];
        var right = new float[channels];
        for (int channel = 0, bit = 0; bit < 32; bit++)
        {
            uint position = 1u << bit;
            if ((mask & position) == 0) continue;
            (left[channel], right[channel]) = position switch
            {
                0x1 => (1f, 0f), // Front left / right remain exact for stereo.
                0x2 => (0f, 1f),
                0x4 => (0.70710678f, 0.70710678f), // Center.
                0x8 => (0.5f, 0.5f), // LFE included at half gain.
                0x10 or 0x40 or 0x200 => (0.70710678f, 0f), // Rear/front-center/side left.
                0x20 or 0x80 or 0x400 => (0f, 0.70710678f),
                0x1000 or 0x8000 => (0.5f, 0f), // Height left / right.
                0x4000 or 0x20000 => (0f, 0.5f),
                _ => (0.5f, 0.5f) // Back/height center and unspecified speaker positions.
            };
            channel++;
        }
        // Preserve headroom for correlated full-scale multichannel input.
        float leftTotal = Math.Max(1f, left.Sum()), rightTotal = Math.Max(1f, right.Sum());
        for (int i = 0; i < channels; i++) { left[i] /= leftTotal; right[i] /= rightTotal; }
        return (left, right);
    }
}
