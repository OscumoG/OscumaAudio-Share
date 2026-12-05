using OscumaAudioShare;

await ProtocolTests.Run();
StateTests.Run();
RoutingTests.Run();
MicrophoneDestinationTests.Run();
MicrophonePlaybackTests.Run();
AudioPreferencesTests.Run();
AudioShareCaptureTests.Run();
DspTests.Run();
OpusCodecTests.Run();
await StudioInterfaceTests.Run();
await WindowsSessionStoreTests.Run();
WindowsSingleInstanceTests.Run();
await SessionRoutingTests.Run();
ApplicationCaptureTests.Run();
await UsbAdbTests.Run();
MicrophoneProtocolTests.Run();
InstallerTests.Run();
Console.WriteLine("PASS C# framing, validation and independent direction lifetimes");
if (args.Length == 2 && args[0] == "--java-classes")
{
    await DuplexIntegration.Run(args[1]);
    await OpusCodecTests.CrossLanguage(args[1]);
    Console.WriteLine("PASS real C# / Java TLS duplex sessions (synthetic audio devices)");
}
else if (args.Length != 0) throw new ArgumentException("Usage: --java-classes DIRECTORY");

internal static class Check
{
    public static void That(bool condition, string reason)
    { if (!condition) throw new Exception(reason); }
    public static async Task Eventually(Func<Task<bool>> condition, string reason, int milliseconds = 8000)
    {
        long deadline = Environment.TickCount64 + milliseconds;
        do { if (await condition()) return; await Task.Delay(20); } while (Environment.TickCount64 < deadline);
        throw new Exception("Timed out: " + reason);
    }
    public static Task Eventually(Func<bool> condition, string reason, int milliseconds = 8000)
        => Eventually(() => Task.FromResult(condition()), reason, milliseconds);
}

internal static class ProtocolTests
{
    public static async Task Run()
    {
        using var stream = new MemoryStream();
        await Protocol.WriteAsync(stream, Protocol.Flags, [3], default);
        await Protocol.WriteAsync(stream, Protocol.Mic, [0x12, 0x34], default);
        Check.That(Convert.ToHexString(stream.ToArray()) == "03000000010301000000021234", "Wire format changed");
        stream.Position = 0;
        var a = await Protocol.ReadAsync(stream, default);
        var b = await Protocol.ReadAsync(stream, default);
        Check.That(a.Kind == 3 && a.Payload[0] == 3 && b.Kind == 1 && b.Payload[1] == 0x34, "Decoded frames differ");
        foreach (var malformed in new byte[][] {
            [2, 0x7f, 0xff, 0xff, 0xff], [2, 0xff, 0xff, 0xff, 0xff],
            [1, 0, 0, 0, 1], [2, 0, 0, 0, 2], [99, 0, 0, 0, 0],
            [3, 0, 0, 0, 1, 4], [3, 0, 0, 0, 1, 0x80], [4, 0, 0, 0, 33] })
        {
            try { await Protocol.ReadAsync(new MemoryStream(malformed), default); throw new Exception("Malformed frame accepted"); }
            catch (InvalidDataException) { }
        }
        foreach (var truncated in new byte[][] { [], [1, 0], [1, 0, 0, 0, 2, 0x12] })
        {
            try { await Protocol.ReadAsync(new MemoryStream(truncated), default); throw new Exception("Truncated frame accepted"); }
            catch (EndOfStreamException) { }
        }
    }
}

internal static class StateTests
{
    public static void Run()
    {
        for (int local = 0; local < 4; local++)
        for (int remote = 0; remote < 4; remote++)
        {
            var state = new DuplexState();
            state.SetLocal(local); state.SetRemote(remote);
            Check.That(state.Snapshot.Effective == (local & remote), "One-sided permission started audio");
        }
        var s = new DuplexState();
        s.SetLocal(3); s.SetRemote(3);
        var before = s.Snapshot;
        s.Enqueue(1, before.MicGeneration, [0x34, 0x12]);
        s.Enqueue(2, before.DesktopGeneration, [1, 2, 3, 4]);
        s.SetLocal(2); s.SetLocal(3); // Both transitions happen before any audio worker runs.
        Check.That(!s.IsCurrent(1, before.MicGeneration), "Old microphone callback survived off/on");
        Check.That(!s.TryDequeue(1, out _), "Muted microphone queue was replayed");
        Check.That(s.IsCurrent(2, before.DesktopGeneration) && s.TryDequeue(2, out _), "Microphone toggle interrupted desktop audio");
        s.Enqueue(1, before.MicGeneration, [0x34, 0x12]);
        Check.That(!s.TryDequeue(1, out _), "Disposed capture callback entered new session epoch");
        long epoch = s.Snapshot.MicGeneration;
        for (byte i = 0; i < 10; i++) s.Enqueue(1, epoch, [i, 0]);
        int dequeued = 0;
        while (s.TryDequeue(1, out var item))
        { Check.That(item.Pcm[0] == 4 + dequeued, "Overflow did not discard oldest PCM"); dequeued++; }
        Check.That(dequeued == 6, "Audio queue is not bounded to six packets");
        s.SetRemote(1); s.SetRemote(3);
        Check.That(s.Snapshot.MicGeneration == epoch, "Desktop toggle restarted mic");
        s.Reset();
        Check.That(s.Snapshot.Effective == 0 && !s.IsCurrent(1, epoch), "Stop failed to invalidate audio");
    }
}
