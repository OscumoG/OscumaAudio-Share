using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OscumaAudioShare;

internal static class WindowsSessionStoreTests
{
    public static async Task Run()
    {
        var identity = ServerIdentity.Create();
        IdentityData(identity);
        Storage(identity);
        ResumeOnlyAvailableRoutes();
        await ReusedIdentityAuthenticatesAfterRestart(identity);
        await RememberedFlagsRequireAuthenticatedPeerConsent(identity);
        await WrongSecretIsRejected(identity);
        if (OperatingSystem.IsWindows()) NativeDpapi();
        Console.WriteLine("PASS protected pairing persistence, stable TLS pin across restart, wrong-secret rejection, reset and corrupt-store recovery");
    }

    private static void ResumeOnlyAvailableRoutes()
    {
        var routes = new AudioRoutingOptions("speakers", false, "microphone", false, null);
        Check.That(SessionResumePolicy.AllowedFlags(3, routes, false) == 3,
            "Available remembered routes were not restored");
        Check.That(SessionResumePolicy.AllowedFlags(3, routes with { MicrophoneDevicePath = null }, false) == Protocol.DesktopFlag,
            "A missing microphone prevented restoring the independent desktop direction");
        Check.That(SessionResumePolicy.AllowedFlags(3, routes with { CaptureId = null }, false) == Protocol.MicFlag,
            "A missing capture endpoint prevented restoring the independent microphone direction");
        Check.That(SessionResumePolicy.AllowedFlags(3, routes with { CaptureId = null, MicrophoneDevicePath = null }, false) == 0,
            "Unavailable saved devices fell back to other audio routes");
        var existing = routes with { MicrophoneMode = MicrophoneDestinationMode.ExistingDevice, ExistingDeviceId = null,
            MonitorEnabled = true, MonitorDeviceId = "headphones" };
        Check.That(SessionResumePolicy.AllowedFlags(3, existing, false) == Protocol.DesktopFlag,
            "A missing explicit virtual device silently resumed into the monitor or integrated microphone");
        var feedback = existing with { ExistingDeviceId = "speakers", ExistingMicrophoneId = "paired-capture", MonitorEnabled = false };
        Check.That(SessionResumePolicy.AllowedFlags(3, feedback, false) == Protocol.DesktopFlag &&
            SessionResumePolicy.AllowedFlags(Protocol.MicFlag, feedback, false) == Protocol.MicFlag,
            "Restoring both directions bypassed feedback validation or disabled an independent safe microphone");
        Check.That(SessionResumePolicy.AllowedFlags(3, routes, true) == Protocol.DesktopFlag &&
            SessionResumePolicy.AllowedFlags(Protocol.MicFlag, routes, true) == 0,
            "Push-to-talk restored a latched microphone permission without a new key press");
        foreach (int requested in new[] { -1, 4, 255 })
            Check.That(SessionResumePolicy.AllowedFlags(requested, routes, false) == 0,
                "Invalid remembered flags granted audio permission");
    }

    private static void IdentityData(ServerIdentity original)
    {
        byte[] pfx = original.Pfx;
        var restored = ServerIdentity.Restore(original.Secret, pfx);
        Array.Clear(pfx);
        Check.That(restored.PairCode == original.PairCode && original.Secret.Length == 32 && original.Fingerprint.Length == 64,
            "Restoring the server identity changed its pairing code");
        using var first = original.OpenCertificate();
        using var second = restored.OpenCertificate();
        Check.That(first.HasPrivateKey && second.HasPrivateKey && first.Thumbprint == second.Thumbprint &&
            restored.ExpiresAt > DateTimeOffset.UtcNow.AddYears(4), "Persistent TLS identity lost its key or expires too soon");
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Expired test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var expired = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
        Reject(() => ServerIdentity.Restore(original.Secret, expired.Export(X509ContentType.Pfx)), "Expired pairing certificate accepted");
        Reject(() => ServerIdentity.Restore(new string('G', 32), original.Pfx), "Non-hexadecimal pairing secret accepted");
        Reject(() => ServerIdentity.Restore(original.Secret, first.Export(X509ContentType.Cert)), "Public-only certificate accepted as server identity");
    }

