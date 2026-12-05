using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace OscumaAudioShare;

// The persistent identity is data, not an open Schannel key container. Every
// server run opens and disposes its own certificate from this protected PFX.
internal sealed class ServerIdentity
{
    private const int MaximumPfxBytes = 32768;
    private readonly byte[] pfx;
    public string Secret { get; }
    public byte[] Pfx => pfx.ToArray();
    public string Fingerprint { get; }
    public string PairCode => Secret + ":" + Fingerprint;
    public DateTimeOffset ExpiresAt { get; }

    private ServerIdentity(string secret, byte[] certificatePfx)
    {
        if (secret.Length != 32 || secret.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("El secreto de emparejamiento guardado no es válido.");
        if (certificatePfx.Length is < 1 or > MaximumPfxBytes)
            throw new InvalidDataException("El certificado de emparejamiento guardado no es válido.");
        // Validation never leaves a key container on disk. OpenCertificate
        // selects UserKeySet later when a Windows TLS server actually starts.
        using var certificate = new X509Certificate2(certificatePfx, (string?)null, X509KeyStorageFlags.EphemeralKeySet);
        using RSA? key = certificate.GetRSAPrivateKey();
        if (!certificate.HasPrivateKey || key == null || key.KeySize < 2048)
            throw new InvalidDataException("Falta una clave privada válida para emparejar el PC.");
        DateTime now = DateTime.UtcNow;
        if (certificate.NotAfter.ToUniversalTime() <= now || certificate.NotBefore.ToUniversalTime() > now.AddMinutes(5))
            throw new InvalidDataException("El certificado guardado ha caducado o todavía no es válido. Vuelve a emparejar el teléfono.");
        Secret = secret.ToUpperInvariant();
        pfx = certificatePfx.ToArray();
        Fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        ExpiresAt = new DateTimeOffset(certificate.NotAfter.ToUniversalTime());
    }

    public static ServerIdentity Create()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=OscumaAudio Share", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(5));
        byte[] encoded = certificate.Export(X509ContentType.Pfx);
        try { return new ServerIdentity(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), encoded); }
        finally { CryptographicOperations.ZeroMemory(encoded); }
    }

    public static ServerIdentity Restore(string secret, byte[] pfx)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(pfx);
        return new ServerIdentity(secret, pfx);
    }

    public X509Certificate2 OpenCertificate()
    {
        var storage = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;
        return new X509Certificate2(pfx, (string?)null, storage);
    }
}
