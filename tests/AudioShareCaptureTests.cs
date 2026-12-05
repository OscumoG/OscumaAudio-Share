using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.Wave;
using OscumaAudioShare;

internal static class AudioShareCaptureTests
{
    public static void Run()
    {
        PcmFormats();
        ChannelLayouts();
        ContinuousResampling();
        CaptureDrainAndRelease();
        InvalidFormatsAndPackets();
        Console.WriteLine("PASS Audio Share native PCM conversion, continuous sinc resampling, channel layouts, silent packets and capture release/cancellation (synthetic input)");
    }

    private static void PcmFormats()
    {
        foreach (int bits in new[] { 8, 16, 24, 32 })
        {
            float[] values = [-1f, 0.5f, 0f, -0.5f];
            byte[] result = Convert(new WaveFormat(48000, bits, 2), Encode(values, bits, false));
            Check.That(ReadSamples(result).SequenceEqual(new short[] { -32768, 16384, 0, -16384 }), $"PCM{bits} decoding changed signedness or channel order");
        }
        byte[] special = Encode([0.5f, -0.5f, float.NaN, float.PositiveInfinity, 2f, -2f], 32, true);
        short[] expected = [16384, -16384, 0, 0, 32767, -32768];
        Check.That(ReadSamples(Convert(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), special)).SequenceEqual(expected), "Float conversion failed to sanitize/clamp samples");
        Check.That(ReadSamples(Convert(new WaveFormatExtensible(48000, 32, 2), special)).SequenceEqual(expected), "Extensible IEEE float was interpreted as integer PCM");
        Check.That(ReadSamples(Convert(Extensible(48000, 32, 24, 2, 3), Encode([0.5f, -0.5f], 32, false)))
            .SequenceEqual(new short[] { 16384, -16384 }), "24 valid bits in a32-bit PCM container were decoded incorrectly");
        Check.That(ReadSamples(Convert(new WaveFormatExtensible(48000, 24, 2), Encode([0.5f, -0.5f], 24, false)))
            .SequenceEqual(new short[] { 16384, -16384 }), "Extensible PCM24 decoding failed");

