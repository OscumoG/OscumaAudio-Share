using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace OscumaAudioShare;

internal sealed record UsbAdbCommandResult(int ExitCode, string StandardOutput, string StandardError);

internal interface IUsbAdbRunner
{
    Task<UsbAdbCommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken ct);
}

internal sealed class UsbAdbProcessRunner : IUsbAdbRunner
{
    // 32K UTF-16 characters per stream, at most 64 KiB of character storage.
    internal const int MaximumOutputCharacters = 32768;
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(6);

    public async Task<UsbAdbCommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(executable)) throw new FileNotFoundException("No se encontró adb.exe. Selecciona Android Platform-Tools.", executable);
        using var process = new Process { StartInfo = CreateStartInfo(executable, arguments) };
        try { if (!process.Start()) throw new IOException("No se pudo iniciar adb.exe."); }
        catch (Win32Exception e) { throw new IOException("No se pudo ejecutar adb.exe: " + e.Message, e); }
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(CommandTimeout);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        int overflow = 0;
        void TooLarge() { Interlocked.Exchange(ref overflow, 1); cancel.Cancel(); }
        var stdout = ReadBoundedAsync(process.StandardOutput, MaximumOutputCharacters, cancel.Token, TooLarge);
        var stderr = ReadBoundedAsync(process.StandardError, MaximumOutputCharacters, cancel.Token, TooLarge);
        var exited = process.WaitForExitAsync(cancel.Token);
        try
        {
            await Task.WhenAll(stdout, stderr, exited).WaitAsync(cancel.Token);
            ct.ThrowIfCancellationRequested();
            return new(process.ExitCode, await stdout, await stderr);
        }
        catch
        {
            // Only terminate this invocation. An ADB daemon is shared with
            // Android Studio and other tools; never terminate its process tree.
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            cancel.Cancel();
            try { await Task.WhenAll(stdout, stderr, exited).WaitAsync(TimeSpan.FromSeconds(1)); }
            catch { /* Bounded cleanup; streams close when Process is disposed. */ }
            if (Volatile.Read(ref overflow) != 0) throw new InvalidDataException("La salida de ADB superó el tamaño permitido.");
            ct.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested) throw new TimeoutException("ADB no respondió en 6 segundos. Comprueba el cable y la autorización del teléfono.");
            throw;
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(UsbAdbDiscovery.ValidateExecutablePath(executable))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        foreach (string name in new[] { "ADB_SERVER_SOCKET", "ANDROID_ADB_SERVER_ADDRESS", "ANDROID_ADB_SERVER_PORT", "ANDROID_SERIAL", "ADB_TRACE" })
            start.Environment.Remove(name);
        // If ADB starts its daemon, this USB assistant does not request automatic
        // wireless-debugging discovery. An existing local daemon remains intact.
        start.Environment["ADB_MDNS_AUTO_CONNECT"] = "";
        return start;
    }

    internal static async Task<string> ReadBoundedAsync(TextReader reader, int maximum, CancellationToken ct, Action? overflow = null)
    {
        var output = new StringBuilder(Math.Min(maximum, 1024));
        char[] buffer = new char[1024];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(), ct);
            if (read == 0) return output.ToString();
            if (output.Length > maximum - read)
            {
                overflow?.Invoke();
                throw new InvalidDataException("La salida de ADB superó el tamaño permitido.");
            }
            output.Append(buffer, 0, read);
        }
    }
}