    private static void Storage(ServerIdentity identity)
    {
        string directory = Path.Combine(Path.GetTempPath(), "oas-session-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "session.dat");
        var protector = new TestProtector();
        var store = new WindowsSessionStore(path, protector);
        try
        {
            var empty = store.Load(out string? issue);
            Check.That(issue == null && empty.SavedFlags == 0 && !empty.ResumeOnOpen && !File.Exists(path),
                "An absent session implicitly activated audio or wrote credentials");
            var memory = new WindowsSessionMemory(identity, 3, true);
            store.Save(memory);
            byte[] protectedFile = File.ReadAllBytes(path);
            Check.That(!Encoding.UTF8.GetString(protectedFile).Contains(identity.Secret, StringComparison.Ordinal) &&
                Directory.GetFiles(directory).Length == 1, "Stored credentials were plaintext or temporary files leaked");
            var restartedStore = new WindowsSessionStore(path, protector);
            var loaded = restartedStore.Load(out issue);
            Check.That(issue == null && loaded.Identity.PairCode == identity.PairCode && loaded.SavedFlags == 3 && loaded.ResumeOnOpen,
                "Reopening the store lost pairing identity or the requested channel state");
            // A manual disconnect retains pairing and desired channels but can
            // independently prevent the server from opening on the next launch.
            restartedStore.Save(loaded with { ResumeOnOpen = false });
            loaded = store.Load(out issue);
            Check.That(!loaded.ResumeOnOpen && loaded.SavedFlags == 3 && loaded.Identity.PairCode == identity.PairCode,
                "Manual disconnect erased pairing or requested channel preferences");

            byte[] beforeFailedSave = File.ReadAllBytes(path);
            Reject(() => new WindowsSessionStore(path, new FailingProtector()).Save(memory), "Protection failure silently wrote a file");
            Check.That(File.ReadAllBytes(path).SequenceEqual(beforeFailedSave), "A failed encrypted save damaged the previous record");
            Reject(() => store.Save(memory with { SavedFlags = 4 }), "Invalid channel mask persisted");

            var anotherUser = new WindowsSessionStore(path, new TestProtector()).Load(out issue);
            Check.That(issue != null && anotherUser.SavedFlags == 0 && !anotherUser.ResumeOnOpen &&
                File.ReadAllBytes(path).SequenceEqual(beforeFailedSave), "Another user's protected file was resumed or overwritten");

            byte[] damaged = beforeFailedSave.ToArray(); damaged[^1] ^= 0x40;
            File.WriteAllBytes(path, damaged);
            var corrupt = store.Load(out issue);
            Check.That(issue != null && corrupt.SavedFlags == 0 && !corrupt.ResumeOnOpen &&
                corrupt.Identity.PairCode != identity.PairCode && File.ReadAllBytes(path).SequenceEqual(damaged),
                "Damaged credentials resumed audio or were overwritten during load");

            var reset = store.Reset();
            var afterReset = new WindowsSessionStore(path, protector).Load(out issue);
            Check.That(issue == null && reset.Identity.Secret != identity.Secret && reset.Identity.Fingerprint != identity.Fingerprint &&
                afterReset.Identity.PairCode == reset.Identity.PairCode && afterReset.SavedFlags == 0 && !afterReset.ResumeOnOpen,
                "Forget/reset did not rotate both identity factors and disable restoration");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static async Task ReusedIdentityAuthenticatesAfterRestart(ServerIdentity identity)
    {
        // Two different server objects dispose their certificates, while the
        // same saved identity and phone pairing code remain valid.
        for (int run = 0; run < 2; run++)
        {
            var backend = new NoAudioBackend();
            var server = new ServerSession(0, backend, _ => { }, IPAddress.Loopback, identity: identity);
            Task lifetime = server.RunAsync();
            try
            {
                await Check.Eventually(() => server.ListeningPort != 0, "persistent server listening");
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, server.ListeningPort);
                using var stream = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                    Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == identity.Fingerprint);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                { TargetHost = "OscumaAudio Share", EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, timeout.Token);
                await Protocol.WriteAsync(stream, Protocol.Auth, Encoding.ASCII.GetBytes(identity.Secret), timeout.Token);
                var response = await Protocol.ReadAsync(stream, timeout.Token);
                await Check.Eventually(() => server.IsConnected, "persistent secret authenticated");
                Check.That(response.Kind == Protocol.Ack && server.PairCode == identity.PairCode && server.State.Local == 0 &&
                    server.State.Effective == 0 && backend.Opened == 0, "Pairing restoration implicitly opened audio");
            }
            finally { server.Stop(); await lifetime; }
        }
    }

    private static async Task WrongSecretIsRejected(ServerIdentity identity)
    {
        var backend = new NoAudioBackend();
        var server = new ServerSession(0, backend, _ => { }, IPAddress.Loopback, identity: identity);
        Task lifetime = server.RunAsync();
        try
        {
            await Check.Eventually(() => server.ListeningPort != 0, "wrong-secret server listening");
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, server.ListeningPort);
            using var stream = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == identity.Fingerprint);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            { TargetHost = "OscumaAudio Share", EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, timeout.Token);
            string wrong = (identity.Secret[0] == 'A' ? "B" : "A") + identity.Secret[1..];
            await Protocol.WriteAsync(stream, Protocol.Auth, Encoding.ASCII.GetBytes(wrong), timeout.Token);
            try { await lifetime.WaitAsync(timeout.Token); throw new Exception("Incorrect persisted secret was accepted"); }
            catch (AuthenticationException) { }
            Check.That(!server.IsConnected && backend.Opened == 0, "An invalid pairing code opened an audio device");
        }
        finally
        {
            server.Stop();
            try { await lifetime; } catch (AuthenticationException) { }
        }
    }

    private static async Task RememberedFlagsRequireAuthenticatedPeerConsent(ServerIdentity identity)
    {
        var backend = new NoAudioBackend();
        var server = new ServerSession(0, backend, _ => { }, IPAddress.Loopback, identity: identity);
        server.SetFlags(3);
        Task lifetime = server.RunAsync();
        try
        {
            await Check.Eventually(() => server.ListeningPort != 0, "remembered permissions server listening");
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, server.ListeningPort);
            using var stream = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == identity.Fingerprint);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            { TargetHost = "OscumaAudio Share", EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, timeout.Token);
            Check.That(!server.IsConnected && server.State.Effective == 0 && backend.Opened == 0,
                "Saved channel choices opened audio before the phone authenticated");
            await Protocol.WriteAsync(stream, Protocol.Auth, Encoding.ASCII.GetBytes(identity.Secret), timeout.Token);
            var ack = await Protocol.ReadAsync(stream, timeout.Token);
            var advertised = await Protocol.ReadAsync(stream, timeout.Token);
            Check.That(ack.Kind == Protocol.Ack && advertised.Kind == Protocol.Flags && advertised.Payload[0] == 3 &&
                server.State.Local == 3 && server.State.Remote == 0 && server.State.Effective == 0 && backend.Opened == 0,
                "Restored PC choices bypassed the authenticated phone's independent channel consent");
        }
        finally { server.Stop(); await lifetime; }
    }

    private static void NativeDpapi()
    {
        var protector = new CurrentUserDpapiProtector();
        byte[] input = Encoding.UTF8.GetBytes("Oscuma session DPAPI regression");
        byte[] encrypted = protector.Protect(input);
        Check.That(!encrypted.SequenceEqual(input) && protector.Unprotect(encrypted).SequenceEqual(input),
            "Actual Windows CurrentUser DPAPI roundtrip failed");
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or CryptographicException) { return; }
        throw new Exception(reason);
    }

    private sealed class NoAudioBackend : IAudioBackend
    {
        public int Opened;
        public void ValidateFlags(int flags) { }
        public IAudioCapture CreateCapture(Action<byte[]> data, Action<Exception> error)
        { Interlocked.Increment(ref Opened); throw new InvalidOperationException("Unexpected audio capture"); }
        public IAudioPlayback CreatePlayback(Action<Exception> error)
        { Interlocked.Increment(ref Opened); throw new InvalidOperationException("Unexpected audio playback"); }
    }

    // This is a test substitute for the per-user Windows secret protector,
    // including authenticated corruption detection and a different-user key.
    private sealed class TestProtector : IWindowsSecretProtector
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        public byte[] Protect(byte[] clear)
        {
            byte[] output = new byte[28 + clear.Length];
            RandomNumberGenerator.Fill(output.AsSpan(0, 12));
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(output.AsSpan(0, 12), clear, output.AsSpan(28), output.AsSpan(12, 16));
            return output;
        }
        public byte[] Unprotect(byte[] encrypted)
        {
            if (encrypted.Length < 28) throw new CryptographicException("Truncated test ciphertext");
            byte[] output = new byte[encrypted.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(encrypted.AsSpan(0, 12), encrypted.AsSpan(28), encrypted.AsSpan(12, 16), output);
            return output;
        }
    }
    private sealed class FailingProtector : IWindowsSecretProtector
    {
        public byte[] Protect(byte[] plaintext) => throw new CryptographicException("Simulated protected save failure");
        public byte[] Unprotect(byte[] ciphertext) => throw new CryptographicException("Simulated protected load failure");
    }
}