        var random = new Random(19041);
        byte[] pcm16 = new byte[Protocol.DesktopBytes * 3];
        random.NextBytes(pcm16);
        Check.That(Convert(new WaveFormat(48000, 16, 2), pcm16).SequenceEqual(pcm16), "Native48k stereo PCM16 did not remain bit-exact");
        var packets = new List<byte[]>();
        var converter = new AudioSharePcmConverter(new WaveFormat(48000, 16, 2), packets.Add);
        converter.ConvertSilence(2400);
        Check.That(packets.Sum(p => p.Length) == 2400 * 4 && packets.SelectMany(p => p).All(b => b == 0), "Silent frames gained nonzero/stale samples");
        Check.That(packets.All(p => p.Length > 0 && p.Length <= Protocol.DesktopBytes && p.Length % 4 == 0), "Conversion exceeded OAS1 packet bounds");
    }

    private static void ChannelLayouts()
    {
        Check.That(ReadSamples(Convert(new WaveFormat(48000, 16, 1), Encode([0.5f, -0.5f], 16, false)))
            .SequenceEqual(new short[] { 16384, 16384, -16384, -16384 }), "Mono was not duplicated to both stereo channels");
        short[] center = ReadSamples(Convert(new WaveFormat(48000, 16, 6), Encode([0, 0, 0.5f, 0, 0, 0], 16, false)));
        Check.That(center[0] > 0 && center[0] == center[1], "5.1 center/dialogue was lost or panned");
        short[] lfe = ReadSamples(Convert(new WaveFormat(48000, 16, 6), Encode([0, 0, 0, 0.5f, 0, 0], 16, false)));
        Check.That(lfe[0] > 0 && lfe[0] == lfe[1] && lfe[0] < center[0], "LFE half-gain downmix was lost");
        short[] quad = ReadSamples(Convert(new WaveFormat(48000, 16, 4), Encode([0, 0, 0.5f, 0], 16, false)));
        Check.That(quad[0] > 0 && quad[1] == 0, "Unspecified quad layout did not map rear-left to left");
        short[] side = ReadSamples(Convert(Extensible(48000, 16, 16, 6, 0x60f), Encode([0, 0, 0, 0, 0.5f, 0], 16, false)));
        Check.That(side[0] > 0 && side[1] == 0, "Extensible side-left speaker mask was ignored");
        short[] all = ReadSamples(Convert(new WaveFormat(48000, 16, 8), Encode(Enumerable.Repeat(0.5f, 8).ToArray(), 16, false)));
        Check.That(Math.Abs(all[0] - 16384) <= 1 && Math.Abs(all[1] - 16384) <= 1, "Multichannel downmix failed to preserve headroom");
    }

    private static void ContinuousResampling()
    {
        const int rate = 44100, frames = rate * 2;
        byte[] input = Sine(rate, frames, 1000);
        var whole = new List<byte[]>();
        new AudioSharePcmConverter(WaveFormat.CreateIeeeFloatWaveFormat(rate, 2), whole.Add).Convert(input);
        var pieces = new List<byte[]>();
        var converter = new AudioSharePcmConverter(WaveFormat.CreateIeeeFloatWaveFormat(rate, 2), pieces.Add);
        int[] fragmentFrames = [1, 17, 441, 3, 887, 151, 2048, 31];
        for (int offset = 0, fragment = 0; offset < frames; fragment++)
        {
            int count = Math.Min(fragmentFrames[fragment % fragmentFrames.Length], frames - offset);
            converter.Convert(input.AsSpan(offset * 8, count * 8));
            offset += count;
        }
        short[] a = ReadSamples(whole.SelectMany(p => p).ToArray()), b = ReadSamples(pieces.SelectMany(p => p).ToArray());
        Check.That(a.Length / 2 is >= 95900 and <= 96000 && b.Length == a.Length, "44.1k resampling lost duration or drifted with packet size");
        Check.That(a.Zip(b).All(pair => Math.Abs(pair.First - pair.Second) <= 2), "Changing capture packet size reset or flushed the resampling history");
        Check.That(pieces.All(p => p.Length <= Protocol.DesktopBytes && p.Length % 4 == 0), "Resampled blocks violate OAS1 bounds");
        double rms = Rms(a, 512);
        Check.That(rms is > 0.34 and < 0.37, "Resampling inserted gaps or changed the test tone's level");
        Check.That(a.Skip(1024).Where((_, i) => i % 2 == 0).Zip(a.Skip(1025).Where((_, i) => i % 2 == 0))
            .All(pair => Math.Abs(pair.First + pair.Second) <= 1), "Stereo resampling mixed or misaligned the channels");

        byte[] alias = Convert(WaveFormat.CreateIeeeFloatWaveFormat(96000, 2), Sine(96000, 96000, 30000));
        Check.That(Rms(ReadSamples(alias), 512) < 0.025, "Sinc downsampling did not reject above-Nyquist input");

        var before = new List<byte[]>();
        var reset = new AudioSharePcmConverter(WaveFormat.CreateIeeeFloatWaveFormat(rate, 2), before.Add);
        reset.Convert(input.AsSpan(0, 4410 * 8));
        byte[] first = before.SelectMany(p => p).ToArray();
        before.Clear(); reset.Reset();
        reset.Convert(input.AsSpan(0, 4410 * 8));
        Check.That(before.SelectMany(p => p).SequenceEqual(first), "Discontinuity reset retained previous resampler samples");
    }

    private static void CaptureDrainAndRelease()
    {
        var packets = new List<byte[]>();
        var converter = new AudioSharePcmConverter(new WaveFormat(48000, 16, 2), packets.Add);
        using (var source = new FakeSource())
        {
            source.Add(Encode([0.5f, -0.5f], 16, false), 1);
            source.AddSilent(2, new IntPtr(1)); // Must not be dereferenced, even if non-null.
            source.Add(Encode([-0.5f, 0.5f], 16, false), 1);
            new AudioShareCapturePump(converter, 64).Drain(source, default);
            Check.That(source.Acquired == 3 && source.Released == 3, "Capture pump did not drain/release all available packets");
            Check.That(ReadSamples(packets.SelectMany(p => p).ToArray()).SequenceEqual(new short[] { 16384, -16384, 0, 0, 0, 0, -16384, 16384 }), "Silent capture reused the previous packet");
        }
        using (var source = new FakeSource())
        {
            source.Add(Encode([0.5f, 0.5f], 16, false), 1);
            var throwing = new AudioSharePcmConverter(new WaveFormat(48000, 16, 2), _ => throw new CallbackFailure());
            Reject<CallbackFailure>(() => new AudioShareCapturePump(throwing, 64).Drain(source, default));
            Check.That(source.Acquired == 1 && source.Released == 1, "Callback failure leaked the acquired WASAPI buffer");
        }
        using (var canceled = new CancellationTokenSource())
        using (var source = new FakeSource())
        {
            source.Add(new byte[2000 * 4], 2000);
            source.Add(new byte[4], 1);
            int delivered = 0;
            var canceling = new AudioSharePcmConverter(new WaveFormat(48000, 16, 2), _ => { delivered++; canceled.Cancel(); });
            new AudioShareCapturePump(canceling, 4096).Drain(source, canceled.Token);
            Check.That(delivered == 1 && source.Acquired == 1 && source.Released == 1 && source.Remaining == 1, "Cancellation did not stop output while releasing the current packet");
            new AudioShareCapturePump(canceling, 4096).Drain(source, canceled.Token);
            Check.That(source.Acquired == 1, "An already canceled capture acquired native memory");
        }
        using (var source = new FakeSource())
        {
            source.AddSilent(65, IntPtr.Zero);
            Reject<InvalidDataException>(() => new AudioShareCapturePump(converter, 64).Drain(source, default));
            Check.That(source.Released == 1, "Invalid packet size was not released");
        }
    }

    private static void InvalidFormatsAndPackets()
    {
        Reject<NotSupportedException>(() => new AudioSharePcmConverter(new WaveFormat(1000, 16, 2), _ => { }));
        Reject<NotSupportedException>(() => new AudioSharePcmConverter(new WaveFormat(48000, 16, 9), _ => { }));
        Reject<NotSupportedException>(() => new AudioSharePcmConverter(new WaveFormat(48000, 20, 2), _ => { }));
        Reject<InvalidDataException>(() => new AudioSharePcmConverter(Extensible(48000, 16, 16, 2, 4), _ => { }));
        Reject<InvalidDataException>(() => new AudioSharePcmConverter(WaveFormat.CreateCustomFormat(WaveFormatEncoding.Pcm, 48000, 2, 1, 4, 16), _ => { }));
        Reject<InvalidDataException>(() => new AudioSharePcmConverter(new WaveFormat(48000, 16, 2), _ => { }).Convert(new byte[3]));
        using var missing = new FakeSource();
        missing.AddPointer(IntPtr.Zero, 1, false);
        Reject<InvalidDataException>(() => new AudioShareCapturePump(new(new WaveFormat(48000, 16, 2), _ => { }), 64).Drain(missing, default));
        Check.That(missing.Released == 1, "Missing native pointer was not released");
    }

    private static byte[] Convert(WaveFormat format, byte[] input)
    {
        var packets = new List<byte[]>();
        new AudioSharePcmConverter(format, packets.Add).Convert(input);
        return packets.SelectMany(p => p).ToArray();
    }

    private static byte[] Encode(float[] values, int bits, bool floating)
    {
        byte[] result = new byte[values.Length * (bits / 8)];
        for (int i = 0; i < values.Length; i++)
        {
            Span<byte> sample = result.AsSpan(i * (bits / 8), bits / 8);
            if (floating) BinaryPrimitives.WriteInt32LittleEndian(sample, BitConverter.SingleToInt32Bits(values[i]));
            else switch (bits)
            {
                case 8: sample[0] = (byte)(128 + values[i] * 128); break;
                case 16: BinaryPrimitives.WriteInt16LittleEndian(sample, (short)(values[i] * 32768)); break;
                case 24:
                    int pcm24 = (int)(values[i] * 8388608);
                    sample[0] = (byte)pcm24; sample[1] = (byte)(pcm24 >> 8); sample[2] = (byte)(pcm24 >> 16); break;
                case 32: BinaryPrimitives.WriteInt32LittleEndian(sample, (int)(values[i] * 2147483648d)); break;
            }
        }
        return result;
    }

    private static byte[] Sine(int rate, int frames, double frequency)
    {
        var values = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            values[i * 2] = (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / rate));
            values[i * 2 + 1] = -values[i * 2];
        }
        return Encode(values, 32, true);
    }

    private static short[] ReadSamples(byte[] pcm)
    {
        short[] samples = new short[pcm.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 2));
        return samples;
    }

    private static double Rms(short[] samples, int skipFrames)
        => Math.Sqrt(samples.Skip(skipFrames * 2).Select(sample => Math.Pow(sample / 32768d, 2)).Average());

    private static WaveFormat Extensible(int rate, int bits, int validBits, int channels, uint mask)
    {
        byte[] bytes = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 0xfffe);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), rate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), rate * channels * (bits / 8));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(12), (short)(channels * (bits / 8)));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14), (short)bits);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(16), 22);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(18), (short)validBits);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), mask);
        new Guid("00000001-0000-0010-8000-00aa00389b71").TryWriteBytes(bytes.AsSpan(24));
        IntPtr native = Marshal.AllocHGlobal(bytes.Length);
        try { Marshal.Copy(bytes, 0, native, bytes.Length); return WaveFormat.MarshalFromPtr(native); }
        finally { Marshal.FreeHGlobal(native); }
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name} was not raised");
    }

    private sealed class CallbackFailure : Exception { }

    private sealed class FakeSource : IAudioShareCaptureSource, IDisposable
    {
        private readonly Queue<AudioShareCaptureBuffer> pending = new();
        private readonly List<IntPtr> allocations = new();
        private bool held;
        private int expectedFrames;
        public int Acquired { get; private set; }
        public int Released { get; private set; }
        public int Remaining => pending.Count;
        public void Add(byte[] pcm, int frames)
        {
            IntPtr pointer = Marshal.AllocHGlobal(pcm.Length);
            allocations.Add(pointer);
            Marshal.Copy(pcm, 0, pointer, pcm.Length);
            AddPointer(pointer, frames, false);
        }
        public void AddSilent(int frames, IntPtr pointer) => AddPointer(pointer, frames, true);
        public void AddPointer(IntPtr pointer, int frames, bool silent) => pending.Enqueue(new(pointer, frames, silent));
        public int GetNextPacketSize() => pending.Count == 0 ? 0 : pending.Peek().Frames;
        public AudioShareCaptureBuffer GetBuffer()
        {
            Check.That(!held, "A new packet was acquired before the previous packet was released");
            var next = pending.Dequeue();
            expectedFrames = next.Frames; held = true; Acquired++;
            return next;
        }
        public void ReleaseBuffer(int frames)
        {
            Check.That(held && frames == expectedFrames, "ReleaseBuffer used the wrong original frame count");
            held = false; Released++;
        }
        public void Dispose() { foreach (IntPtr pointer in allocations) Marshal.FreeHGlobal(pointer); }
    }
}
