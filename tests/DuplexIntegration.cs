using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OscumaAudioShare;

internal static class DuplexIntegration
{
    public static async Task Run(string classes)
    {
        await RunDuplex(classes);
        await RunTelemetry(classes);
        await RunOpus(classes);
        await RejectPair(classes, false);
        await RejectPair(classes, true);
        await RejectPair(classes, false, true);
        await RejectPair(classes, true, true);
        await RejectUnnegotiatedOpus(classes);
        await StopFromServer(classes);
        await StalledNetworkWriter();
    }

    private static async Task RunOpus(string classes)
    {
        var audio = new SyntheticAudio(lossy: true);
        AudioQualitySettings quality = new() { Codec = "opus", BitrateKbps = 128 };
        var server = new ServerSession(0, audio, _ => { }, System.Net.IPAddress.Loopback, () => Volatile.Read(ref quality));
        var task = server.RunAsync(); await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "Opus listen");
            await peer.Command("QUALITY opus", "OK");
            await peer.Connect(server.ListeningPort, server.EnhancedPairCode);
            await Check.Eventually(() => server.OpusNegotiated, "Opus T2 capabilities");
            Check.That(audio.Opened == 0, "Opus negotiation opened audio");
            server.SetFlags(3); await peer.Flags(3); await Active(server, peer, 3); await BothProgress(audio, peer);
            await Check.Eventually(() => server.Statistics.MicRmsDbfs > -30, "Opus microphone decoded actual signal");
            await peer.Command("SIGNAL", "NONZERO"); await peer.Command("ACTIVE_QUALITY", "opus");
            Check.That(server.ActiveDesktopQuality?.Codec == "opus", "Selected Opus not active");

            await peer.Command("STALL_PLAY 1", "OK"); long mic = audio.MicBytes;
            await Check.Eventually(() => audio.MicBytes > mic + 20000, "Opus mic continues during stalled output");
            await peer.Command("QUEUE_OVERFLOW", "DROPPED");
            await peer.Flags(1); await Active(server, peer, 1);
            await Check.Eventually(() => audio.CaptureActive == 0, "Opus desktop capture release");
            await OnlyMicProgress(audio, peer); await peer.Command("STALL_PLAY 0", "OK");
            await peer.Flags(3); await Active(server, peer, 3); await BothProgress(audio, peer);
            await peer.Flags(2); await Active(server, peer, 2); await OnlyDesktopProgress(audio, peer);
            await peer.Flags(3); await Active(server, peer, 3); await BothProgress(audio, peer);

