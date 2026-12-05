using System.Buffers.Binary;
using System.Text.Json;
using OscumaAudioShare;

internal static class StudioInterfaceTests
{
    public static async Task Run()
    {
        Settings(); TrustBoundary(); NativeControls(); await Recording(); await RepeatedRecordingStop();
        Console.WriteLine("PASS studio profile validation, local web origin policy and finalized WAV recording");
    }
    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);
    private static void Rejected(Action action, string reason)
    {
        try { action(); }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or JsonException or InvalidOperationException) { return; }
        throw new Exception(reason);
    }
    private static void Settings()
    {
        var baseline = new StudioPreferences { Port = 52345, CaptureDeviceId = "chosen-output", ExistingDeviceId = "virtual-cable",
            ExistingMicrophoneId = "virtual-cable-capture",
            StartWithWindows = true, ShortcutsEnabled = true, PushToTalk = true };
        // Existing alpha.9 files have no closeToTray key. Their old minimize
        // preference must not turn the newly requested X-button behavior off.
        var legacyWindow = JsonSerializer.Deserialize<StudioPreferences>("""{"schemaVersion":1,"minimizeToTray":false}""", StudioPreferences.Json)!.Validate();
        Check.That(legacyWindow.CloseToTray && !legacyWindow.MinimizeToTray,
            "An old minimize preference disabled the default X-to-tray behavior");
        var changed = baseline.Patch(Json("""{"theme":"light","desktop":{"enabled":true,"gainDb":-6,"eq":[0,1,2,3,4,3,2,1,0,-1]}}"""));
        Check.That(changed.Theme == "light" && changed.Desktop.GainDb == -6 && changed.Desktop.Eq[4] == 4, "Nested DSP patch was not applied");
        Check.That(changed.Port == 52345 && baseline.Desktop.GainDb == 0, "Preference patch mutated unrelated or original state");
        foreach (string patch in new[] {
            "{\"flags\":3}", "{\"pairCode\":\"secret\"}", "{\"monitorEnabled\":true}", "{\"theme\":\"dark\",\"theme\":\"light\"}",
            "{\"port\":80}", "{\"fontScale\":300}", "{\"idleTimeoutMinutes\":-1}", "{\"desktop\":{\"gainDb\":80}}",
            "{\"desktop\":{\"eq\":[0,0]}}", "{\"desktop\":{\"command\":\"run\"}}", "{\"desktop\":null}",
            "{\"pushToTalk\":true,\"shortcutsEnabled\":false}" })
            Rejected(() => baseline.Patch(Json(patch)), "Unsafe or invalid preference accepted: " + patch);

        var voice = baseline.WithProfile("voice");
        Check.That(voice.Desktop.Enabled && voice.Desktop.HighPassHz == 100 && voice.Port == baseline.Port &&
            voice.CaptureDeviceId == baseline.CaptureDeviceId && voice.StartWithWindows, "Profile changed routing or integration permissions");
        string exported = changed.Export();
        Check.That(!exported.Contains("startWithWindows") && !exported.Contains("shortcutsEnabled") && !exported.Contains("pushToTalk") &&
            !exported.Contains("monitorEnabled") && !exported.Contains("pairCode"), "Export retained an activation setting or secret");
        var imported = new StudioPreferences().Import(exported);
        Check.That(imported.ExistingMicrophoneId == baseline.ExistingMicrophoneId && imported.ExistingDeviceId == baseline.ExistingDeviceId,
            "Profile export/import lost the separate capture and render identities");
        var legacyDestination = baseline.Import("""{"schemaVersion":1,"settings":{"existingDeviceId":"legacy-render"}}""");
        Check.That(legacyDestination.ExistingMicrophoneId == null && legacyDestination.ExistingDeviceId == "legacy-render",
            "An old render-only profile retained an unrelated current capture instead of requesting migration");
        foreach (string emptyId in new[] { "null", "\"\"", "\" \"" })
        {
            var cleared = baseline.Import("{\"schemaVersion\":1,\"settings\":{\"existingMicrophoneId\":" + emptyId + "}}");
            Check.That(cleared.ExistingMicrophoneId == null && cleared.ExistingDeviceId == null,
                "An explicitly cleared input profile retained the old render route and could reselect its microphone");
        }
        Check.That(imported.Theme == "light" && imported.Desktop.GainDb == -6 && !imported.StartWithWindows && !imported.ShortcutsEnabled,
            "Import did not restore preferences without local OS integration opt-ins");
        var crossPlatform = baseline.Import("""{"application":"OscumaAudioShare","schemaVersion":1,"settings":{"theme":"light","mic":{"enabled":true},"microphonePercent":75}}""");
        Check.That(crossPlatform.Theme == "light" && crossPlatform.Desktop == baseline.Desktop, "Cross-platform import changed the wrong audio source");
        foreach (string profile in new[] {
            """{"schemaVersion":1,"settings":{"flags":3}}""",
            """{"schemaVersion":1,"settings":{"startWithWindows":true}}""",
            """{"schemaVersion":1,"settings":{"microphonePercent":50,"microphonePercent":60}}""",
            """{"schemaVersion":1,"settings":{},"command":"launch"}""",
            """{"application":"OtherApp","schemaVersion":1,"settings":{}}""",
            """{"schemaVersion":2,"settings":{}}""" })
            Rejected(() => baseline.Import(profile), "Unsafe profile accepted");

        string directory = Path.Combine(Path.GetTempPath(), "oas-studio-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "studio.json");
            File.WriteAllText(path, "{\"schemaVersion\":99}");
            var file = new StudioPreferencesFile(path);
            var loaded = file.Load(new AppPreferences { Port = 54321 }, out string? error);
            Check.That(loaded.Port == 54321 && error != null && File.ReadAllText(path).Contains("99"), "An unsupported profile was overwritten while loading");
            file.Save(changed);
            Check.That(file.Load(new(), out error).Desktop.GainDb == -6 && error == null, "Atomic settings roundtrip failed");
            file.Save(changed.Patch(Json("""{"closeToTray":false,"minimizeToTray":true}""")));
            var windowPreferences = file.Load(new(), out error);
            Check.That(!windowPreferences.CloseToTray && windowPreferences.MinimizeToTray && error == null,
                "Close and minimize preferences did not survive saving and reopening");
            Check.That(Directory.GetFiles(directory).Length == 1, "Atomic settings save leaked temporary files");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    private static void TrustBoundary()
    {
        Check.That(WebInterfacePolicy.TrustedDocument("https://oscuma.local/index.html#settings"), "Bundled UI origin was rejected");
        Check.That(WebInterfacePolicy.TrustedResource("https://oscuma.local/app.css"), "Bundled resource was rejected");
        foreach (string uri in new[] {
            "http://oscuma.local/index.html", "https://oscuma.local.evil/index.html", "https://evil/oscuma.local/index.html",
            "https://oscuma.local:444/index.html", "https://name:password@oscuma.local/index.html", "file:///index.html",
            "javascript:alert(1)", "data:text/html,test", "https://oscuma.local/app.js", "https://example.com/" })
            Check.That(!WebInterfacePolicy.TrustedDocument(uri), "Untrusted document can access native bridge: " + uri);
        Check.That(!WebInterfacePolicy.TrustedResource("https://example.com/image.svg"), "External resource allowed");
        const string executable = @"C:\Users\Test User\OscumaAudioShare\OscumaAudioShare.exe";
        string command = StartupEntryPolicy.Command(executable);
        Check.That(command == "\"" + executable + "\"" && StartupEntryPolicy.IsOwned(command.ToUpperInvariant(), executable),
            "Startup command was not exactly quoted or case-insensitive");
        Check.That(!StartupEntryPolicy.IsOwned(@"""D:\Other\OscumaAudioShare.exe""", executable) &&
            !StartupEntryPolicy.IsOwned(command + " --custom", executable) && !StartupEntryPolicy.IsOwned(null, executable),
            "Startup cleanup claimed an unrelated or user-edited command");
        Rejected(() => StartupEntryPolicy.Command("bad\"path.exe"), "An invalid startup executable path was accepted");
    }
    private static void NativeControls()
    {
        Check.That(StudioControlPolicy.ShouldHideOnClose(true, new StudioPreferences().CloseToTray, false, true),
            "The normal X close must preserve the current session in the tray");
        Check.That(!StudioControlPolicy.ShouldHideOnClose(true, true, true, true),
            "Explicit tray exit was trapped by the X-button behavior");
        Check.That(!StudioControlPolicy.ShouldHideOnClose(false, true, false, true) &&
            !StudioControlPolicy.ShouldHideOnClose(true, true, false, false),
            "System shutdown or an unavailable tray left an unreachable background window");
        Check.That(StudioControlPolicy.EndpointIndex(["", "cable-a", "cable-b"], "CABLE-B") == 2,
            "The requested endpoint was not selected case-insensitively");
        Check.That(StudioControlPolicy.EndpointIndex(["", "cable-a"], "unplugged-cable") == 0 &&
            StudioControlPolicy.EndpointIndex(["speakers", "headphones"], "unplugged-headphones") == -1,
            "An absent saved endpoint selected an unrelated device");
        Check.That(StudioControlPolicy.EndpointIndex(["speakers"], null) == -1,
            "An empty endpoint preference implicitly selected a physical output");
        foreach (int flags in new[] { 0, 2 }) StudioControlPolicy.ValidateFlags(flags, true, false);
        StudioControlPolicy.ValidateFlags(3, true, true);
        StudioControlPolicy.ValidateFlags(3, false, false);
        foreach (int flags in new[] { 1, 3 })
            Rejected(() => StudioControlPolicy.ValidateFlags(flags, true, false),
                "The native interface bypassed Push-to-Talk consent");
    }
    private static async Task RepeatedRecordingStop()
    {
        string directory = Path.Combine(Path.GetTempPath(), "oas-wav-stop-" + Guid.NewGuid().ToString("N"));
        using var completing = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        try
        {
            using var recording = new StudioRecording(_ => { completing.Set(); release.Wait(TimeSpan.FromSeconds(10)); });
            recording.Start(directory, "mic"); recording.Write(false, [1, 2]);
            Task first = recording.StopAsync();
            try
            {
                Check.That(completing.Wait(TimeSpan.FromSeconds(5)), "Recording did not reach completion");
                Task repeated = recording.StopAsync();
                Check.That(!repeated.IsCompleted, "A repeated stop returned before the original writer completed");
                release.Set();
                await Task.WhenAll(first, repeated);
                Check.That(recording.StopAsync().IsCompletedSuccessfully, "Completed recording retained a pending stop");
            }
            finally { release.Set(); await first; }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    private static async Task Recording()
    {
        string directory = Path.Combine(Path.GetTempPath(), "oas-wav-" + Guid.NewGuid().ToString("N"));
        try
        {
            string status = "";
            using var recording = new StudioRecording(value => status = value);
            recording.Write(true, [1, 2, 3, 4]);
            Check.That(!Directory.Exists(directory), "Audio created recordings without an explicit start");
            recording.Start(directory, "both");
            byte[] desktop = [0x34, 0x12, 0x78, 0x56, 0x32, 0x10, 0x76, 0x54];
            recording.Write(true, desktop); Array.Clear(desktop);
            recording.Write(false, [0x21, 0x43, 0x65, 0x07]);
            await recording.StopAsync();
            Check.That(!recording.IsActive && status.Contains("WAV"), "Recording did not finalize after stop");
            string[] files = Directory.GetFiles(directory, "*.wav");
            Check.That(files.Length == 2, "Duplex recording must create two separate WAV files");
            foreach (string path in files)
            {
                byte[] wav = File.ReadAllBytes(path);
                int channels = path.Contains("Oscuma-PC-") ? 2 : 1;
                int dataLength = channels == 2 ? 8 : 4;
                Check.That(wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) && wav.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8) &&
                    wav.AsSpan(36, 4).SequenceEqual("data"u8), "WAV header invalid");
                Check.That(BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(4)) == 36 + dataLength &&
                    BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40)) == dataLength && wav.Length == 44 + dataLength,
                    "WAV sizes do not match finalized PCM");
                Check.That(BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22)) == channels &&
                    BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24)) == 48000 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34)) == 16, "WAV format changed");
                Check.That(wav[44] == (channels == 2 ? 0x34 : 0x21), "Recording mutated or mixed the source block");
            }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
