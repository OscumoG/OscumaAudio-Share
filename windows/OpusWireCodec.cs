using System.Buffers.Binary;
using Concentus.Enums;
using Concentus.Structs;

namespace OscumaAudioShare;

// Codec objects belong exclusively to their reader/writer. An eight-byte
// stream id resets the decoder at every source reactivation; partial PCM is
// discarded with its encoder so a muted fragment cannot be replayed later.
internal sealed class AudioPacketEncoder
{
    private readonly int channels, frameSamples;
    private readonly long streamId;
    private readonly OpusEncoder? encoder;
    private readonly short[] pending;
    private int filled;
    public bool IsOpus => encoder != null;
    public AudioPacketEncoder(int channels, AudioQualitySettings settings, long streamId)
    {
        if (channels is < 1 or > 2 || streamId <= 0) throw new ArgumentException("Flujo de audio inválido.");
        settings.Validate(channels); this.channels = channels; this.streamId = streamId;
        frameSamples = settings.FrameMs * 48; pending = new short[frameSamples * channels];
        if (settings.Codec == "opus")
        {
            // Deliberately select the audited managed implementation. The newer
            // factory may probe an unrelated native Opus library on the host.
#pragma warning disable CS0618
            encoder = new OpusEncoder(48000, channels, channels == 1 ? OpusApplication.OPUS_APPLICATION_VOIP : OpusApplication.OPUS_APPLICATION_AUDIO)
            { Bitrate = settings.BitrateKbps * 1000, Complexity = settings.Complexity, UseVBR = true,
                MaxBandwidth = settings.BandwidthHz switch {
                    4000 => OpusBandwidth.OPUS_BANDWIDTH_NARROWBAND, 6000 => OpusBandwidth.OPUS_BANDWIDTH_MEDIUMBAND,
                    8000 => OpusBandwidth.OPUS_BANDWIDTH_WIDEBAND, 12000 => OpusBandwidth.OPUS_BANDWIDTH_SUPERWIDEBAND,
                    _ => OpusBandwidth.OPUS_BANDWIDTH_FULLBAND } };
#pragma warning restore CS0618
        }
    }
    public List<byte[]> Encode(byte[] pcm)
    {
        if (pcm.Length == 0 || pcm.Length % (channels * 2) != 0 || pcm.Length > 960 * channels * 2)
            throw new InvalidDataException("PCM de captura inválido.");
        if (encoder == null) return [pcm];
        List<byte[]> output = new(2);
        for (int offset = 0; offset < pcm.Length; offset += 2)
        {
            pending[filled++] = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset, 2));
            if (filled != pending.Length) continue;
            byte[] packet = new byte[1283]; BinaryPrimitives.WriteInt64BigEndian(packet, streamId);
            int length = encoder.Encode(pending.AsSpan(), frameSamples, packet.AsSpan(8), 1275);
            if (length is < 1 or > 1275) throw new InvalidDataException("Paquete Opus inválido.");
            Array.Resize(ref packet, length + 8); output.Add(packet); filled = 0;
        }
        return output;
    }
}

internal sealed class AudioPacketDecoder(int channels)
{
    private OpusDecoder? decoder;
    private long streamId;
    public void Reset() { decoder = null; streamId = 0; }
    public byte[] Decode(byte[] payload)
    {
        if (channels is < 1 or > 2 || payload.Length is < 9 or > 1283) throw new InvalidDataException("Paquete Opus inválido.");
        long next = BinaryPrimitives.ReadInt64BigEndian(payload);
        if (next <= 0) throw new InvalidDataException("Identificador de flujo Opus inválido.");
#pragma warning disable CS0618 // Match the explicitly managed encoder; no native-library probe.
        if (decoder == null || streamId != next) { decoder = new OpusDecoder(48000, channels); streamId = next; }
#pragma warning restore CS0618
        short[] samples = new short[960 * channels];
        int frames = decoder.Decode(payload.AsSpan(8), samples.AsSpan(), 960, false);
        if (frames is not (480 or 960)) throw new InvalidDataException("Duración Opus no admitida (10/20 ms).");
        byte[] pcm = new byte[frames * channels * 2];
        for (int i = 0; i < frames * channels; i++) BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), samples[i]);
        return pcm;
    }
}