            // Source quality changes must not splice compressed streams while
            // capture remains active. The next activation latches the selection.
            Volatile.Write(ref quality, new AudioQualitySettings());
            await peer.Command("QUALITY pcm", "OK");
            Check.That(server.ActiveDesktopQuality?.Codec == "opus", "Quality update changed active codec mid-frame");
            await peer.Command("ACTIVE_QUALITY", "opus");
            server.SetFlags(1); await Active(server, peer, 1);
            server.SetFlags(3); await Active(server, peer, 3); await BothProgress(audio, peer);
            Check.That(server.ActiveDesktopQuality?.Codec == "pcm", "PC PCM selection not applied after reactivation");
            await peer.Flags(2); await Active(server, peer, 2); await peer.Flags(3); await Active(server, peer, 3); await BothProgress(audio, peer);
            await peer.Command("ACTIVE_QUALITY", "pcm");
            Check.That(audio.Invalid == 0 && (await peer.Stats()).Invalid == 0, "Codec switch damaged native PCM routing");
            server.Stop(); await ObserveStopped(task); Check.That(audio.Active == 0, "Opus audio leaked on stop");
        }
        finally { server.Stop(); await ObserveStopped(task); }
        Console.WriteLine("PASS C#↔Java Opus duplex over TLS, actual decoded signal, bounded stalled playback, independent toggles and next-activation PCM switching");
    }

    private static async Task RunTelemetry(string classes)
    {
        var audio = new SyntheticAudio();
        var server = new ServerSession(0, audio, _ => { }, System.Net.IPAddress.Loopback);
        var task = server.RunAsync();
        await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "telemetry listen");
            await peer.Connect(server.ListeningPort, server.EnhancedPairCode);
            await Check.Eventually(() => server.IsConnected && server.Statistics.RttMs.HasValue, "negotiated TLS ping/pong");
            Check.That(server.Statistics.RttMs is >= 0 and < 3000, "RTT outside actual probe deadline");
            Check.That(audio.Opened == 0 && (await peer.Stats()).MicOpened == 0, "Telemetry opened audio without consent");
            Check.That(server.Statistics.MicPeakDbfs == -96 && server.Statistics.DesktopPeakDbfs == -96, "Idle meters not silent");
            server.SetFlags(3); await peer.Flags(3); await Active(server, peer, 3); await BothProgress(audio, peer);
            var measured = server.Statistics;
            Check.That(measured.TxBytes > 100 && measured.RxBytes > 100 && measured.MicPeakDbfs > -96 && measured.DesktopPeakDbfs > -96,
                "Transport counters or PCM meters not measured");
            string pair = server.PairCode;
            server.Stop(); await ObserveStopped(task);
            Check.That(server.PairCode == pair && server.EnhancedPairCode == pair + ":T2", "Final UI poll cannot read pairing code after certificate disposal");
            Check.That(!server.IsConnected && audio.Active == 0, "Telemetry shutdown retained connected state/audio");
        }
        finally { server.Stop(); await ObserveStopped(task); }
        Console.WriteLine("PASS negotiated TLS telemetry, genuine RTT/PCM meters, no idle audio, legacy compatibility retained");
    }

    private static async Task RunDuplex(string classes)
    {
        var audio = new SyntheticAudio();
        var server = new ServerSession(0, audio, _ => { }, System.Net.IPAddress.Loopback);
        var task = server.RunAsync();
        await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "server listen");
            Check.That(server.ListeningAddress.Equals(System.Net.IPAddress.Loopback), "USB listener escaped the loopback interface");
            await peer.Connect(server.ListeningPort, server.PairCode);
            await Check.Eventually(async () => (await peer.Stats()).Connected, "TLS authenticated");
            await Task.Delay(150);
            var idle = await peer.Stats();
            Check.That(idle.MicOpened == 0 && idle.PlayOpened == 0 && audio.Opened == 0, "Connecting opened audio before consent");

            // One endpoint alone must not start either audio direction.
            server.SetFlags(3);
            await Task.Delay(150);
            Check.That(audio.Opened == 0 && (await peer.Stats()).MicOpened == 0, "Single-sided flags opened audio");
            await peer.Flags(3);
            await Active(server, peer, 3);
            await BothProgress(audio, peer);
            Console.WriteLine("PASS both directions carry PCM concurrently over authenticated TLS");

            // Each side can independently stop its microphone direction.
            await peer.Flags(2);
            await Active(server, peer, 2);
            await Check.Eventually(async () => (await peer.Stats()).MicActive == 0 && audio.PlayActive == 0, "Android mic stopped");
            await OnlyDesktopProgress(audio, peer);
            await peer.Flags(3);
            await Active(server, peer, 3);
            await BothProgress(audio, peer);
            server.SetFlags(2);
            await Active(server, peer, 2);
            await Check.Eventually(async () => (await peer.Stats()).MicActive == 0 && audio.PlayActive == 0, "Windows mic permission stopped capture");
            await OnlyDesktopProgress(audio, peer);

            // Each side can independently stop PC audio while the microphone keeps running.
            server.SetFlags(3);
            await Active(server, peer, 3);
            server.SetFlags(1);
            await Active(server, peer, 1);
            await Check.Eventually(async () => audio.CaptureActive == 0 && (await peer.Stats()).PlayActive == 0, "Windows desktop capture stopped");
            await OnlyMicProgress(audio, peer);
            server.SetFlags(3);
            await Active(server, peer, 3);
            await peer.Flags(1);
            await Active(server, peer, 1);
            await Check.Eventually(async () => audio.CaptureActive == 0 && (await peer.Stats()).PlayActive == 0, "Android receive permission stopped capture");
            await OnlyMicProgress(audio, peer);
            Console.WriteLine("PASS independent toggles from either endpoint release only their direction");

            await peer.Flags(3);
            await Active(server, peer, 3);
            // A temporarily unavailable input/output must not occupy the sole network writer.
            await peer.Command("STALL_MIC 1", "OK");
            long played = (await peer.Stats()).Played;
            await Check.Eventually(async () => (await peer.Stats()).Played > played + 1920, "desktop continues during silent mic device");
            await peer.Command("STALL_MIC 0", "OK");
            await peer.Command("STALL_PLAY 1", "OK");
            long mic = audio.MicBytes;
            await Check.Eventually(() => audio.MicBytes > mic + 960, "mic continues during stalled speaker");
            await peer.Flags(1);
            await Check.Eventually(async () => (await peer.Stats()).PlayActive == 0, "stalled speaker released on disable");
            await peer.Command("STALL_PLAY 0", "OK");
            await peer.Flags(3);
            await Active(server, peer, 3);
            await BothProgress(audio, peer);

            for (int i = 0; i < 8; i++)
            {
                server.SetFlags(2); server.SetFlags(3);
                await peer.Flags(1); await peer.Flags(3);
            }
            await BothProgress(audio, peer);
            server.SetFlags(0); await peer.Flags(0);
            await Active(server, peer, 0);
            await Check.Eventually(async () => audio.Active == 0 && (await peer.Stats()).Active == 0, "all devices released while connection remains");
            // Longer than the 10 s read timeout: both idle writers must send heartbeats.
            await Task.Delay(11000);
            var paused = await peer.Stats();
            Check.That(paused.Connected && !paused.Ended && !task.IsCompleted, "Paused duplex connection lost its heartbeat");
            Check.That(paused.Invalid == 0 && audio.Invalid == 0, "PCM sample ordering or byte order corrupted");
            server.SetFlags(3); await peer.Flags(3);
            await Active(server, peer, 3);
            await BothProgress(audio, peer);
            await peer.Command("STOP", "STOPPED");
            await ObserveStopped(task);
            var ended = await peer.Stats();
            Check.That(ended.Ended && ended.Active == 0 && audio.Active == 0, "Client stop leaked an audio device");
            Console.WriteLine("PASS rapid toggles, stalled device, idle heartbeats and client shutdown");
        }
        finally { server.Stop(); await ObserveStopped(task); }
    }

    private static async Task RejectPair(string classes, bool wrongFingerprint, bool enhanced = false)
    {
        var audio = new SyntheticAudio();
        var server = new ServerSession(0, audio, _ => { });
        var task = server.RunAsync();
        await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "rejection test listen");
            char[] bad = (enhanced ? server.EnhancedPairCode : server.PairCode).ToCharArray();
            int at = wrongFingerprint ? 33 : 0;
            bad[at] = bad[at] == '0' ? '1' : '0';
            await peer.Connect(server.ListeningPort, new string(bad));
            await Check.Eventually(async () => (await peer.Stats()).Ended, "bad pairing rejected");
            var result = await peer.Stats();
            Check.That(!result.Connected && result.MicOpened == 0 && result.PlayOpened == 0 && audio.Opened == 0,
                "Unauthenticated session reached audio devices");
            await ObserveStopped(task);
        }
        finally { server.Stop(); await ObserveStopped(task); }
        Console.WriteLine("PASS rejected incorrect " + (wrongFingerprint ? "certificate fingerprint" : "pairing secret") + (enhanced ? " with T2 negotiation" : ""));
    }

    private static async Task RejectUnnegotiatedOpus(string classes)
    {
        var audio = new SyntheticAudio();
        var server = new ServerSession(0, audio, _ => { }, System.Net.IPAddress.Loopback, () => new() { Codec = "opus" });
        var task = server.RunAsync(); await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "legacy codec rejection listen");
            await peer.Connect(server.ListeningPort, server.PairCode);
            await Check.Eventually(() => server.IsConnected, "legacy codec rejection connected");
            bool rejected = false; try { server.SetFlags(2); } catch (InvalidOperationException) { rejected = true; }
            Check.That(rejected && server.State.Local == 0 && audio.Opened == 0, "Unnegotiated Opus opened audio");
            server.SetFlags(0);
            await peer.Command("QUALITY opus", "OK");
            await peer.Command("TRY_FLAGS 1", "REJECTED");
            await peer.Flags(0);
            Check.That((await peer.Stats()).MicOpened == 0, "Unnegotiated Android Opus opened audio");
        }
        finally { server.Stop(); await ObserveStopped(task); }
        Console.WriteLine("PASS unnegotiated Opus rejected before activation while pause remains available");
    }

    private static async Task StopFromServer(string classes)
    {
        var audio = new SyntheticAudio();
        var server = new ServerSession(0, audio, _ => { });
        var task = server.RunAsync();
        await using var peer = await JavaPeer.Start(classes);
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "reconnect listen");
            await peer.Connect(server.ListeningPort, server.PairCode);
            await Check.Eventually(async () => (await peer.Stats()).Connected, "fresh connection");
            server.SetFlags(3); await peer.Flags(3);
            await Active(server, peer, 3);
            await BothProgress(audio, peer);
            server.Stop();
            await ObserveStopped(task);
            await Check.Eventually(async () => (await peer.Stats()).Ended, "server stop propagated");
            Check.That(audio.Active == 0 && (await peer.Stats()).Active == 0, "Server stop leaked devices");
        }
        finally { server.Stop(); await ObserveStopped(task); }
        Console.WriteLine("PASS fresh session and server shutdown release both audio directions");
    }

    private static async Task StalledNetworkWriter()
    {
        var audio = new SyntheticAudio(fastCapture: true);
        var server = new ServerSession(0, audio, _ => { });
        server.SetFlags(3);
        var task = server.RunAsync();
        using var client = new TcpClient { NoDelay = true, ReceiveBufferSize = 1024, SendBufferSize = 4096 };
        using var stopSender = new CancellationTokenSource();
        Task? sender = null;
        try
        {
            await Check.Eventually(() => server.ListeningPort > 0, "network stall listen");
            string[] pair = server.PairCode.Split(':');
            await client.ConnectAsync("127.0.0.1", server.ListeningPort);
            using var tls = new SslStream(client.GetStream(), false, (_, certificate, _, _) =>
                certificate != null && certificate.GetCertHashString(HashAlgorithmName.SHA256) == pair[1]);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            { TargetHost = "OscumaAudio Share", EnabledSslProtocols = SslProtocols.Tls12 });
            await Protocol.WriteAsync(tls, Protocol.Auth, Encoding.ASCII.GetBytes(pair[0]), default);
            Check.That((await Protocol.ReadAsync(tls, default)).Kind == Protocol.Ack, "Stall peer failed authentication");
            await Protocol.WriteAsync(tls, Protocol.Flags, [3], default);
            var permissions = await Protocol.ReadAsync(tls, default);
            Check.That(permissions.Kind == Protocol.Flags && permissions.Payload[0] == 3, "Unexpected stall peer flags");
            // From here the peer deliberately never reads desktop PCM, but keeps sending mic PCM.
            sender = Task.Run(async () =>
            {
                byte[] pcm = new byte[960];
                for (int i = 0; i < pcm.Length; i += 2) { pcm[i] = 0x34; pcm[i + 1] = 0x12; }
                while (!stopSender.IsCancellationRequested)
                {
                    await Protocol.WriteAsync(tls, Protocol.Mic, pcm, stopSender.Token);
                    await Task.Delay(5, stopSender.Token);
                }
            });
            long lastSent = -1, unchangedSince = Environment.TickCount64;
            await Check.Eventually(() =>
            {
                long sent = server.DesktopFramesSent;
                if (!server.DesktopWritePending || sent != lastSent)
                { lastSent = sent; unchangedSince = Environment.TickCount64; return false; }
                return Environment.TickCount64 - unchangedSince >= 120 && audio.Produced > sent + 6;
            }, "outgoing TLS write is blocked, proven by pending write and stationary send counter", 2200);
            long received = audio.MicBytes;
            await Check.Eventually(() => audio.MicBytes > received + 1920, "mic playback progresses despite blocked desktop TLS writer", 500);
            var clock = Stopwatch.StartNew();
            server.SetFlags(1);
            await Check.Eventually(() => audio.CaptureActive == 0, "desktop capture stops independently of blocked TLS write", 500);
            Check.That(clock.ElapsedMilliseconds < 500 && audio.PlayActive == 1, "Network block held capture open or stopped microphone playback");
            server.Stop();
            await ObserveStopped(task);
            Check.That(audio.Active == 0, "Blocked network shutdown leaked audio devices");
            Console.WriteLine("PASS actual TLS backpressure: mic continues and capture disables within 500 ms");
        }
        finally
        {
            stopSender.Cancel(); client.Close(); server.Stop();
            if (sender != null)
            {
                try { await sender.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
            }
            await ObserveStopped(task);
        }
    }

    private static Task Active(ServerSession server, JavaPeer peer, int flags)
        => Check.Eventually(async () => server.State.Effective == flags && (await peer.Stats()).Effective == flags, "effective flags " + flags);
    private static async Task BothProgress(SyntheticAudio audio, JavaPeer peer)
    {
        long mic = audio.MicBytes, desktop = (await peer.Stats()).Played;
        await Check.Eventually(async () => audio.MicBytes >= mic + 1920 && (await peer.Stats()).Played >= desktop + 3840,
            "simultaneous microphone and desktop PCM");
        Check.That(audio.Invalid == 0 && (await peer.Stats()).Invalid == 0, "Received PCM differs from generated samples");
    }
    private static async Task OnlyDesktopProgress(SyntheticAudio audio, JavaPeer peer)
    {
        await Task.Delay(100); // Allow an already committed TLS frame to drain.
        long mic = audio.MicBytes, desktop = (await peer.Stats()).Played;
        await Check.Eventually(async () => (await peer.Stats()).Played > desktop + 3840, "desktop continues with mic off");
        Check.That(audio.MicBytes == mic, "Microphone continued after disabling it");
    }
    private static async Task OnlyMicProgress(SyntheticAudio audio, JavaPeer peer)
    {
        await Task.Delay(100);
        long mic = audio.MicBytes, desktop = (await peer.Stats()).Played;
        await Check.Eventually(() => audio.MicBytes > mic + 1920, "mic continues with desktop off");
        Check.That((await peer.Stats()).Played == desktop, "Desktop continued after disabling it");
    }
    private static async Task ObserveStopped(Task task)
    {
        try { await task.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException) { }
    }
}

