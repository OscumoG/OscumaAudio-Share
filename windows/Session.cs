using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OscumaAudioShare;

internal sealed class ServerSession
{
    private readonly TcpListener listener;
    private readonly string captureId, playbackId;
    private readonly Action<string> status;
    private readonly CancellationTokenSource cancellation = new();
    private readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly X509Certificate2 certificate;
    private volatile TcpClient? client;
    private int localFlags, remoteFlags;
    private string? audioFailure;
    private readonly Channel<byte[]> desktop = MakeQueue();
    private readonly Channel<byte[]> mic = MakeQueue();

    public string PairCode => secret + ":" + certificate.GetCertHashString(HashAlgorithmName.SHA256);
    private int Effective => Volatile.Read(ref localFlags) & Volatile.Read(ref remoteFlags);
    public ServerSession(int port, string captureId, string playbackId, Action<string> status)
    {
        this.captureId = captureId;
        this.playbackId = playbackId;
        this.status = status;
        listener = new TcpListener(IPAddress.Any, port);
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=OscumaAudio Share", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        using var temp = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
        // Schannel necesita acceso al contenedor de clave de Windows; EphemeralKeySet puede fallar.
        certificate = new X509Certificate2(temp.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.UserKeySet);
    }

    private static Channel<byte[]> MakeQueue() => Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(6) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });

    public void SetFlags(int flags) => Volatile.Write(ref localFlags, flags & 3);
    public void Stop()
    {
        cancellation.Cancel();
        listener.Stop();
        client?.Close();
    }

    public async Task RunAsync()
    {
        var ct = cancellation.Token;
        try
        {
            listener.Start(1);
            status("Esperando Android…");
            using TcpClient accepted = await listener.AcceptTcpClientAsync(ct);
            client = accepted;
            listener.Stop(); // Una única conexión por sesión.
            ct.ThrowIfCancellationRequested();
            accepted.NoDelay = true;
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
                if (auth.Kind != Protocol.Auth ||
                    !CryptographicOperations.FixedTimeEquals(auth.Payload, Encoding.ASCII.GetBytes(secret)))
                    throw new AuthenticationException("Código de emparejamiento incorrecto");
                await Protocol.WriteAsync(tls, Protocol.Ack, Array.Empty<byte>(), timeout.Token);
            }
            status("Android conectado. Activa las direcciones deseadas.");
            Task rx = ReadLoop(tls, ct);
            Task tx = AudioLoop(tls, ct);
            Task first = await Task.WhenAny(rx, tx);
            try { await first; }
            finally
            {
                Stop();
                try { await Task.WhenAll(rx, tx); } catch { }
            }
        }
        finally
        {
            Stop();
            certificate.Dispose();
            if (Volatile.Read(ref audioFailure) is string message)
                status("Error de audio: " + message);
        }
    }

    private async Task ReadLoop(Stream stream, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (kind, payload) = await Protocol.ReadAsync(stream, ct);
            if (kind == Protocol.Flags) Volatile.Write(ref remoteFlags, payload[0]);
            else if (kind == Protocol.Mic)
            {
                if ((Effective & Protocol.MicFlag) != 0) mic.Writer.TryWrite(payload);
            }
            else throw new InvalidDataException("Dirección de trama no permitida");
        }
    }

    private void AudioError(Exception? exception)
    {
        if (exception == null) return;
        Interlocked.CompareExchange(ref audioFailure, exception.Message, null);
        Stop();
    }

    private async Task AudioLoop(Stream stream, CancellationToken ct)
    {
        using var enumerator = new MMDeviceEnumerator();
        LoopbackCapture? capture = null;
        MMDevice? captureDevice = null, playbackDevice = null;
        WasapiOut? output = null;
        BufferedWaveProvider? buffer = null;
        int sent = -1, previousEffective = -1;
        void StopCapture()
        {
            capture?.Dispose();
            capture = null;
            captureDevice?.Dispose();
            captureDevice = null;
            while (desktop.Reader.TryRead(out _)) { }
        }
        void StopPlayback()
        {
            output?.Dispose();
            output = null;
            buffer = null;
            playbackDevice?.Dispose();
            playbackDevice = null;
            while (mic.Reader.TryRead(out _)) { }
        }
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int local = Volatile.Read(ref localFlags);
                if (local != sent)
                {
                    await Protocol.WriteAsync(stream, Protocol.Flags, new[] { (byte)local }, ct);
                    sent = local;
                }
                int active = Effective;
                if (active == 3 && captureId == playbackId)
                    throw new InvalidOperationException("Se requieren salidas distintas para ambas direcciones");
                if (active != previousEffective)
                {
                    status($"Conectado · Micrófono: {((active & 1) != 0 ? "activo" : "inactivo")} · Audio PC: {((active & 2) != 0 ? "activo" : "inactivo")}");
                    previousEffective = active;
                }
                if ((active & Protocol.DesktopFlag) != 0)
                {
                    if (capture == null)
                    {
                        captureDevice = enumerator.GetDevice(captureId);
                        capture = new LoopbackCapture(captureDevice) { WaveFormat = new WaveFormat(48000, 16, 2) };
                        capture.DataAvailable += (_, e) =>
                        {
                            if ((Effective & Protocol.DesktopFlag) == 0) return;
                            for (int pos = 0; pos + 4 <= e.BytesRecorded;)
                            {
                                int len = Math.Min(Protocol.DesktopBytes, e.BytesRecorded - pos) & ~3;
                                if (len == 0) break;
                                desktop.Writer.TryWrite(e.Buffer.AsSpan(pos, len).ToArray());
                                pos += len;
                            }
                        };
                        capture.RecordingStopped += (_, e) => AudioError(e.Exception);
                        capture.StartRecording();
                    }
                    if (desktop.Reader.TryRead(out var data) && (Effective & Protocol.DesktopFlag) != 0)
                        await Protocol.WriteAsync(stream, Protocol.Desktop, data, ct);
                }
                else StopCapture();
                if ((active & Protocol.MicFlag) != 0)
                {
                    if (output == null)
                    {
                        playbackDevice = enumerator.GetDevice(playbackId);
                        buffer = new BufferedWaveProvider(new WaveFormat(48000, 16, 1))
                        {
                            BufferDuration = TimeSpan.FromMilliseconds(160), DiscardOnBufferOverflow = true
                        };
                        output = new WasapiOut(playbackDevice, AudioClientShareMode.Shared, true, 40);
                        output.PlaybackStopped += (_, e) => AudioError(e.Exception);
                        output.Init(buffer);
                        output.Play();
                    }
                    if (mic.Reader.TryRead(out var data) && (Effective & Protocol.MicFlag) != 0)
                    {
                        if (buffer!.BufferedDuration > TimeSpan.FromMilliseconds(100)) buffer.ClearBuffer();
                        buffer.AddSamples(data, 0, data.Length);
                    }
                }
                else StopPlayback();
                await Task.Delay(5, ct);
            }
        }
        finally { StopCapture(); StopPlayback(); }
    }

    // WASAPI loopback con un buffer solicitado de 20 ms; el controlador decide la latencia real.
    private sealed class LoopbackCapture : WasapiCapture
    {
        public LoopbackCapture(MMDevice device) : base(device, false, 20) { }
        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }
}
