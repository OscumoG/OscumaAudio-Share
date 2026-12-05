using OscumaAudioShare;

internal static class UsbAdbTests
{
    private const string Serial = "PHONE_A";
    private const string Devices = "List of devices attached\r\nPHONE_A device model:Pixel_8 transport_id:17\r\nPHONE_B device usb:2-1 model:Phone_B transport_id:23\r\n";
    private const int Port = 49821;
    private const string Routes = "UsbFfs tcp:3000 tcp:4000\nUsbFfs tcp:49821 tcp:49821\n";
    private static readonly string Executable = Path.Combine(Path.GetTempPath(), "Oscuma Audio SDK", "adb.exe");

    public static async Task Run()
    {
        var parsed = UsbAdbClient.ParseDevices(Devices +
            "PHONE_C unauthorized transport_id:24\nPHONE_D offline transport_id:25\n" +
            "192.168.1.8:5555 device model:Wireless transport_id:26\n" +
            "adb-ABC-random._adb-tls-connect._tcp device transport_id:27\n" +
            "emulator-5554 device model:Emulator transport_id:28\n");
        Check.That(parsed.Count == 4 && parsed[0].CanPrepare && !parsed[0].UsbReported && parsed[1].UsbReported,
            "ADB USB list lost native-Windows devices or included wireless/emulator transports");
        Check.That(!parsed[2].CanPrepare && !parsed[3].CanPrepare, "Unapproved/offline device can prepare USB");
        Check.That(!UsbAdbClient.ParseDevices("List of devices attached\nOLD device model:Old\n")[0].CanPrepare,
            "Old ADB without transport identity can own cleanup");
        Reject<InvalidDataException>(() => UsbAdbClient.ParseDevices("unexpected text"));
        Reject<InvalidDataException>(() => UsbAdbClient.ParseDevices(Devices + "DUP device transport_id:17\n"));
        Reject<InvalidDataException>(() => UsbAdbClient.ParseDevices("List of devices attached\nBAD device transport_id:0\n"));
        Reject<InvalidDataException>(() => UsbAdbClient.ParseReverse("UsbFfs tcp:49821 tcp:49821\nUsbFfs tcp:49821 tcp:1\n"));
        Reject<InvalidDataException>(() => UsbAdbClient.ParseReverse("invalid route\n"));
        Reject<InvalidDataException>(() => UsbAdbClient.ParseReverse(new string('x', UsbAdbProcessRunner.MaximumOutputCharacters + 1)));
        Reject<ArgumentException>(() => UsbAdbDiscovery.ValidateExecutablePath("adb.exe"));
        Reject<ArgumentException>(() => UsbAdbDiscovery.ValidateExecutablePath(Path.Combine(Path.GetTempPath(), "adb.cmd")));
        Reject<ArgumentException>(() => UsbAdbDiscovery.ValidateExecutablePath(Path.Combine(Path.GetTempPath(), "bad\0directory", "adb.exe")));
        string[] environmentNames = ["PATH", "ANDROID_HOME", "ANDROID_SDK_ROOT"];
        var savedEnvironment = environmentNames.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            Environment.SetEnvironmentVariable("PATH", "." + Path.PathSeparator + "\"not a full path" + Path.PathSeparator + "relative\nentry");
            Environment.SetEnvironmentVariable("ANDROID_HOME", "broken\r\nsdk");
            Environment.SetEnvironmentVariable("ANDROID_SDK_ROOT", "\"unterminated");
            string? discovered = UsbAdbDiscovery.FindInstalledExecutable();
            Check.That(discovered == null || Path.IsPathFullyQualified(discovered), "Malformed environment produced an ambiguous ADB executable");
        }
        finally
        {
            for (int i = 0; i < environmentNames.Length; i++) Environment.SetEnvironmentVariable(environmentNames[i], savedEnvironment[i]);
        }