internal sealed class SyntheticAudio(bool fastCapture = false, bool lossy = false) : IAudioBackend
{
    private int captureOpened, captureClosed, playOpened, playClosed, invalid;
    private long micBytes, produced;
    public int CaptureActive => Volatile.Read(ref captureOpened) - Volatile.Read(ref captureClosed);
    public int PlayActive => Volatile.Read(ref playOpened) - Volatile.Read(ref playClosed);
    public int Active => CaptureActive + PlayActive;
    public int Opened => Volatile.Read(ref captureOpened) + Volatile.Read(ref playOpened);
    public int Invalid => Volatile.Read(ref invalid);
    public long MicBytes => Interlocked.Read(ref micBytes);
    public long Produced => Interlocked.Read(ref produced);
    public IAudioCapture CreateCapture(Action<byte[]> onData, Action<Exception> onError)
    { Interlocked.Increment(ref captureOpened); return new Capture(this, onData, fastCapture); }
    public IAudioPlayback CreatePlayback(Action<Exception> onError)
    { Interlocked.Increment(ref playOpened); return new Playback(this); }
    private sealed class Capture(SyntheticAudio owner, Action<byte[]> data, bool fast) : IAudioCapture
    {
        private Timer? timer;
        private int disposed;
        public void Start() => timer = new Timer(_ =>
        {
            byte[] pcm = new byte[fast ? 3840 : 1920];
            for (int i = 0; i < pcm.Length; i += 4)
            {
                if (owner.IsLossy)
                {
                    short left = (short)Math.Round(10000 * Math.Sin(i / 4 * 2 * Math.PI * 1000 / 48000));
                    short right = (short)Math.Round(5000 * Math.Sin(i / 4 * 2 * Math.PI * 2000 / 48000));
                    pcm[i] = (byte)left; pcm[i + 1] = (byte)(left >> 8); pcm[i + 2] = (byte)right; pcm[i + 3] = (byte)(right >> 8);
                }
                else { pcm[i] = 0x21; pcm[i + 1] = 0x43; pcm[i + 2] = 0x65; pcm[i + 3] = 0x07; }
            }
            Interlocked.Increment(ref owner.produced); data(pcm);
        }, null, 0, fast ? 1 : 10);
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            timer?.Dispose(); Interlocked.Increment(ref owner.captureClosed);
        }
    }
    private sealed class Playback(SyntheticAudio owner) : IAudioPlayback
    {
        private int disposed;
        public void Write(byte[] pcm)
        {
            if (disposed != 0) throw new IOException("Playback used after disposal");
            if (!owner.IsLossy) for (int i = 0; i < pcm.Length; i += 2)
                if (pcm[i] != 0x34 || pcm[i + 1] != 0x12) { Interlocked.Increment(ref owner.invalid); break; }
            Interlocked.Add(ref owner.micBytes, pcm.Length);
        }
        public void Dispose()
        { if (Interlocked.Exchange(ref disposed, 1) == 0) Interlocked.Increment(ref owner.playClosed); }
    }
    private bool IsLossy => lossy;
}

