using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using OscumaAudioShare;

internal static class SessionRoutingTests
{
    public static async Task Run()
    {
        var identity = ServerIdentity.Create();
        foreach (int direction in new[] { Protocol.MicFlag, Protocol.DesktopFlag })
        {
            await PausedOpeningKeepsSession(direction, failOpening: true, identity);
            await PausedOpeningKeepsSession(direction, failOpening: false, identity);
            await CurrentOpeningFailureIsReported(direction, identity);
        }
        Console.WriteLine("PASS real TLS session route changes during delayed audio opens, stale error isolation, late disposal and current error propagation (synthetic devices)");
    }

    private static async Task PausedOpeningKeepsSession(int direction, bool failOpening, ServerIdentity identity)
    {
        using var backend = new DelayedBackend(direction, failOpening);
        var server = new ServerSession(0, backend, _ => { }, IPAddress.Loopback, identity: identity);
        server.SetFlags(3);
        Task lifetime = server.RunAsync();
        Peer? peer = null;
        try
        {
            peer = await Peer.Connect(server);
            await Check.Eventually(() => backend.Entered.IsSet, "delayed route open entered");
            await Check.Eventually(() => OtherBytes(direction, backend, peer) > 3_840, "independent direction works during delayed open");
            var before = server.State;
            int retained = 3 & ~direction;
            server.SetFlags(retained);
            backend.ChangeRoute(retained);
            long previousBytes = OtherBytes(direction, backend, peer);
            backend.Release.Set();
            await Check.Eventually(() => backend.Finished.IsSet, "delayed route open finished");
            if (!failOpening)
                await Check.Eventually(() => backend.Disposed(direction) == 1, "stale successful open immediately disposed");
            // Error callbacks can also arrive after a device open returned or
            // was cancelled; they belong to that old permission generation.
            backend.RaiseFirstError();
            await Check.Eventually(() => server.IsConnected && !lifetime.IsCompleted &&
                OtherBytes(direction, backend, peer) > previousBytes + 9_600,
                "other direction survives cancelled opening and stale error callback");
            Check.That(backend.Opens(retained) == 1 && (direction == Protocol.MicFlag
                ? server.State.DesktopGeneration == before.DesktopGeneration
                : server.State.MicGeneration == before.MicGeneration),
                "Changing a paused route restarted the other audio direction");
            Check.That(backend.Active(direction) == 0, "A cancelled opening remained active while locally paused");
            if (direction == Protocol.DesktopFlag && !failOpening)
                Check.That(backend.CaptureStarts == 0, "A capture completed after pause and was still started");

            server.SetFlags(3);
            await Check.Eventually(() => backend.Active(direction) == 1 && backend.Opens(direction) == 2,
                "resuming direction opens the new selected route");
            Check.That((direction == Protocol.MicFlag ? backend.LastPlaybackId : backend.LastCaptureId) ==
                (direction == Protocol.MicFlag ? "second-cable" : "second-headphones"),
                "Resume opened the stale or an unselected output");
            long resumedBytes = direction == Protocol.MicFlag ? backend.MicBytes : peer.DesktopBytes;
            await Check.Eventually(() => (direction == Protocol.MicFlag ? backend.MicBytes : peer.DesktopBytes) > resumedBytes + 3_840,
                "resumed route carries audio");
            backend.RaiseFirstError();
            Check.That(server.IsConnected && !lifetime.IsCompleted, "An old callback terminated the replacement worker");
        }
        finally
        {
            backend.Release.Set(); server.Stop();
            if (peer != null) await peer.DisposeAsync();
            await lifetime.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Check.That(backend.Active(1) == 0 && backend.Active(2) == 0, "Stopped route test leaked a synthetic device");
    }

    private static async Task CurrentOpeningFailureIsReported(int direction, ServerIdentity identity)
    {
        using var backend = new DelayedBackend(direction, failOpening: true);
        var server = new ServerSession(0, backend, _ => { }, IPAddress.Loopback, identity: identity);
        server.SetFlags(3);
        Task lifetime = server.RunAsync();
        Peer? peer = null;
        try
        {
            peer = await Peer.Connect(server);
            await Check.Eventually(() => backend.Entered.IsSet, "current failing route entered open");
            backend.Release.Set();
            bool reported = false;
            try { await lifetime.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (IOException error) { reported = error.Message.Contains(DelayedBackend.FailureMessage, StringComparison.Ordinal); }
            Check.That(reported && !server.IsConnected, "A current device opening failure was hidden by stale-route handling");
        }
        finally
        {
            backend.Release.Set(); server.Stop();
            if (peer != null) await peer.DisposeAsync();
            try { await lifetime.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (IOException error) when (error.Message.Contains(DelayedBackend.FailureMessage, StringComparison.Ordinal)) { }
        }
    }

    private static long OtherBytes(int direction, DelayedBackend backend, Peer peer)
        => direction == Protocol.MicFlag ? peer.DesktopBytes : backend.MicBytes;

    private sealed class Peer(TcpClient client, SslStream stream) : IAsyncDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private Task? reader, writer;
        private long desktopBytes;
        public long DesktopBytes => Interlocked.Read(ref desktopBytes);

        public static async Task<Peer> Connect(ServerSession server)
        {
            await Check.Eventually(() => server.ListeningPort != 0, "routing regression server listening");
            string[] pair = server.PairCode.Split(':');
            var client = new TcpClient { NoDelay = true };
            SslStream? stream = null;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await client.ConnectAsync(IPAddress.Loopback, server.ListeningPort, timeout.Token);
                stream = new SslStream(client.GetStream(), false, (_, certificate, _, _) =>
                    certificate != null && certificate.GetCertHashString(HashAlgorithmName.SHA256) == pair[1]);
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                { TargetHost = "OscumaAudio Share", EnabledSslProtocols = SslProtocols.Tls12 }, timeout.Token);
                await Protocol.WriteAsync(stream, Protocol.Auth, Encoding.ASCII.GetBytes(pair[0]), timeout.Token);
                var ack = await Protocol.ReadAsync(stream, timeout.Token);
                Check.That(ack.Kind == Protocol.Ack, "Routing regression peer did not authenticate");
                var peer = new Peer(client, stream);
                peer.reader = peer.Read(); peer.writer = peer.Write();
                return peer;
            }
            catch { stream?.Dispose(); client.Dispose(); throw; }
        }

        private async Task Read()
        {
            while (!stop.IsCancellationRequested)
            {
                var frame = await Protocol.ReadAsync(stream, stop.Token);
                if (frame.Kind == Protocol.Desktop) Interlocked.Add(ref desktopBytes, frame.Payload.Length);
            }
        }
        private async Task Write()
        {
            byte[] pcm = new byte[960]; pcm[0] = 0x40;
            while (!stop.IsCancellationRequested)
            {
                await Protocol.WriteAsync(stream, Protocol.Flags, [3], stop.Token);
                await Protocol.WriteAsync(stream, Protocol.Mic, pcm, stop.Token);
                await Task.Delay(10, stop.Token);
            }
        }
        public async ValueTask DisposeAsync()
        {
            stop.Cancel(); client.Dispose();
            try { await Task.WhenAll(reader ?? Task.CompletedTask, writer ?? Task.CompletedTask); }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
            stream.Dispose(); stop.Dispose();
        }
    }

