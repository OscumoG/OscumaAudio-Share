using System.Buffers.Binary;
using OscumaAudioShare;

internal static class MicrophonePlaybackTests
{
    public static void Run()
    {
        var levels = new AudioLevels { DesktopPercent = 7, MonitorPercent = 0 };
        var route = new AudioRoutingOptions("speakers", false, "integrated-but-not-selected", true, "headphones",
            MicrophoneDestinationMode.ExistingDevice, "vendor-independent-render-id", ExistingMicrophoneId: "paired-capture-id");
        var cable = new Sink();
        var monitor = new Sink();
        var opened = new List<string>();
        int integratedOpens = 0;
        IAudioPlayback OpenIntegrated(string id) { integratedOpens++; return new Sink(); }
        IAudioPlayback OpenRender(string id)
        {
            opened.Add(id);
            return id switch { "vendor-independent-render-id" => cable, "headphones" => monitor, _ => throw new Exception("Unexpected fallback") };
        }
        byte[] pcm = Pcm(-32768, -24000, -2, 0, 2, 24000, 32767);
        byte[] expected = pcm.ToArray();
        var outputs = MicrophonePlayback.Open(route, levels, OpenIntegrated, OpenRender);
        outputs.Write(pcm);
        Check.That(integratedOpens == 0 && opened.SequenceEqual(new[] { "vendor-independent-render-id", "headphones" }),
            "Existing mode opened KS or an unselected/default render device");
        Check.That(cable.Last.SequenceEqual(expected) && monitor.Last.All(b => b == 0) && pcm.SequenceEqual(expected),
            "The desktop/monitor level altered the microphone sent to the existing device");
        levels.MonitorPercent = 50;
        outputs.Write(pcm);
        Check.That(cable.Last.SequenceEqual(expected) && monitor.Last.SequenceEqual(Pcm(-16384, -12000, -1, 0, 1, 12000, 16383)),
            "Live monitor gain changed the cable samples or failed to apply");
        Check.That(opened.Count == 2 && cable.Writes == 2 && monitor.Writes == 2, "Level change reopened or duplicated a destination");
        outputs.Dispose(); outputs.Dispose();
        Check.That(cable.Disposals == 1 && monitor.Disposals == 1, "Stopping playback did not close both destinations exactly once");
        Reject<ObjectDisposedException>(() => outputs.Write(pcm), "A stopped microphone destination accepted stale audio");

        var own = new Sink();
        using (var integrated = MicrophonePlayback.Open(route with { MicrophoneMode = MicrophoneDestinationMode.Integrated, MonitorEnabled = false },
                   levels, id => { Check.That(id == "integrated-but-not-selected", "Wrong KS device selected"); return own; },
                   _ => throw new Exception("Integrated mode used a stale existing-device preference")))
            integrated.Write(pcm);
        Check.That(own.Last.SequenceEqual(expected) && own.Disposals == 1, "Integrated microphone changed its PCM or leaked");

        int attempts = 0;
        IAudioPlayback Unexpected(string _) { attempts++; throw new Exception("Invalid route opened hardware"); }
        Reject<InvalidOperationException>(() => MicrophonePlayback.Open(route with { ExistingDeviceId = null }, levels, Unexpected, Unexpected),
            "An absent cable fell back to the monitor");
        Reject<InvalidOperationException>(() => MicrophonePlayback.Open(route with { ExistingMicrophoneId = null }, levels, Unexpected, Unexpected),
            "A render endpoint without a selected capture partner was accepted as a microphone");
        Reject<InvalidOperationException>(() => MicrophonePlayback.Open(route with { MonitorDeviceId = route.ExistingDeviceId }, levels, Unexpected, Unexpected),
            "A duplicated monitor opened its endpoint twice");
        Check.That(attempts == 0, "Invalid routing opened an audio device before validation");

        var openFailure = new IOException("Selected device is gone");
        var calls = new List<string>();
        try
        {
            MicrophonePlayback.Open(route, levels, Unexpected, id => { calls.Add(id); throw openFailure; });
            throw new Exception("Missing selected device was silently replaced");
        }
        catch (IOException error) { Check.That(ReferenceEquals(error, openFailure), "Opening failure was replaced"); }
        Check.That(calls.SequenceEqual(new[] { route.ExistingDeviceId! }) && attempts == 0,
            "A failed existing output fell back to KS or another output");

        var first = new Sink { FailDispose = true };
        var monitorFailure = new IOException("Monitor unavailable");
        try
        {
            MicrophonePlayback.Open(route, levels, Unexpected, id => id == route.ExistingDeviceId ? first : throw monitorFailure);
            throw new Exception("Partially opened audio route was accepted");
        }
        catch (IOException error) { Check.That(ReferenceEquals(error, monitorFailure), "Rollback masked the original opening failure"); }
        Check.That(first.Disposals == 1, "A monitor opening failure leaked the existing device");

        var failing = new Sink { FailDispose = true };
        var remaining = new Sink();
        var closing = MicrophonePlayback.Open(route, levels, Unexpected, id => id == route.ExistingDeviceId ? failing : remaining);
        Reject<IOException>(closing.Dispose, "Closing failure disappeared");
        closing.Dispose();
        Check.That(failing.Disposals == 1 && remaining.Disposals == 1, "One closing failure leaked or closed twice another destination");
        Console.WriteLine("PASS existing microphone PCM, chosen endpoint only, independent live monitor, disposal and opening rollback (synthetic sinks)");
    }

    private static byte[] Pcm(params short[] values)
    {
        byte[] pcm = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), values[i]);
        return pcm;
    }
    private static void Reject<T>(Action action, string reason) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(reason);
    }
    private sealed class Sink : IAudioPlayback
    {
        public byte[] Last = [];
        public int Writes, Disposals;
        public bool FailDispose;
        public void Write(byte[] pcm) { Last = pcm.ToArray(); Writes++; }
        public void Dispose() { Disposals++; if (FailDispose) throw new IOException("Synthetic close failure"); }
    }
}
