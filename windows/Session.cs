using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Buffers.Binary;

namespace OscumaAudioShare;

internal sealed class ServerSession
{
    private readonly TcpListener listener;
    private readonly IAudioBackend audio;
    private readonly Func<AudioQualitySettings> quality;
    private readonly Action<string> status;
    private readonly CancellationTokenSource cancellation = new();
    private readonly string secret;
    private readonly X509Certificate2 certificate;
    private readonly string pairCode;
    private readonly DuplexState state = new();
    private readonly object lifetime = new();
    private TcpClient? client;
    private Exception? failure;
    private int stopped, started;
    private long desktopFramesSent;
    private int desktopWritePending;
    private int connected;
    private readonly SessionStatistics statistics = new();
    private readonly TelemetryProbe probe = new();
    private bool telemetry;
    private bool opus;
    private AudioQualitySettings? activeDesktopQuality;
    private string? activeMicCodec;

    // UI polling can overlap certificate disposal at the end of RunAsync.
    public string PairCode => pairCode;
    public string EnhancedPairCode => PairCode + ":T2";
    public bool IsConnected => Volatile.Read(ref connected) != 0;
    public bool OpusNegotiated => IsConnected && opus;
    public AudioQualitySettings? ActiveDesktopQuality => Volatile.Read(ref activeDesktopQuality);
    public string? ActiveMicCodec => (state.Snapshot.Effective & Protocol.MicFlag) == 0 ? null : Volatile.Read(ref activeMicCodec);
    public SessionStatisticsSnapshot Statistics => statistics.Snapshot(state.QueuedFrames, state.DroppedFrames, state.Snapshot.Effective);
    public int ListeningPort { get; private set; }
    internal IPAddress ListeningAddress { get; private set; } = IPAddress.None;
    internal DuplexSnapshot State => state.Snapshot;
    // Contadores de transporte para diagnóstico; no representan latencia audible.
    internal long DesktopFramesSent => Interlocked.Read(ref desktopFramesSent);
    internal bool DesktopWritePending => Volatile.Read(ref desktopWritePending) != 0;

