using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace OscumaAudioShare;

internal sealed class ServerSession
{
    private readonly TcpListener listener;
    private readonly IAudioBackend audio;
    private readonly Action<string> status;
    private readonly CancellationTokenSource cancellation = new();
    private readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly X509Certificate2 certificate;
    private readonly DuplexState state = new();
    private readonly object lifetime = new();
    private TcpClient? client;
    private Exception? failure;
    private int stopped, started;
    private long desktopFramesSent;
    private int desktopWritePending;

    public string PairCode => secret + ":" + certificate.GetCertHashString(HashAlgorithmName.SHA256);
    public int ListeningPort { get; private set; }
    internal IPAddress ListeningAddress { get; private set; } = IPAddress.None;
    internal DuplexSnapshot State => state.Snapshot;
    // Contadores de transporte para diagnóstico; no representan latencia audible.
    internal long DesktopFramesSent => Interlocked.Read(ref desktopFramesSent);
    internal bool DesktopWritePending => Volatile.Read(ref desktopWritePending) != 0;

    public ServerSession(int port, IAudioBackend audio, Action<string> status, IPAddress? listenAddress = null)
    {
        listenAddress ??= IPAddress.Any;
        if (listenAddress.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("La conexión requiere una dirección IPv4.", nameof(listenAddress));
        this.audio = audio; this.status = status;
        listener = new TcpListener(listenAddress, port);
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=OscumaAudio Share", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        using var temp = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
        // Schannel necesita un contenedor de clave. Sin PersistKeySet, se libera al disponerlo.
        var storage = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;
        certificate = new X509Certificate2(temp.Export(X509ContentType.Pfx), (string?)null, storage);
    }
    public void SetFlags(int flags)
    {
        audio.ValidateFlags(flags);
        lock (lifetime) { if (stopped == 0) state.SetLocal(flags); }
    }
    public void Stop()
    {
        lock (lifetime)
        {
            if (Interlocked.Exchange(ref stopped, 1) != 0) return;
            state.Reset(); cancellation.Cancel(); listener.Stop(); client?.Close();
        }
    }
    private void Fail(Exception error)
    {
        if (!cancellation.IsCancellationRequested) Interlocked.CompareExchange(ref failure, error, null);
        Stop();
    }
    public async Task RunAsync()
    {
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("Sesión ya iniciada");
        var ct = cancellation.Token;
        Task[] workers = [];
        try
        {
            lock (lifetime)
            {
                ct.ThrowIfCancellationRequested();
                listener.Start(1);
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                ListeningPort = endpoint.Port; ListeningAddress = endpoint.Address;
            }
            status("Esperando Android…");
            using TcpClient accepted = await listener.AcceptTcpClientAsync(ct);
            lock (lifetime) { ct.ThrowIfCancellationRequested(); client = accepted; listener.Stop(); }
            accepted.NoDelay = true; accepted.SendBufferSize = 16384; accepted.ReceiveBufferSize = 16384;
            using var tls = new SslStream(accepted.GetStream(), false);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false
                }, timeout.Token);
                var auth = await Protocol.ReadAsync(tls, timeout.Token);
                if (auth.Kind != Protocol.Auth || !CryptographicOperations.FixedTimeEquals(auth.Payload, Encoding.ASCII.GetBytes(secret)))
                    throw new AuthenticationException("Código de emparejamiento incorrecto");
                await Protocol.WriteAsync(tls, Protocol.Ack, [], timeout.Token);
            }
            status("Android conectado. Activa una o ambas direcciones.");
            workers = [Guard(() => ReadLoop(tls, ct)), Guard(() => WriteLoop(tls, ct)),
                AudioWorker(() => CaptureLoop(ct)), AudioWorker(() => PlaybackLoop(ct))];
            await Task.WhenAny(workers);
            Stop(); await Task.WhenAll(workers);
            if (failure != null) throw new IOException(failure.Message, failure);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && failure == null) { }
        finally
        {
            Stop();
            if (workers.Length > 0) await Task.WhenAll(workers);
            certificate.Dispose();
            cancellation.Dispose();
        }
    }
    private async Task Guard(Func<Task> action)
    {
        try { await action(); } catch (Exception e) { Fail(e); }
    }
    private Task AudioWorker(Action action) => Task.Factory.StartNew(() =>
    {
        try { action(); } catch (Exception e) { Fail(e); }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    private async Task ReadLoop(Stream stream, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            // No atribuir una trama parcialmente recibida a una nueva activación.
            long micGeneration = state.Snapshot.MicGeneration;
            (byte kind, byte[] payload) frame;
            try { frame = await Protocol.ReadAsync(stream, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw new IOException("El teléfono dejó de responder durante 10 segundos"); }
            if (frame.kind == Protocol.Flags) state.SetRemote(frame.payload[0]);
            else if (frame.kind == Protocol.Mic) state.Enqueue(Protocol.MicFlag, micGeneration, frame.payload);
            else throw new InvalidDataException("Dirección de trama no permitida");
        }
    }
    private async Task WriteFrame(Stream stream, byte kind, byte[] payload, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try { await Protocol.WriteAsync(stream, kind, payload, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new IOException("La conexión no permite enviar audio durante 3 segundos"); }
    }
    private async Task WriteLoop(Stream stream, CancellationToken ct)
    {
        long sentRevision = -1, lastHeartbeat = 0;
        while (!ct.IsCancellationRequested)
        {
            var snapshot = state.Snapshot;
            long now = Environment.TickCount64;
            if (snapshot.Revision != sentRevision || now - lastHeartbeat >= 1000)
            {
                await WriteFrame(stream, Protocol.Flags, [(byte)snapshot.Local], ct);
                sentRevision = snapshot.Revision; lastHeartbeat = now;
            }
            if (state.TryDequeue(Protocol.DesktopFlag, out var frame) && state.IsCurrent(Protocol.DesktopFlag, frame.Generation))
            {
                Volatile.Write(ref desktopWritePending, 1);
                try
                {
                    await WriteFrame(stream, Protocol.Desktop, frame.Pcm, ct);
                    Interlocked.Increment(ref desktopFramesSent);
                }
                finally { Volatile.Write(ref desktopWritePending, 0); }
            }
            else await Task.Delay(5, ct);
        }
    }
    private void CaptureLoop(CancellationToken ct)
    {
        IAudioCapture? capture = null;
        long generation = -1;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var snapshot = state.Snapshot;
                bool active = (snapshot.Effective & Protocol.DesktopFlag) != 0;
                if (capture != null && (!active || generation != snapshot.DesktopGeneration))
                { capture.Dispose(); capture = null; }
                if (active && capture == null)
                {
                    generation = snapshot.DesktopGeneration;
                    long callbackGeneration = generation;
                    capture = audio.CreateCapture(data => state.Enqueue(Protocol.DesktopFlag, callbackGeneration, data), Fail);
                    if (state.IsCurrent(Protocol.DesktopFlag, generation)) capture.Start();
                    else { capture.Dispose(); capture = null; }
                }
                ct.WaitHandle.WaitOne(5);
            }
        }
        finally { capture?.Dispose(); }
    }
    private void PlaybackLoop(CancellationToken ct)
    {
        IAudioPlayback? output = null;
        long generation = -1;
        int previousEffective = -1;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var snapshot = state.Snapshot;
                if (snapshot.Effective != previousEffective)
                {
                    status($"Conectado · Micrófono: {((snapshot.Effective & 1) != 0 ? "activo" : "inactivo")} · Audio PC: {((snapshot.Effective & 2) != 0 ? "activo" : "inactivo")}");
                    previousEffective = snapshot.Effective;
                }
                bool active = (snapshot.Effective & Protocol.MicFlag) != 0;
                if (output != null && (!active || generation != snapshot.MicGeneration)) { output.Dispose(); output = null; }
                if (active && output == null) { generation = snapshot.MicGeneration; output = audio.CreatePlayback(Fail); }
                if (output != null && state.TryDequeue(Protocol.MicFlag, out var frame) && state.IsCurrent(Protocol.MicFlag, frame.Generation))
                    output.Write(frame.Pcm);
                ct.WaitHandle.WaitOne(5);
            }
        }
        finally { output?.Dispose(); }
    }
}
