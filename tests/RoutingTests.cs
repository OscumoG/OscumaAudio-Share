using OscumaAudioShare;

internal static class RoutingTests
{
    public static void Run()
    {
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
            MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = "custom-cable-input"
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
    private static void Reject(Action action, string reason)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(reason);
    }
}