    public ServerSession(int port, IAudioBackend audio, Action<string> status, IPAddress? listenAddress = null,
        Func<AudioQualitySettings>? quality = null, ServerIdentity? identity = null)
    {
        listenAddress ??= IPAddress.Any;
        if (listenAddress.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("La conexión requiere una dirección IPv4.", nameof(listenAddress));
        this.audio = audio; this.status = status;
        this.quality = quality ?? (() => new AudioQualitySettings());
        listener = new TcpListener(listenAddress, port);
        identity ??= ServerIdentity.Create();
        secret = identity.Secret;
        certificate = identity.OpenCertificate();
        pairCode = identity.PairCode;
    }
    public void SetFlags(int flags)
    {
        audio.ValidateFlags(flags);
        if (IsConnected && (flags & Protocol.DesktopFlag) != 0 && (state.Snapshot.Local & Protocol.DesktopFlag) == 0 && quality().Codec == "opus" && !opus)
            throw new InvalidOperationException("Opus requiere volver a conectar usando el código ampliado T2.");
        lock (lifetime) { if (stopped == 0) state.SetLocal(flags); }
        if ((flags & Protocol.DesktopFlag) == 0) Volatile.Write(ref activeDesktopQuality, null);
        if ((flags & Protocol.MicFlag) == 0) Volatile.Write(ref activeMicCodec, null);
    }
    public void Stop()
    {
        lock (lifetime)
        {
            if (Interlocked.Exchange(ref stopped, 1) != 0) return;
            Volatile.Write(ref connected, 0);
            Volatile.Write(ref activeDesktopQuality, null);
            Volatile.Write(ref activeMicCodec, null);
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
                statistics.Received(auth.Kind, auth.Payload);
                if (auth.Kind is not (Protocol.Auth or Protocol.AuthCapabilities) ||
                    !CryptographicOperations.FixedTimeEquals(auth.Payload.AsSpan(0, 32), Encoding.ASCII.GetBytes(secret)))
                    throw new AuthenticationException("Código de emparejamiento incorrecto");
                if (auth.Kind == Protocol.AuthCapabilities)
                {
                    int offered = BinaryPrimitives.ReadInt32BigEndian(auth.Payload.AsSpan(32, 4));
                    if ((offered & ~(Protocol.TelemetryCapability | Protocol.OpusCapability)) != 0) throw new InvalidDataException("Capacidad no admitida");
                    telemetry = (offered & Protocol.TelemetryCapability) != 0;
                    opus = (offered & Protocol.OpusCapability) != 0;
                    byte[] acceptedCapabilities = new byte[4];
                    BinaryPrimitives.WriteInt32BigEndian(acceptedCapabilities, offered);
                    await Protocol.WriteAsync(tls, Protocol.AckCapabilities, acceptedCapabilities, timeout.Token);
                    statistics.Sent(Protocol.AckCapabilities, acceptedCapabilities);
                }
                else { await Protocol.WriteAsync(tls, Protocol.Ack, [], timeout.Token); statistics.Sent(Protocol.Ack, []); }
            }
            Volatile.Write(ref connected, 1);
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
        var decoder = new AudioPacketDecoder(1);
        long decoderGeneration = -1;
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
            statistics.Received(frame.kind, frame.payload);
            if (frame.kind == Protocol.Flags)
            { state.SetRemote(frame.payload[0]); if (micGeneration != state.Snapshot.MicGeneration) Volatile.Write(ref activeMicCodec, null); }
            else if (frame.kind == Protocol.Mic)
            {
                decoder.Reset();
                if (state.IsCurrent(Protocol.MicFlag, micGeneration)) Volatile.Write(ref activeMicCodec, "pcm");
                state.Enqueue(Protocol.MicFlag, micGeneration, frame.payload);
            }
            else if (opus && frame.kind == Protocol.MicOpus)
            {
                if (!state.IsCurrent(Protocol.MicFlag, micGeneration)) { decoder.Reset(); continue; }
                if (decoderGeneration != micGeneration) { decoder.Reset(); decoderGeneration = micGeneration; }
                byte[] pcm = decoder.Decode(frame.payload);
                Volatile.Write(ref activeMicCodec, "opus");
                statistics.ReceivedAudio(Protocol.Mic, pcm); state.Enqueue(Protocol.MicFlag, micGeneration, pcm);
            }
            else if (telemetry && frame.kind == Protocol.Ping) probe.ReceivePing(frame.payload);
            else if (telemetry && frame.kind == Protocol.Pong)
            { double? rtt = probe.ReceivePong(frame.payload); if (rtt.HasValue) statistics.RoundTrip(rtt.Value); }
            else throw new InvalidDataException("Dirección de trama no permitida");
        }
    }
    private async Task WriteFrame(Stream stream, byte kind, byte[] payload, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try { await Protocol.WriteAsync(stream, kind, payload, timeout.Token); statistics.Sent(kind, payload); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new IOException("La conexión no permite enviar audio durante 3 segundos"); }
    }
    private async Task WriteLoop(Stream stream, CancellationToken ct)
    {
        long sentRevision = -1, lastHeartbeat = 0;
        AudioPacketEncoder? encoder = null;
        long encoderGeneration = -1;
        while (!ct.IsCancellationRequested)
        {
            var snapshot = state.Snapshot;
            if (encoder != null && ((snapshot.Effective & Protocol.DesktopFlag) == 0 || encoderGeneration != snapshot.DesktopGeneration))
            { encoder = null; Volatile.Write(ref activeDesktopQuality, null); }
            long now = Environment.TickCount64;
            if (snapshot.Revision != sentRevision || now - lastHeartbeat >= 1000)
            {
                await WriteFrame(stream, Protocol.Flags, [(byte)snapshot.Local], ct);
                sentRevision = snapshot.Revision; lastHeartbeat = now;
            }
            if (telemetry)
            {
                byte[]? pong = probe.TakePong();
                if (pong != null) await WriteFrame(stream, Protocol.Pong, pong, ct);
                byte[]? ping = probe.NextPing();
                if (ping != null) await WriteFrame(stream, Protocol.Ping, ping, ct);
            }
            if (state.TryDequeue(Protocol.DesktopFlag, out var frame) && state.IsCurrent(Protocol.DesktopFlag, frame.Generation))
            {
                if (encoder == null)
                {
                    var selected = quality().Validate(2);
                    if (selected.Codec == "opus" && !opus) throw new InvalidOperationException("Opus no fue negociado con el teléfono.");
                    encoder = new AudioPacketEncoder(2, selected, frame.Generation); encoderGeneration = frame.Generation;
                    Volatile.Write(ref activeDesktopQuality, selected);
                }
                Volatile.Write(ref desktopWritePending, 1);
                try
                {
                    if (encoder.IsOpus) statistics.SourceAudio(Protocol.Desktop, frame.Pcm);
                    foreach (byte[] packet in encoder.Encode(frame.Pcm))
                    {
                        if (!state.IsCurrent(Protocol.DesktopFlag, frame.Generation)) break;
                        await WriteFrame(stream, encoder.IsOpus ? Protocol.DesktopOpus : Protocol.Desktop, packet, ct);
                        Interlocked.Increment(ref desktopFramesSent);
                    }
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
                    try
                    {
                        capture = audio.CreateCapture(data => state.Enqueue(Protocol.DesktopFlag, callbackGeneration, data),
                            error => { if (state.IsCurrent(Protocol.DesktopFlag, callbackGeneration)) Fail(error); });
                        if (state.IsCurrent(Protocol.DesktopFlag, generation)) capture.Start();
                    }
                    catch (Exception) when (!ct.IsCancellationRequested && !state.IsCurrent(Protocol.DesktopFlag, generation))
                    {
                        // A local pause can invalidate an in-flight device open
                        // before the worker observes the new route. Its failure
                        // must not interrupt the independently running direction.
                        capture?.Dispose(); capture = null; continue;
                    }
                    if (!state.IsCurrent(Protocol.DesktopFlag, generation)) { capture.Dispose(); capture = null; }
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
                if (active && output == null)
                {
                    generation = snapshot.MicGeneration;
                    long callbackGeneration = generation;
                    try
                    {
                        output = audio.CreatePlayback(error => { if (state.IsCurrent(Protocol.MicFlag, callbackGeneration)) Fail(error); });
                    }
                    catch (Exception) when (!ct.IsCancellationRequested && !state.IsCurrent(Protocol.MicFlag, generation))
                    { continue; }
                    if (!state.IsCurrent(Protocol.MicFlag, generation)) { output.Dispose(); output = null; }
                }
                if (output != null && state.TryDequeue(Protocol.MicFlag, out var frame) &&
                    frame.Generation == generation && state.IsCurrent(Protocol.MicFlag, generation))
                    output.Write(frame.Pcm);
                ct.WaitHandle.WaitOne(5);
            }
        }
        finally { output?.Dispose(); }
    }
}