        // These inspect the actual ProcessStartInfo and bounded readers without
        // starting ADB, using a shell, touching USB or opening a TCP listener.
        string oddSerial = "phone\";$(not-a-command)";
        string[] exact = ["-H", "localhost", "-P", "5037", "-s", oddSerial, "-t", "17", "reverse", "--list"];
        var start = UsbAdbProcessRunner.CreateStartInfo(Executable, exact);
        Check.That(!start.UseShellExecute && start.CreateNoWindow && start.ArgumentList.SequenceEqual(exact)
            && start.Arguments.Length == 0 && Path.IsPathFullyQualified(start.FileName), "ADB command uses shell concatenation or an ambiguous executable");
        Check.That(new[] { "ADB_SERVER_SOCKET", "ANDROID_ADB_SERVER_ADDRESS", "ANDROID_ADB_SERVER_PORT", "ANDROID_SERIAL", "ADB_TRACE" }
            .All(name => !start.Environment.ContainsKey(name)), "ADB inherits a remote server or device override");
        Check.That(start.Environment["ADB_MDNS_AUTO_CONNECT"] == "", "USB setup requested wireless discovery");
        string limited = await UsbAdbProcessRunner.ReadBoundedAsync(new StringReader("1234"), 4, default);
        Check.That(limited == "1234", "Exact-limit ADB output was truncated");
        bool overflow = false;
        await RejectAsync<InvalidDataException>(() => UsbAdbProcessRunner.ReadBoundedAsync(new StringReader("12345"), 4, default, () => overflow = true));
        Check.That(overflow, "Oversized ADB output did not signal process cancellation");
        Check.That(UsbAdbClient.SanitizeDetail("bad\ntext\u202e") == "bad text " && UsbAdbClient.SanitizeDetail(new string('a', 900)).Length == 800,
            "ADB error detail is not bounded or permits display controls");

        var device = parsed[0];
        var create = new ScriptedRunner();
        QueueCreate(create);
        create.Add(["devices", "-l"], Devices);
        create.Add(Device("reverse", "--list"), Routes);
        create.Add(["devices", "-l"], Devices);
        create.Add(Device("reverse", "--list"), Routes);
        create.Add(Device("reverse", "--remove", "tcp:49821"));
        var own = new UsbAdbClient(Executable, create);
        var created = await own.PrepareAsync(device, Port);
        Check.That(created.CreatedHere && created.Device.TransportId == 17 && created.Port == Port, "Created tunnel has wrong identity or ownership");
        await own.ValidateReadyAsync(Port);
        await RejectAsync<InvalidOperationException>(() => own.ValidateReadyAsync(Port + 1));
        await RejectAsync<InvalidOperationException>(() => own.PrepareAsync(parsed[1], Port));
        string removed = await own.ReleaseAsync();
        Check.That(own.Mapping == null && removed.Contains("retiró"), "Own USB tunnel was not released");
        create.Done();

        // An identical pre-existing tunnel can be used but never becomes ours.
        var reuseRunner = new ScriptedRunner();
        reuseRunner.Add(["devices", "-l"], Devices);
        reuseRunner.Add(Device("reverse", "--list"), Routes);
        var reuse = new UsbAdbClient(Executable, reuseRunner);
        Check.That(!(await reuse.PrepareAsync(device, Port)).CreatedHere, "Existing tunnel was claimed by this instance");
        Check.That((await reuse.ReleaseAsync()).Contains("conservó") && reuse.Mapping == null, "Existing tunnel was removed");
        reuseRunner.Done();

        var conflictRunner = new ScriptedRunner();
        conflictRunner.Add(["devices", "-l"], Devices);
        conflictRunner.Add(Device("reverse", "--list"), "UsbFfs tcp:49821 tcp:60000\n");
        var conflict = new UsbAdbClient(Executable, conflictRunner);
        await RejectAsync<IOException>(() => conflict.PrepareAsync(device, Port));
        Check.That(conflict.Mapping == null, "Foreign tunnel was adopted");
        conflictRunner.Done();

        var changedRunner = new ScriptedRunner();
        QueueCreate(changedRunner);
        changedRunner.Add(["devices", "-l"], Devices);
        changedRunner.Add(Device("reverse", "--list"), "UsbFfs tcp:49821 tcp:60000\n");
        var changed = new UsbAdbClient(Executable, changedRunner);
        await changed.PrepareAsync(device, Port);
        Check.That((await changed.ReleaseAsync()).Contains("conservó") && changed.Mapping == null,
            "Externally replaced route was removed");
        changedRunner.Done();

        // Same serial after replugging is a different transport: do not remove
        // a new connection's mapping based on stale UI selection or ownership.
        var replugRunner = new ScriptedRunner();
        QueueCreate(replugRunner);
        replugRunner.Add(["devices", "-l"], Devices.Replace("transport_id:17", "transport_id:99"));
        replugRunner.Add(["devices", "-l"], Devices.Replace("transport_id:17", "transport_id:99"));
        var replug = new UsbAdbClient(Executable, replugRunner);
        await replug.PrepareAsync(device, Port);
        await RejectAsync<IOException>(() => replug.ValidateReadyAsync(Port));
        Check.That((await replug.ReleaseAsync()).Contains("no está disponible"), "Cleanup targeted a replacement transport");
        replugRunner.Done();

