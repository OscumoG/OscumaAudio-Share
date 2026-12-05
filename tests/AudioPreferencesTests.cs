using System.Buffers.Binary;
using System.Text.Json;
using OscumaAudioShare;

internal static class AudioPreferencesTests
{
    public static void Run()
    {
        byte[] original = Pcm(-32768, -20000, -1, 0, 1, 20000, 32767);
        byte[] copy = original.ToArray();
        Check.That(Pcm16Gain.ScaleCopy(original, 50).SequenceEqual(Pcm(-16384, -10000, 0, 0, 0, 10000, 16383)), "Attenuation changed sample order or sign");
        Check.That(Pcm16Gain.ScaleCopy(original, 200).SequenceEqual(Pcm(-32768, -32768, -2, 0, 2, 32767, 32767)), "PCM overflow wrapped instead of saturating");
        Check.That(Pcm16Gain.ScaleCopy(original, 0).All(b => b == 0), "Zero gain is not silent");
        Check.That(Pcm16Gain.ScaleCopy(original, 100).SequenceEqual(original), "Unity gain changed PCM");
        Check.That(Pcm16Gain.ScaleCopy(Pcm(30000, -30000), 125).SequenceEqual(Pcm(32767, -32768)), "125 percent gain did not saturate both channels");
        Reject<ArgumentException>(() => Pcm16Gain.ScaleCopy([0], 50), "Truncated sample accepted");
        Reject<ArgumentOutOfRangeException>(() => Pcm16Gain.ScaleCopy(original, 201), "Excessive gain accepted");
        Check.That(original.SequenceEqual(copy), "Monitor gain changed the packet delivered to the system microphone");

        var levels = new AudioLevels();
        var sink = new RecordingSink();
        using (var monitor = new LevelControlledPlayback(sink, () => levels.MonitorPercent))
        {
            levels.DesktopPercent = 20;
            monitor.Write(original);
            Check.That(sink.Last.SequenceEqual(original), "Desktop level leaked into the microphone monitor");
            levels.MonitorPercent = 0; monitor.Write(original);
            Check.That(sink.Last.All(b => b == 0) && original.SequenceEqual(copy), "Live monitor mute damaged shared mic PCM");
            levels.MonitorPercent = 50; monitor.Write(original);
            Check.That(sink.Last.SequenceEqual(Pcm16Gain.ScaleCopy(original, 50)), "Monitor level required reopening the output");
            Reject<ArgumentOutOfRangeException>(() => levels.MonitorPercent = -1, "Negative monitor level accepted");
            Check.That(levels.MonitorPercent == 50 && levels.DesktopPercent == 20, "Rejected adjustment changed an audio level");
        }
        Check.That(sink.Disposed, "Level control leaked its audio device");

        string directory = Path.Combine(Path.GetTempPath(), "OscumaAudio-PreferencesTests-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");
        var file = new PreferencesFile(path);
        try
        {
            Check.That(file.Load(out var missingProblem) == new AppPreferences() && missingProblem == null, "First launch should not report an error");
            var preferred = new AppPreferences
            {
                Port = 55000, CaptureDeviceId = "physical-speakers", MonitorDeviceId = "headphones",
                MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = "installed-virtual-render",
                ExistingMicrophoneId = "installed-virtual-capture",
                ExcludeOwnAudio = false, DesktopPercent = 37, MonitorPercent = 0
            };
            file.Save(preferred);
            Check.That(file.Load(out var problem) == preferred && problem == null, "Preferences were not restored exactly");
            // Persistence must never contain session permission or a pairing secret.
            using (var json = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var allowed = new HashSet<string> { "SchemaVersion", "Port", "CaptureDeviceId", "MonitorDeviceId", "MicrophoneMode", "ExistingDeviceId", "ExistingMicrophoneId", "ExcludeOwnAudio", "DesktopPercent", "MonitorPercent" };
                Check.That(json.RootElement.EnumerateObject().All(p => allowed.Remove(p.Name)) && allowed.Count == 0,
                    "Unexpected session state is being persisted");
            }
            file.Save(preferred with { DesktopPercent = 65 });
            Check.That(file.Load(out _) == preferred with { DesktopPercent = 65 }, "Replacement lost valid preferences");
            Check.That(Directory.GetFiles(directory).Length == 1, "Saving preferences leaked temporary files");
            File.WriteAllText(path, "{\"SchemaVersion\":1,\"Port\":55001,\"MonitorPercent\":45}");
            var legacy = file.Load(out var legacyProblem);
            Check.That(legacyProblem == null && legacy.Port == 55001 && legacy.MonitorPercent == 45 &&
                legacy.MicrophoneMode == MicrophoneDestinationMode.Integrated && legacy.ExistingDeviceId == null,
                "Older preferences should keep the integrated route without inventing an external destination");
            file.Save(preferred with { MicrophoneMode = (MicrophoneDestinationMode)999, ExistingDeviceId = new string('x', 4097) });
            var unknownRoute = file.Load(out _);
            Check.That(unknownRoute.MicrophoneMode == MicrophoneDestinationMode.Integrated && unknownRoute.ExistingDeviceId == null &&
                unknownRoute.Port == preferred.Port, "Invalid external routing preferences escaped normalization or lost unrelated settings");
            File.WriteAllText(path, "{\"Port\":1,\"DesktopPercent\":999,\"MonitorPercent\":-3,\"CaptureDeviceId\":\"\",\"MicEnabled\":true,\"PairCode\":\"do-not-restore\"}");
            var normalized = file.Load(out _);
            Check.That(normalized.Port == Protocol.DefaultPort && normalized.DesktopPercent == 100 && normalized.MonitorPercent == 100 && normalized.CaptureDeviceId == null,
                "Invalid saved configuration escaped validation");
            foreach (string malformed in new[] { "null", "{broken", "{\"SchemaVersion\":2}", new string(' ', 16385) })
            {
                File.WriteAllText(path, malformed);
                Check.That(file.Load(out var error) == new AppPreferences() && error != null, "Broken preferences prevented a safe first launch");
            }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS live audio levels, PCM saturation, independent monitor and preference persistence without session permissions");
    }

    private static byte[] Pcm(params short[] samples)
    {
        byte[] result = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(i * 2), samples[i]);
        return result;
    }
    private static void Reject<T>(Action action, string reason) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(reason);
    }
    private sealed class RecordingSink : IAudioPlayback
    {
        public byte[] Last = [];
        public bool Disposed;
        public void Write(byte[] pcm) { Last = pcm.ToArray(); }
        public void Dispose() { Disposed = true; }
    }
}
