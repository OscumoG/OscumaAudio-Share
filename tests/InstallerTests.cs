using System.Security.Cryptography;
using OscumaAudio.Setup;

internal static class InstallerTests
{
    public static void Run()
    {
        // Estas pruebas utilizan el mismo validador que Install() sin cargar DLL
        // nativas, elevar privilegios, verificar certificados ni crear dispositivos.
        var hashes = Manifest();
        MicrophoneDriverInstaller.ValidateHashManifest(hashes);
        Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidateHashManifest(null!), "Null driver manifest accepted");
        hashes.Remove(MicrophoneDriverInstaller.InfName);
        Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidateHashManifest(hashes), "Incomplete driver manifest accepted");
        hashes = Manifest(); hashes.Add("AnotherDriver.sys", new string('0', 64));
        Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidateHashManifest(hashes), "Additional driver file accepted");
        hashes = Manifest(); hashes.Remove(MicrophoneDriverInstaller.InfName);
        hashes.Add("../" + MicrophoneDriverInstaller.InfName, new string('0', 64));
        Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidateHashManifest(hashes), "Driver path traversal accepted");
        foreach (string invalid in new[] { "", new string('0', 63), new string('0', 65), new string('z', 64), new string('a', 64) + "\n" })
        {
            hashes = Manifest(); hashes[MicrophoneDriverInstaller.CatName] = invalid;
            Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidateHashManifest(hashes), "Malformed SHA256 accepted");
        }

        string directory = Path.Combine(Path.GetTempPath(), "OscumaAudio-InstallerTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            hashes = Manifest();
            foreach (string file in hashes.Keys.ToArray())
            {
                byte[] content = System.Text.Encoding.UTF8.GetBytes("fixture for integrity checks only: " + file);
                File.WriteAllBytes(Path.Combine(directory, file), content);
                hashes[file] = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
            }
            MicrophoneDriverInstaller.ValidatePackageHashes(directory, hashes);
            foreach (string file in hashes.Keys.ToArray())
            {
                string path = Path.Combine(directory, file);
                byte[] content = File.ReadAllBytes(path);
                File.WriteAllBytes(path, content.Concat(new byte[] { 0xff }).ToArray());
                Reject<InvalidDataException>(() => MicrophoneDriverInstaller.ValidatePackageHashes(directory, hashes), "Modified " + file + " accepted");
                // Successful overwrite after failure also verifies that error paths
                // released the handles, which deliberately forbid concurrent writes.
                File.WriteAllBytes(path, content);
            }
            MicrophoneDriverInstaller.ValidatePackageHashes(directory, hashes);
            File.Delete(Path.Combine(directory, MicrophoneDriverInstaller.SysName));
            Reject<IOException>(() => MicrophoneDriverInstaller.ValidatePackageHashes(directory, hashes), "Absent SYS accepted");
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS installer manifest whitelist and INF/SYS/CAT integrity rejection (no native installation)");
    }

    private static Dictionary<string, string> Manifest() => new(StringComparer.Ordinal)
    {
        [MicrophoneDriverInstaller.InfName] = new string('a', 64),
        [MicrophoneDriverInstaller.SysName] = new string('B', 64),
        [MicrophoneDriverInstaller.CatName] = new string('0', 64)
    };

    private static void Reject<T>(Action action, string reason) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(reason);
    }
}
