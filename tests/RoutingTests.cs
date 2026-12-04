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
        Console.WriteLine("PASS direct PC capture, integrated mic and optional monitoring routes");
    }
    private static void Reject(Action action, string reason)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(reason);
    }
}