    private sealed class DelayedBackend(int delayedDirection, bool failOpening) : IAudioBackend, IDisposable
    {
        public const string FailureMessage = "Synthetic delayed selected-device open failed";
        private AudioRoutingOptions route = new("headphones", false, null, false, null,
            MicrophoneDestinationMode.ExistingDevice, "first-cable", ExistingMicrophoneId: "first-cable-capture");
        private readonly int[] opens = new int[3], active = new int[3], disposals = new int[3];
        private int gated, captureStarts;
        private long micBytes;
        private Action<Exception>? firstError;
        public readonly ManualResetEventSlim Entered = new(), Release = new(), Finished = new();
        public string? LastPlaybackId, LastCaptureId;
        public long MicBytes => Interlocked.Read(ref micBytes);
        public int CaptureStarts => Volatile.Read(ref captureStarts);
        public int Opens(int direction) => Volatile.Read(ref opens[direction]);
        public int Active(int direction) => Volatile.Read(ref active[direction]);
        public int Disposed(int direction) => Volatile.Read(ref disposals[direction]);
        public void ValidateFlags(int flags) => Volatile.Read(ref route).ValidateFlags(flags);
        public void ChangeRoute(int retained)
        {
            var previous = Volatile.Read(ref route);
            var next = delayedDirection == Protocol.MicFlag ? previous with { ExistingDeviceId = "second-cable" }
                : previous with { CaptureId = "second-headphones" };
            RoutingChangePolicy.Validate(previous, next, retained, false);
            Volatile.Write(ref route, next);
        }
        private AudioRoutingOptions Open(int direction, Action<Exception> error)
        {
            var selected = new AudioRoutingSource(() => Volatile.Read(ref route)).Snapshot(direction);
            Interlocked.Increment(ref opens[direction]);
            if (direction == delayedDirection && Interlocked.Exchange(ref gated, 1) == 0)
            {
                firstError = error; Entered.Set();
                try
                {
                    if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Regression open gate not released");
                    if (failOpening) throw new IOException(FailureMessage);
                }
                finally { Finished.Set(); }
            }
            return selected;
        }
        public void RaiseFirstError() => firstError?.Invoke(new IOException("Stale synthetic audio callback"));
        public IAudioCapture CreateCapture(Action<byte[]> data, Action<Exception> error)
        {
            var selected = Open(Protocol.DesktopFlag, error);
            LastCaptureId = selected.CaptureId;
            return new Capture(this, data);
        }
        public IAudioPlayback CreatePlayback(Action<Exception> error)
        {
            var selected = Open(Protocol.MicFlag, error);
            LastPlaybackId = selected.ExistingDeviceId;
            Interlocked.Increment(ref active[Protocol.MicFlag]);
            return new Playback(this);
        }
        public void Dispose() { Entered.Dispose(); Release.Dispose(); Finished.Dispose(); }
        private sealed class Capture(DelayedBackend owner, Action<byte[]> data) : IAudioCapture
        {
            private Timer? timer;
            private int disposed, started;
            public void Start()
            {
                Interlocked.Increment(ref owner.captureStarts); Interlocked.Increment(ref owner.active[Protocol.DesktopFlag]);
                Volatile.Write(ref started, 1);
                timer = new Timer(_ => { if (Volatile.Read(ref disposed) == 0) data(new byte[1920]); }, null, 0, 10);
            }
            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                timer?.Dispose();
                if (Volatile.Read(ref started) != 0) Interlocked.Decrement(ref owner.active[Protocol.DesktopFlag]);
                Interlocked.Increment(ref owner.disposals[Protocol.DesktopFlag]);
            }
        }
        private sealed class Playback(DelayedBackend owner) : IAudioPlayback
        {
            private int disposed;
            public void Write(byte[] pcm)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                Interlocked.Add(ref owner.micBytes, pcm.Length);
            }
            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                Interlocked.Decrement(ref owner.active[Protocol.MicFlag]);
                Interlocked.Increment(ref owner.disposals[Protocol.MicFlag]);
            }
        }
    }
}
