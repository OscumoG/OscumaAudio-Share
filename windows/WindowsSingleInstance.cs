using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace OscumaAudioShare;

// Own the lease on the application's STA thread, before reading session.dat.
// All copies use the same per-user name because they share the same settings.
internal sealed class WindowsSingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private bool disposed;
    private static readonly Lazy<string> UserId = new(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("No se pudo identificar al usuario de Windows.");
    });
    private static readonly Lazy<int> RestoreId = new(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        int message = RegisterWindowMessage("OscumaAudioShare.Restore.v1." + UserId.Value);
        if (message == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        return message;
    });

    public bool IsPrimary { get; }
    public static int RestoreMessage => RestoreId.Value;

    // A supplied name isolates portable concurrency tests from the real app.
    public WindowsSingleInstance(string? name = null)
    {
        if (name == null)
        {
            _ = RestoreMessage;
            // The shared store is per user, including multiple logon sessions.
            // Global mutexes do not require the privilege needed by global mappings.
            name = @"Global\OscumaAudioShare.App.v1." + UserId.Value;
        }
        mutex = new Mutex(initiallyOwned: false, name);
        try { IsPrimary = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; }
        catch { mutex.Dispose(); throw; }
    }

    public static void RestoreExistingWindow()
    {
        // HWND_BROADCAST includes hidden top-level windows. Process.MainWindowHandle
        // can be zero after Hide(), so it cannot locate an app in the tray.
        // This message carries no parameters and can only show the existing UI.
        if (!PostMessage(new nint(0xffff), RestoreMessage, 0, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { if (IsPrimary) mutex.ReleaseMutex(); }
        finally { mutex.Dispose(); }
    }

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, int message, nint parameter, nint data);
}
