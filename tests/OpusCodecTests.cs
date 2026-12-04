using System.Buffers.Binary;
using System.Diagnostics;
using OscumaAudioShare;

internal static class OpusCodecTests
{
    public static void Run()
    {
        for (int channels = 1; channels <= 2; channels++)
        foreach (int frameMs in new[] { 10, 20 })
        {
            var selected = new AudioQualitySettings { Codec = "opus", BitrateKbps = channels == 1 ? 64 : 128, FrameMs = frameMs };
            var encoder = new AudioPacketEncoder(channels, selected, 1); var decoder = new AudioPacketDecoder(channels);
            int frames = 0, bytes = 0; byte[]? last = null;
            for (int block = 0; block < 100; block++)
            foreach (byte[] packet in encoder.Encode(Tone(channels, 480, block * 480)))
            { last = decoder.Decode(packet); frames += last.Length / (channels * 2); bytes += packet.Length; }
            Check.That(frames == 48000, "Opus changed duration"); Check.That(bytes < 48000 * channels, "Opus did not reduce traffic");
            CheckSignal(last!, channels);
        }
        byte[] raw = Tone(1, 480, 0);
        Check.That(ReferenceEquals(raw, new AudioPacketEncoder(1, new(), 1).Encode(raw)[0]), "PCM codec changed bytes");
        var opus = new AudioQualitySettings { Codec = "opus", BitrateKbps = 64 };
        Check.That(new AudioPacketEncoder(1, opus, 1).Encode(raw).Count == 0, "Incomplete Opus frame was sent");
        byte[] fresh = new AudioPacketDecoder(1).Decode(new AudioPacketEncoder(1, opus, 2).Encode(new byte[1920])[0]);
        Check.That(fresh.All(x => x == 0), "Muted source fragment entered new activation");
        bool rejected = false; try { (opus with { BitrateKbps = 400 }).Validate(1); } catch (ArgumentException) { rejected = true; }
        Check.That(rejected, "Mono bitrate silently clamped");
        rejected = false; try { new AudioPacketDecoder(1).Decode(new byte[9]); } catch (InvalidDataException) { rejected = true; }
        Check.That(rejected, "Invalid Opus stream id accepted");
        Console.WriteLine("PASS C# real Opus mono/stereo, 10/20 ms, duration/signal/traffic and muted fragment isolation");
    }
    public static async Task CrossLanguage(string classes)
    {
        string directory = Path.Combine(Path.GetTempPath(), "oas-opus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            for (int channels = 1; channels <= 2; channels++)
            {
                string javaPackets = Path.Combine(directory, "java.bin");
                await Java(classes, "encode", javaPackets, channels, "ENCODED");
                using (var input = File.OpenRead(javaPackets))
                {
                    var decoder = new AudioPacketDecoder(channels); int frames = 0; byte[]? last = null; byte[] header = new byte[4];
                    while (input.Position < input.Length)
                    {
                        input.ReadExactly(header); int length = BinaryPrimitives.ReadInt32BigEndian(header); Check.That(length is >= 9 and <= 1283, "Java Opus frame bounds");
                        byte[] payload = new byte[length]; input.ReadExactly(payload); last = decoder.Decode(payload); frames += last.Length / (channels * 2);
                    }
                    Check.That(frames == 48000, "Java→C# duration"); CheckSignal(last!, channels);
                }
                string csharpPackets = Path.Combine(directory, "csharp.bin");
                using (var output = File.Create(csharpPackets))
                {
                    var encoder = new AudioPacketEncoder(channels, new() { Codec = "opus", BitrateKbps = channels == 1 ? 64 : 128 }, 8);
                    byte[] header = new byte[4];
                    for (int block = 0; block < 100; block++)
                    foreach (byte[] packet in encoder.Encode(Tone(channels, 480, block * 480)))
                    { BinaryPrimitives.WriteInt32BigEndian(header, packet.Length); output.Write(header); output.Write(packet); }
                }
                await Java(classes, "decode", csharpPackets, channels, "DECODED");
            }
        }
        finally { Directory.Delete(directory, true); }
        Console.WriteLine("PASS real C#↔Java Opus compressed packets preserve sample count, signal level and stereo separation");
    }
    private static async Task Java(string classes, string mode, string path, int channels, string expected)
    {
        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        string java = javaHome == null ? "java" : Path.Combine(javaHome, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
        var start = new ProcessStartInfo(java) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in new[] { "-cp", classes, "com.oscuma.audioshare.JavaOpusCodecTest", mode, path, channels.ToString() }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new Exception("Java Opus process failed");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Check.That(process.ExitCode == 0 && (await stdout).Trim() == expected, "Java Opus interoperability: " + await stderr);
    }
    private static byte[] Tone(int channels, int frames, int start)
    {
        byte[] result = new byte[frames * channels * 2];
        for (int i = 0; i < frames; i++) for (int ch = 0; ch < channels; ch++)
        {
            short sample = (short)Math.Round((ch == 0 ? 10000 : 5000) * Math.Sin((start + i) * 2 * Math.PI * (ch == 0 ? 1000 : 2000) / 48000));
            BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan((i * channels + ch) * 2, 2), sample);
        }
        return result;
    }
    private static void CheckSignal(byte[] pcm, int channels)
    {
        Check.That(pcm != null, "Missing Opus audio"); double[] energy = new double[channels]; int frames = pcm!.Length / (channels * 2);
        for (int i = 0; i < frames; i++) for (int ch = 0; ch < channels; ch++)
        { double sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan((i * channels + ch) * 2, 2)) / 32768.0; energy[ch] += sample * sample; }
        double left = Math.Sqrt(energy[0] / frames); Check.That(left is > .15 and < .27, "Opus left channel amplitude");
        if (channels == 2) { double right = Math.Sqrt(energy[1] / frames); Check.That(right is > .065 and < .15 && left > right * 1.4, "Opus stereo channels collapsed"); }
    }
}
