using OscumaAudioShare;

internal static class ApplicationCaptureTests
{
    public static void Run()
    {
        var tree = new Dictionary<int, int> { [10] = 5, [11] = 10, [12] = 11, [20] = 5, [21] = 20, [5] = 0 };
        foreach (int forbidden in new[] { 0, 5, 10, 11, 12 })
            Check.That(ProcessCapturePolicy.IsRelated(forbidden, 10, tree), "Process capture accepted own/child/ancestor identity");
        Check.That(!ProcessCapturePolicy.IsRelated(20, 10, tree) && !ProcessCapturePolicy.IsRelated(21, 10, tree),
            "Unrelated applications were rejected");
        var cyclic = new Dictionary<int, int> { [1] = 2, [2] = 1, [10] = 0 };
        Check.That(ProcessCapturePolicy.IsRelated(1, 10, cyclic), "Malformed cyclic ancestry was accepted");

        var process = new AudioRoutingOptions(null, false, "ks-input", true, "headphones",
            CaptureProcessId: 20, CaptureProcessStartTicks: 123456, CaptureApplication: true);
        process.ValidateFlags(3);
        Check.That(process.CanShareDesktop && process.SupportsDuplex, "Application capture unexpectedly needs an endpoint loopback");
        var absent = process with { CaptureProcessId = null };
        Check.That(!absent.CanShareDesktop, "Missing application was replaced by another capture source");
        absent.ValidateFlags(1);
        try { absent.ValidateFlags(2); throw new Exception("Missing application accepted for desktop audio"); }
        catch (InvalidOperationException) { }
        var endpoint = process with { CaptureApplication = false };
        Check.That(!endpoint.CanShareDesktop, "An inactive application ID changed endpoint routing");
        var duplicate = process with { MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = "headphones",
            ExistingMicrophoneId = "paired-capture" };
        Check.That(!duplicate.SupportsDuplex, "Application capture bypassed the duplicate monitor guard");
        Console.WriteLine("PASS per-application process tree exclusion and routing identity guards");
    }
}
