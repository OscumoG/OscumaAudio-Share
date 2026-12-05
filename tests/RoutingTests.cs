using OscumaAudioShare;
using System.Text.Json;

internal static class RoutingTests
{
    public static void Run()
    {
        CapturePreferenceMigration();
        LiveRouteChanges();
        // Compartir el PC no necesita destino del micrófono ni salida virtual.
        var desktopOnly = new AudioRoutingOptions("physical-speakers", false, null, false, null);
        desktopOnly.ValidateFlags(0);
        desktopOnly.ValidateFlags(2);
        Reject(() => desktopOnly.ValidateFlags(1), "Missing system microphone falsely accepted");
        var processCapture = new AudioRoutingOptions(null, true, null, false, null);
        processCapture.ValidateFlags(2);
        // Sin audio local que se reproduzca, la entrada del controlador no puede
        // realimentarse directamente a WASAPI: funciona también en Windows 10.
        var duplex = new AudioRoutingOptions("physical-speakers", false, "our-ks-capture-filter", false, null);
        duplex.ValidateFlags(3);
        Check.That(duplex.SupportsDuplex, "Integrated capture endpoint unnecessarily requires a second render device");
        var microphoneOnly = new AudioRoutingOptions(null, false, "our-ks-capture-filter", false, null);
        microphoneOnly.ValidateFlags(1);
        Reject(() => microphoneOnly.ValidateFlags(2), "Missing desktop capture falsely accepted");
        // El monitor es optativo. Si se recaptura su voz, bloquear solamente esa configuración.
        var feedback = duplex with { MonitorEnabled = true, MonitorDeviceId = "physical-speakers" };
        feedback.ValidateFlags(1);
        feedback.ValidateFlags(2);
        Reject(() => feedback.ValidateFlags(3), "Digital feedback route accepted");
        (feedback with { ExcludeOwnAudio = true }).ValidateFlags(3);
        (feedback with { MonitorDeviceId = "other-headphones" }).ValidateFlags(3);
        // Escucharse no equivale a tener un micrófono del sistema instalado.
        var monitorOnly = desktopOnly with { MonitorEnabled = true, MonitorDeviceId = "other-headphones" };
        monitorOnly.ValidateFlags(3);
        Check.That(!monitorOnly.HasSystemMicrophone, "Monitoring was advertised as a Windows input");
        Reject(() => (duplex with { MonitorEnabled = true }).ValidateFlags(1), "Missing monitor endpoint accepted");

        var existing = desktopOnly with
        {
            MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = "custom-cable-input",
            ExistingMicrophoneId = "custom-cable-output"
        };
        existing.ValidateFlags(3);
        Check.That(existing.HasExistingDevice && existing.HasMicrophoneDestination && existing.SupportsDuplex,
            "Existing cable required our KS driver or a recognized brand name");
        Check.That(!existing.HasSystemMicrophone, "An arbitrary render endpoint was advertised as a verified system microphone");
        (existing with { MicrophoneDevicePath = "present-but-not-selected-ks" }).ValidateFlags(3);
        var noCable = existing with { ExistingDeviceId = null, MonitorEnabled = true, MonitorDeviceId = "headphones" };
        noCable.ValidateFlags(0); noCable.ValidateFlags(2);
        Check.That(!noCable.HasMicrophoneDestination, "Missing existing device silently fell back to monitoring");
        Reject(() => noCable.ValidateFlags(1), "Existing route without selected endpoint accepted");
        Reject(() => (existing with { ExistingDeviceId = " " }).ValidateFlags(1), "Empty existing endpoint accepted");
        var cableFeedback = existing with { CaptureId = "CUSTOM-CABLE-INPUT" };
        cableFeedback.ValidateFlags(1); cableFeedback.ValidateFlags(2);
        Check.That(!cableFeedback.SupportsDuplex, "Direct cable feedback was not detected");
        Reject(() => cableFeedback.ValidateFlags(3), "Microphone feed was recaptured by desktop loopback");
        (cableFeedback with { ExcludeOwnAudio = true }).ValidateFlags(3);
        var monitoredCable = existing with { MonitorEnabled = true, MonitorDeviceId = "physical-speakers" };
        Reject(() => monitoredCable.ValidateFlags(3), "Existing cable bypassed the independent monitor feedback guard");
        (monitoredCable with { MonitorDeviceId = "headphones" }).ValidateFlags(3);
        var duplicate = existing with { MonitorEnabled = true, MonitorDeviceId = "CUSTOM-CABLE-INPUT", ExcludeOwnAudio = true };
        Check.That(duplicate.HasDuplicateMonitor && !duplicate.SupportsDuplex, "Duplicate microphone/monitor output was accepted");
        Reject(() => duplicate.ValidateFlags(1), "Microphone-only mode duplicated voice into its own monitor");
        Reject(() => duplicate.ValidateFlags(3), "Process exclusion permitted duplicate voice delivery");
        duplicate.ValidateFlags(2); // Inactive microphone settings never block PC-only audio.
        var invalidMode = existing with { MicrophoneMode = (MicrophoneDestinationMode)99 };
        invalidMode.ValidateFlags(2);
        Reject(() => invalidMode.ValidateFlags(1), "Unknown microphone destination mode was accepted");
        Console.WriteLine("PASS direct PC capture, integrated/existing microphone, independent monitor and feedback guards");
    }
    private static void CapturePreferenceMigration()
    {
        var initial = new StudioPreferences();
        Check.That(initial.CaptureScope == "endpoint" && !initial.ExcludeOwnAudio && !new AppPreferences().ExcludeOwnAudio,
            "First launch still captures every endpoint instead of the selected Windows output");
        var legacy = new AppPreferences { CaptureDeviceId = "final-headphones", ExcludeOwnAudio = true, Port = 53456,
            MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = "voice-cable", DesktopPercent = 71 };
        var upgraded = StudioPreferences.FromLegacy(legacy);
        Check.That(upgraded.CaptureScope == "endpoint" && !upgraded.ExcludeOwnAudio &&
            upgraded.CaptureDeviceId == legacy.CaptureDeviceId && upgraded.Port == legacy.Port &&
            upgraded.ExistingDeviceId == legacy.ExistingDeviceId && upgraded.DesktopPercent == 71,
            "Legacy capture upgrade lost the selected output, microphone route or levels");

        string directory = Path.Combine(Path.GetTempPath(), "oas-capture-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "studio.json");
        var file = new StudioPreferencesFile(path);
        var previous = upgraded with { CaptureScope = "system", ExcludeOwnAudio = true,
            Theme = "light", MonitorDeviceId = "separate-monitor", DesktopQuality = new() { Codec = "opus", BitrateKbps = 160 } };
        string OldFile(StudioPreferences value)
        {
            var document = JsonSerializer.SerializeToNode(value, StudioPreferences.Json)!.AsObject();
            document.Remove("captureRouteRevision");
            return document.ToJsonString(StudioPreferences.Json);
        }
        try
        {
            File.WriteAllText(path, OldFile(previous));
            var migrated = file.Load(new(), out string? notice);
            Check.That(migrated.CaptureScope == "endpoint" && !migrated.ExcludeOwnAudio && notice?.Contains("WASAPI") == true,
                "Existing all-endpoint default was not migrated with a visible explanation");
            Check.That(migrated.CaptureDeviceId == previous.CaptureDeviceId && migrated.ExistingDeviceId == previous.ExistingDeviceId &&
                migrated.MicrophoneMode == previous.MicrophoneMode && migrated.MonitorDeviceId == previous.MonitorDeviceId &&
                migrated.DesktopPercent == previous.DesktopPercent && migrated.Theme == previous.Theme &&
                migrated.DesktopQuality == previous.DesktopQuality,
                "Capture migration reset unrelated preferences");
            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
                Check.That(document.RootElement.GetProperty("captureRouteRevision").GetInt32() == 2 &&
                    document.RootElement.GetProperty("captureScope").GetString() == "endpoint",
                    "Capture migration was not saved atomically for the next launch");
            Check.That(file.Load(new(), out notice).CaptureScope == "endpoint" && notice == null,
                "Capture migration repeated after its marker was saved");

            file.Save(migrated with { CaptureScope = "system", ExcludeOwnAudio = true });
            var advanced = file.Load(new(), out notice);
            Check.That(advanced.CaptureScope == "system" && advanced.ExcludeOwnAudio && notice == null,
                "An explicit advanced capture choice was overwritten on restart");
            foreach (string scope in new[] { "endpoint", "application" })
            {
                string old = OldFile(previous with { CaptureScope = scope, ExcludeOwnAudio = scope == "application" });
                File.WriteAllText(path, old);
                Check.That(file.Load(new(), out notice).CaptureScope == scope && notice == null && File.ReadAllText(path) == old,
                    "Migration changed an existing endpoint/application choice");
            }
            string future = JsonSerializer.Serialize(previous with { CaptureRouteRevision = 99 }, StudioPreferences.Json);
            File.WriteAllText(path, future);
            Check.That(file.Load(legacy, out notice).CaptureScope == "endpoint" && notice != null && File.ReadAllText(path) == future,
                "Loading a future capture schema overwrote the original preferences");

            var imported = initial.Import(previous.Export());
            Check.That(imported.CaptureScope == "system" && imported.ExcludeOwnAudio &&
                !previous.Export().Contains("captureRouteRevision"),
                "An explicit profile import was migrated or exported a local migration marker");
            using var markerPatch = JsonDocument.Parse("{\"captureRouteRevision\":2}");
            bool markerRejected = false;
            try { initial.Patch(markerPatch.RootElement); }
            catch (InvalidDataException) { markerRejected = true; }
            Check.That(markerRejected, "A UI/profile patch changed the local migration marker");

            var route = new AudioRoutingOptions(migrated.CaptureDeviceId, migrated.ExcludeOwnAudio, null, false, null,
                MicrophoneDestinationMode.ExistingDevice, migrated.ExistingDeviceId, ExistingMicrophoneId: "migrated-capture");
            route.ValidateFlags(3);
            Check.That(!route.ExcludeOwnAudio && !route.CaptureApplication && route.CanShareDesktop,
                "Migrated preferences still select process-wide capture");
            Reject(() => (route with { CaptureId = null }).ValidateFlags(2),
                "Missing selected output silently fell back to capturing all processes");
        }
        finally { Directory.Delete(directory, true); }
        Console.WriteLine("PASS selected-output capture default, one-time visible migration, advanced re-selection and preserved routing");
    }
    private static void LiveRouteChanges()
    {
        var initial = new AudioRoutingOptions("headphones", false, null, false, null,
            MicrophoneDestinationMode.ExistingDevice, "first-cable", ExistingMicrophoneId: "first-cable-capture");
        var nextMic = initial with { ExistingDeviceId = "second-cable", MonitorDeviceId = "separate-monitor" };
        var nextCapture = initial with { CaptureId = "other-headphones" };
        RoutingChangePolicy.Validate(initial, nextMic, Protocol.DesktopFlag, busy: false);
        RoutingChangePolicy.Validate(initial, nextCapture, Protocol.MicFlag, busy: false);
        Reject(() => RoutingChangePolicy.Validate(initial, nextMic, Protocol.MicFlag, false),
            "The enabled microphone was rerouted without local pause");
        Reject(() => RoutingChangePolicy.Validate(initial, initial with { ExistingMicrophoneId = "another-capture" }, Protocol.MicFlag, false),
            "The enabled microphone changed its visible capture destination without local pause");
        Reject(() => RoutingChangePolicy.Validate(initial, nextCapture, Protocol.DesktopFlag, false),
            "Enabled desktop capture changed its endpoint without local pause");
        var permissions = new DuplexState(); permissions.SetLocal(3); permissions.SetRemote(0);
        Check.That(permissions.Snapshot.Effective == 0, "Synthetic peer should be paused");
        Reject(() => RoutingChangePolicy.Validate(initial, nextMic, permissions.Snapshot.Local, false),
            "A remote pause unlocked the locally authorized microphone route");
        Reject(() => RoutingChangePolicy.Validate(initial, nextCapture, permissions.Snapshot.Local, false),
            "A remote pause unlocked locally authorized desktop capture");
        Reject(() => RoutingChangePolicy.Validate(initial, nextMic, 0, busy: true),
            "A pending operation allowed microphone route changes");
        Reject(() => RoutingChangePolicy.Validate(initial, nextCapture, 0, busy: true),
            "A pending operation allowed desktop route changes");
        RoutingChangePolicy.Validate(initial, initial, 3, busy: true); // Levels/DSP do not alter routing.
        var application = initial with { CaptureApplication = true, CaptureProcessId = 123, CaptureProcessStartTicks = 456 };
        RoutingChangePolicy.Validate(initial, application, Protocol.MicFlag, false);
        Reject(() => RoutingChangePolicy.Validate(application, application with { CaptureProcessStartTicks = 789 }, 2, false),
            "Reused process identity changed an active capture route");
        var feedback = initial with { CaptureId = initial.ExistingDeviceId };
        RoutingChangePolicy.Validate(initial, feedback, Protocol.MicFlag, false);
        Reject(() => feedback.ValidateFlags(3), "A newly selected capture bypassed duplex feedback validation on resume");
        Reject(() => RoutingChangePolicy.Validate(feedback, feedback, 3, false),
            "An invalid duplex route was published for active directions");

        AudioRoutingOptions current = initial;
        int snapshots = 0;
        var source = new AudioRoutingSource(() => { snapshots++; return Volatile.Read(ref current); });
        var first = new RouteSink(); var second = new RouteSink();
        var opened = new List<string>();
        IAudioPlayback Open(string id)
        {
            opened.Add(id);
            return id switch { "first-cable" => first, "second-cable" => second, _ => throw new Exception("Unexpected output fallback") };
        }
        IAudioPlayback NoIntegrated(string _) => throw new Exception("Existing route opened integrated microphone");
        var levels = new AudioLevels();
        var frozenCapture = source.Snapshot(Protocol.DesktopFlag);
        var oldOutput = MicrophonePlayback.Open(source.Snapshot(Protocol.MicFlag), levels, NoIntegrated, Open);
        Check.That(snapshots == 2, "One hardware open sampled more than one routing configuration");
        oldOutput.Write([1, 0]);
        RoutingChangePolicy.Validate(current, nextMic, Protocol.DesktopFlag, false);
        Volatile.Write(ref current, nextMic);
        oldOutput.Write([2, 0]);
        Check.That(first.Writes == 2 && second.Writes == 0 && opened.SequenceEqual(new[] { "first-cable" }) &&
            frozenCapture.CaptureId == "headphones" && frozenCapture.ExistingDeviceId == "first-cable",
            "Changing paused microphone preferences mutated an opened route or restarted capture");
        oldOutput.Dispose();
        using (var resumed = MicrophonePlayback.Open(source.Snapshot(Protocol.MicFlag), levels, NoIntegrated, Open))
            resumed.Write([3, 0]);
        Check.That(snapshots == 3 && first.Disposals == 1 && second.Disposals == 1 && second.Writes == 1 &&
            opened.SequenceEqual(new[] { "first-cable", "second-cable" }),
            "Resuming microphone reused its stale destination or opened an unselected device");
        Volatile.Write(ref current, nextMic with { ExistingDeviceId = null });
        Reject(() => source.Snapshot(Protocol.MicFlag), "A missing new destination produced a usable microphone snapshot");
        Volatile.Write(ref current, nextMic with { MonitorEnabled = true, MonitorDeviceId = nextMic.ExistingDeviceId });
        Reject(() => source.Snapshot(Protocol.MicFlag), "A live route update bypassed duplicate monitor protection");
        Console.WriteLine("PASS independent local route changes, peer-pause guards, immutable worker snapshots and resume to selected output (synthetic sinks)");
    }
    private sealed class RouteSink : IAudioPlayback
    {
        public int Writes, Disposals;
        public void Write(byte[] pcm) { Writes++; }
        public void Dispose() { Disposals++; }
    }
    private static void Reject(Action action, string reason)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(reason);
    }
}
