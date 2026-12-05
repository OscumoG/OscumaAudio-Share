using System.Buffers.Binary;

namespace OscumaAudioShare;

// UI changes only these atomic values; the audio workers apply them per block.
internal sealed class AudioLevels
{
    private int desktopPercent = 100, monitorPercent = 100;
    public int DesktopPercent
    {
        get => Volatile.Read(ref desktopPercent);
        set { Validate(value); Volatile.Write(ref desktopPercent, value); }
    }
    public int MonitorPercent
    {
        get => Volatile.Read(ref monitorPercent);
        set { Validate(value); Volatile.Write(ref monitorPercent, value); }
    }
    private static void Validate(int percent)
    {
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
    }
}

internal static class Pcm16Gain
{
    // Never modify the input: the same microphone packet can feed both the
    // system input and the optional monitor, with different levels.
    public static byte[] ScaleCopy(byte[] pcm, int percent)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        if (percent is < 0 or > 200) throw new ArgumentOutOfRangeException(nameof(percent));
        if ((pcm.Length & 1) != 0) throw new ArgumentException("PCM16 incompleto.", nameof(pcm));
        if (percent == 100) return pcm;
        byte[] output = new byte[pcm.Length];
        if (percent == 0) return output;
        for (int offset = 0; offset < pcm.Length; offset += 2)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset, 2));
            int scaled = Math.Clamp(sample * percent / 100, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(offset, 2), (short)scaled);
        }
        return output;
    }
}

internal sealed class LevelControlledPlayback(IAudioPlayback output, Func<int> level) : IAudioPlayback
{
    public void Write(byte[] pcm) => output.Write(Pcm16Gain.ScaleCopy(pcm, level()));
    public void Dispose() => output.Dispose();
}
