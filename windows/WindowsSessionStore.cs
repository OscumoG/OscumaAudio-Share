using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OscumaAudioShare;

// Deliberately separate from studio.json and all import/export profiles.
internal sealed record WindowsSessionMemory(ServerIdentity Identity, int SavedFlags = 0, bool ResumeOnOpen = false)
{
    public WindowsSessionMemory Validate()
    {
        if (Identity == null || SavedFlags is < 0 or > 3)
            throw new InvalidDataException("El estado de sesión guardado no es válido.");
        return this;
    }
}

internal interface IWindowsSecretProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] ciphertext);
}

internal sealed class WindowsSessionStore
{
    private static readonly byte[] Header = "OASWSE1\0"u8.ToArray();
    private const int MaximumFileBytes = 131072, MaximumPlaintextBytes = 65536;
    private readonly string path;
    private readonly IWindowsSecretProtector protector;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4
    };
    private sealed record StoredSession
    {
        [JsonRequired]
        public int SchemaVersion { get; init; } = 1;
        public required string Secret { get; init; }
        public required byte[] Pfx { get; init; }
        public required int SavedFlags { get; init; }
        public required bool ResumeOnOpen { get; init; }
    }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(PreferencesFile.DefaultPath)!, "session.dat");
    public WindowsSessionStore(string? path = null, IWindowsSecretProtector? protector = null)
    {
        this.path = Path.GetFullPath(path ?? DefaultPath);
        this.protector = protector ?? new CurrentUserDpapiProtector();
    }

    public WindowsSessionMemory Load(out string? problem)
    {
        problem = null;
        byte[]? clear = null, encodedPfx = null;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length <= Header.Length || input.Length > MaximumFileBytes)
                throw new InvalidDataException("El archivo de sesión tiene un tamaño inválido.");
            byte[] bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (!bytes.AsSpan(0, Header.Length).SequenceEqual(Header))
                throw new InvalidDataException("Formato de sesión desconocido.");
            clear = protector.Unprotect(bytes[Header.Length..]);
            if (clear.Length is < 1 or > MaximumPlaintextBytes)
                throw new InvalidDataException("El contenido de sesión tiene un tamaño inválido.");
            using (var parsed = JsonDocument.Parse(clear, new JsonDocumentOptions { MaxDepth = 4 }))
            {
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Contenido de sesión inválido.");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in parsed.RootElement.EnumerateObject())
                    if (!seen.Add(field.Name)) throw new InvalidDataException("La sesión contiene campos duplicados.");
            }
            var stored = JsonSerializer.Deserialize<StoredSession>(clear, JsonOptions)
                ?? throw new InvalidDataException("No hay una sesión guardada.");
            encodedPfx = stored.Pfx;
            if (stored.SchemaVersion != 1 || stored.Secret == null || encodedPfx == null || stored.SavedFlags is < 0 or > 3)
                throw new InvalidDataException("Versión o datos de sesión no compatibles.");
            return new WindowsSessionMemory(ServerIdentity.Restore(stored.Secret, encodedPfx), stored.SavedFlags, stored.ResumeOnOpen);
        }
        catch (FileNotFoundException) { return new(ServerIdentity.Create()); }
        catch (DirectoryNotFoundException) { return new(ServerIdentity.Create()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or
            JsonException or InvalidDataException or ArgumentException or PlatformNotSupportedException)
        {
            // Never auto-resume damaged or another Windows user's credentials,
            // and preserve the source file until an explicit Save or Reset.
            problem = "No se pudo recuperar el emparejamiento guardado. Vuelve a emparejar el teléfono; el audio sigue apagado. " + error.Message;
            return new(ServerIdentity.Create());
        }
        finally
        {
            if (clear != null) CryptographicOperations.ZeroMemory(clear);
            if (encodedPfx != null) CryptographicOperations.ZeroMemory(encodedPfx);
        }
    }

    public void Save(WindowsSessionMemory memory)
    {
        memory.Validate();
        byte[] pfx = memory.Identity.Pfx;
        byte[]? clear = null;
        string? temporary = null;
        try
        {
            clear = JsonSerializer.SerializeToUtf8Bytes(new StoredSession
            {
                Secret = memory.Identity.Secret, Pfx = pfx,
                SavedFlags = memory.SavedFlags, ResumeOnOpen = memory.ResumeOnOpen
            }, JsonOptions);
            if (clear.Length > MaximumPlaintextBytes) throw new InvalidDataException("La sesión supera el tamaño permitido.");
            byte[] protectedBytes = protector.Protect(clear);
            if (protectedBytes.Length is < 1 || protectedBytes.Length + Header.Length > MaximumFileBytes)
                throw new InvalidDataException("La sesión cifrada supera el tamaño permitido.");
            string directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, ".session-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(Header); output.Write(protectedBytes); output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (clear != null) CryptographicOperations.ZeroMemory(clear);
            CryptographicOperations.ZeroMemory(pfx);
            if (temporary != null && File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public WindowsSessionMemory Reset()
    {
        var reset = new WindowsSessionMemory(ServerIdentity.Create());
        Save(reset);
        return reset;
    }
}

// No machine-wide flag, plaintext fallback or prompt: the file belongs to the
// current Windows login. An injected protector keeps portable tests honest.
internal sealed class CurrentUserDpapiProtector : IWindowsSecretProtector
{
    private static readonly byte[] Entropy = "OscumaAudio Share Windows session v1"u8.ToArray();
    public byte[] Protect(byte[] plaintext) => Transform(plaintext, protect: true);
    public byte[] Unprotect(byte[] ciphertext) => Transform(ciphertext, protect: false);

    private static byte[] Transform(byte[] data, bool protect)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El emparejamiento de Windows requiere DPAPI del usuario actual.");
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length is < 1 or > 131072) throw new CryptographicException("Contenido de protección inválido.");
        GCHandle inputPin = GCHandle.Alloc(data, GCHandleType.Pinned);
        GCHandle entropyPin = default;
        DataBlob output = default;
        try
        {
            entropyPin = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
            var input = new DataBlob { Size = data.Length, Data = inputPin.AddrOfPinnedObject() };
            var entropy = new DataBlob { Size = Entropy.Length, Data = entropyPin.AddrOfPinnedObject() };
            const int prohibitUi = 0x1;
            bool succeeded = protect
                ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, prohibitUi, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, prohibitUi, out output);
            if (!succeeded) throw new CryptographicException("Windows no pudo proteger o recuperar esta sesión.", new Win32Exception(Marshal.GetLastWin32Error()));
            if (output.Data == IntPtr.Zero || output.Size is < 1 or > 131072)
                throw new CryptographicException("Windows devolvió un contenido protegido inválido.");
            byte[] result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero)
            {
                if (output.Size is > 0 and <= 131072) Marshal.Copy(new byte[output.Size], 0, output.Data, output.Size);
                LocalFree(output.Data);
            }
            if (entropyPin.IsAllocated) entropyPin.Free();
            inputPin.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("crypt32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
