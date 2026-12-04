namespace OscumaAudioShare;

// Source settings are latched when that audio direction is activated. Native
// capture and device routing stay PCM16/48 kHz; Opus bandwidth is an upper
// frequency limit, never advertised as a different capture sampling rate.
internal sealed record AudioQualitySettings
{
    public string Codec { get; init; } = "pcm";
    public int BitrateKbps { get; init; } = 128;
    public int Complexity { get; init; } = 5;
    public int BandwidthHz { get; init; } = 20000;
    public int FrameMs { get; init; } = 20;
    public AudioQualitySettings Validate(int channels = 0)
    {
        if (Codec is not ("pcm" or "opus")) throw new ArgumentException("Códec desconocido.", nameof(Codec));
        if (BitrateKbps is < 16 or > 510 || (channels == 1 && BitrateKbps > 300))
            throw new ArgumentOutOfRangeException(nameof(BitrateKbps), channels == 1 ? "Opus mono admite 16–300 kb/s." : "Opus admite 16–510 kb/s.");
        if (Complexity is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(Complexity));
        if (BandwidthHz is not (4000 or 6000 or 8000 or 12000 or 20000)) throw new ArgumentOutOfRangeException(nameof(BandwidthHz));
        if (FrameMs is not (10 or 20)) throw new ArgumentOutOfRangeException(nameof(FrameMs));
        return this;
    }
}