        var missingRunner = new ScriptedRunner();
        QueueCreate(missingRunner);
        missingRunner.Add(["devices", "-l"], Devices);
        missingRunner.Add(Device("reverse", "--list"), "");
        var missing = new UsbAdbClient(Executable, missingRunner);
        await missing.PrepareAsync(device, Port);
        Check.That((await missing.ReleaseAsync()).Contains("desaparecido"), "Already missing mapping produced a removal");
        missingRunner.Done();

        // A competing creator is refused atomically by --no-rebind. The client
        // must not clean up a tunnel when creation acknowledgement is uncertain.
        foreach (Exception? failure in new Exception?[] { null, new TimeoutException("timeout"), new OperationCanceledException() })
        {
            var raceRunner = new ScriptedRunner();
            raceRunner.Add(["devices", "-l"], Devices);
            raceRunner.Add(Device("reverse", "--list"), "");
            raceRunner.Add(Device("reverse", "--no-rebind", "tcp:49821", "tcp:49821"), exit: 1, error: "cannot rebind existing socket", failure: failure);
            var race = new UsbAdbClient(Executable, raceRunner);
            await RejectAsync<IOException>(() => race.PrepareAsync(device, Port));
            Check.That(race.Mapping == null, "Failed creation acquired ownership");
            await race.ReleaseAsync();
            raceRunner.Done();
        }

        var cancelledRunner = new ScriptedRunner();
        var cancelled = new UsbAdbClient(Executable, cancelledRunner);
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            await RejectAsync<OperationCanceledException>(() => cancelled.PrepareAsync(device, Port, cancellation.Token));
        }
        cancelledRunner.Done();
        await RejectAsync<InvalidOperationException>(() => cancelled.PrepareAsync(parsed[2], Port));
        await RejectAsync<ArgumentOutOfRangeException>(() => cancelled.PrepareAsync(device, 1));
        cancelledRunner.Done();

        // If creation was acknowledged but verification fails, keep ownership
        // available for a later bounded cleanup rather than losing the handle.
        var verifyRunner = new ScriptedRunner();
        verifyRunner.Add(["devices", "-l"], Devices);
        verifyRunner.Add(Device("reverse", "--list"), "");
        verifyRunner.Add(Device("reverse", "--no-rebind", "tcp:49821", "tcp:49821"));
        verifyRunner.Add(Device("reverse", "--list"), failure: new TimeoutException("verify"));
        verifyRunner.Add(["devices", "-l"], Devices);
        verifyRunner.Add(Device("reverse", "--list"), Routes);
        verifyRunner.Add(Device("reverse", "--remove", "tcp:49821"));
        var verify = new UsbAdbClient(Executable, verifyRunner);
        await RejectAsync<TimeoutException>(() => verify.PrepareAsync(device, Port));
        Check.That(verify.Mapping?.CreatedHere == true, "Acknowledged creation lost its cleanup handle");
        await verify.ReleaseAsync();
        verifyRunner.Done();

        Console.WriteLine("PASS USB ADB local-server arguments, bounded output, device selection, cancellation and owned mapping cleanup (simulated ADB; no USB hardware)");
    }

    private static void QueueCreate(ScriptedRunner runner)
    {
        runner.Add(["devices", "-l"], Devices);
        runner.Add(Device("reverse", "--list"), "UsbFfs tcp:3000 tcp:4000\n");
        runner.Add(Device("reverse", "--no-rebind", "tcp:49821", "tcp:49821"));
        runner.Add(Device("reverse", "--list"), Routes);
    }

    private static string[] Device(params string[] tail) => ["-s", Serial, "-t", "17", .. tail];
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private sealed class ScriptedRunner : IUsbAdbRunner
    {
        private sealed record Reply(string[] Arguments, UsbAdbCommandResult Result, Exception? Failure);
        private readonly Queue<Reply> replies = new();
        public void Add(string[] arguments, string output = "", int exit = 0, string error = "", Exception? failure = null)
            => replies.Enqueue(new(arguments, new(exit, output, error), failure));
        public Task<UsbAdbCommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Check.That(executable == Executable, "Selected adb.exe path changed");
            Check.That(arguments.Take(4).SequenceEqual(new[] { "-H", "localhost", "-P", "5037" }), "ADB did not force the local server with supported daemon startup");
            Check.That(replies.Count > 0, "Unexpected ADB mutation or command: " + string.Join(" ", arguments));
            var next = replies.Dequeue();
            Check.That(arguments.Skip(4).SequenceEqual(next.Arguments), "Wrong device, route or ADB command: " + string.Join(" ", arguments));
            if (next.Failure != null) return Task.FromException<UsbAdbCommandResult>(next.Failure);
            return Task.FromResult(next.Result);
        }
        public void Done() => Check.That(replies.Count == 0, "USB operation skipped a required preflight or verification");
    }
}
