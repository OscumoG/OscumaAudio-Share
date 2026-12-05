using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OscumaAudioShare;

internal static class WindowsStartup
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "OscumaAudioShare";
    private static string Command => StartupEntryPolicy.Command(Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró la aplicación."));
    public static bool IsEnabled
    {
        get
        {
            try { using var key = Registry.CurrentUser.OpenSubKey(RunPath); return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }
    public static void SetEnabled(bool enabled)
    {
        if (string.IsNullOrWhiteSpace(Environment.ProcessPath)) throw new InvalidOperationException("No se encontró el ejecutable para iniciar con Windows.");
        using var key = Registry.CurrentUser.CreateSubKey(RunPath, writable: true);
        if (enabled) key.SetValue(ValueName, Command, RegistryValueKind.String);
        // The same product may have been copied to another folder. Disabling
        // this instance must not erase a newer instance's startup registration.
        else if (StartupEntryPolicy.IsOwned(key.GetValue(ValueName) as string, Environment.ProcessPath))
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

internal sealed class WindowsShortcuts : IDisposable
{
    private readonly nint handle;
    private readonly List<int> registered = new();
    internal const int MicId = 0x4f41, DesktopId = 0x4f42, PauseId = 0x4f43;
    internal const int Message = 0x0312;
    public WindowsShortcuts(nint handle) { this.handle = handle; }
    public void SetEnabled(bool enabled)
    {
        Unregister();
        if (!enabled) return;
        try
        {
            Register(MicId, (uint)Keys.M);
            Register(DesktopId, (uint)Keys.A);
            Register(PauseId, (uint)Keys.P);
        }
        catch { Unregister(); throw; }
    }
    private void Register(int id, uint key)
    {
        const uint controlAltNoRepeat = 0x4003;
        if (!RegisterHotKey(handle, id, controlAltNoRepeat, key))
            throw new InvalidOperationException("Otro programa está usando uno de los atajos Ctrl + Alt + M / A / P. Los atajos de OscumaAudio quedaron desactivados.");
        registered.Add(id);
    }
    private void Unregister()
    {
        foreach (int id in registered) UnregisterHotKey(handle, id);
        registered.Clear();
    }
    public static bool PushToTalkHeld => Down(Keys.ControlKey) && Down(Keys.Menu) && Down(Keys.Space);
    private static bool Down(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
    public void Dispose() => Unregister();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(nint hWnd, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
}