internal readonly record struct PeerStats(bool Connected, bool Ended, int Effective, int MicOpened, int MicClosed,
    int PlayOpened, int PlayClosed, long Played, long Captured, int Invalid)
{
    public int MicActive => MicOpened - MicClosed;
    public int PlayActive => PlayOpened - PlayClosed;
    public int Active => MicActive + PlayActive;
}
internal sealed class JavaPeer : IAsyncDisposable
{
    private readonly Process process;
    private readonly Task<string> stderr;
    private JavaPeer(Process process) { this.process = process; stderr = process.StandardError.ReadToEndAsync(); }
    public static async Task<JavaPeer> Start(string classes)
    {
        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        string java = javaHome == null ? "java" : Path.Combine(javaHome, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");
        var start = new ProcessStartInfo(java) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-cp"); start.ArgumentList.Add(classes); start.ArgumentList.Add("com.oscuma.audioshare.JavaDuplexPeer");
        var peer = new JavaPeer(Process.Start(start) ?? throw new Exception("Cannot start JVM"));
        Check.That(await peer.ReadLine() == "READY", "JVM state tests failed");
        return peer;
    }
    private async Task<string> ReadLine()
    {
        var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
        if (line != null) return line;
        throw new Exception("Java peer exited: " + await stderr);
    }
    public async Task Command(string command, string expected)
    {
        await process.StandardInput.WriteLineAsync(command); await process.StandardInput.FlushAsync();
        Check.That(await ReadLine() == expected, "Unexpected Java peer response");
    }
    public Task Connect(int port, string code) => Command($"CONNECT {port} {code}", "STARTED");
    public Task Flags(int flags) => Command("FLAGS " + flags, "OK");
    public async Task<PeerStats> Stats()
    {
        await process.StandardInput.WriteLineAsync("STATS"); await process.StandardInput.FlushAsync();
        string[] p = (await ReadLine()).Split(' ');
        Check.That(p.Length == 11 && p[0] == "STATS", "Malformed peer statistics");
        return new(p[1] == "1", p[2] == "1", int.Parse(p[3]), int.Parse(p[4]), int.Parse(p[5]),
            int.Parse(p[6]), int.Parse(p[7]), long.Parse(p[8]), long.Parse(p[9]), int.Parse(p[10]));
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!process.HasExited)
            { await process.StandardInput.WriteLineAsync("QUIT"); await process.StandardInput.FlushAsync(); }
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { if (!process.HasExited) process.Kill(true); process.Dispose(); }
    }
}
