using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OscumaAudioShare;

internal sealed record CaptureApplication(int ProcessId, long StartTicks, string Name)
{
    public string Id => ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + StartTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal static class ApplicationCapture
{
    public static CaptureApplication[] List()
    {
        if (!ProcessLoopbackCapture.IsSupported) return [];
        var parents = ParentMap();
        int own = Environment.ProcessId;
        var apps = new List<CaptureApplication>();
        foreach (var process in Process.GetProcesses())
        using (process)
        {
            try
            {
                if (process.Id <= 0 || ProcessCapturePolicy.IsRelated(process.Id, own, parents) || process.MainWindowHandle == IntPtr.Zero || process.HasExited) continue;
                string title = process.MainWindowTitle;
                if (title.Length > 160) title = title[..160];
                apps.Add(new(process.Id, process.StartTime.ToUniversalTime().Ticks,
                    (string.IsNullOrWhiteSpace(title) ? process.ProcessName : title + " · " + process.ProcessName) + " (" + process.Id + ")"));
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            { /* Exited/protected processes are not selectable. */ }
        }
        return apps.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static Process OpenVerified(int processId, long startTicks)
    {
        if (processId <= 0 || startTicks <= 0) throw new InvalidOperationException("Selecciona una aplicación antes de activar su audio.");
        if (ProcessCapturePolicy.IsRelated(processId, Environment.ProcessId, ParentMap()))
            throw new InvalidOperationException("No se puede capturar OscumaAudio, sus procesos ni una aplicación que lo haya iniciado. Así se evita devolver el micrófono al teléfono.");
        Process process;
        try { process = Process.GetProcessById(processId); }
        catch (ArgumentException e) { throw new InvalidOperationException("La aplicación elegida se cerró. Actualiza la lista y selecciónala otra vez.", e); }
        try
        {
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != startTicks)
                throw new InvalidOperationException("La aplicación elegida cambió desde su selección. No se capturará otro proceso con el mismo número.");
            _ = process.Handle; // Keep a handle to this process identity for the capture lifetime.
            return process;
        }
        catch { process.Dispose(); throw; }
    }

    private static Dictionary<int, int> ParentMap()
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo comprobar el árbol de aplicaciones.");
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>(), Executable = "" };
        if (!Process32First(snapshot, ref entry)) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudieron enumerar las aplicaciones.");
        var parents = new Dictionary<int, int>();
        do { parents[(int)entry.ProcessId] = (int)entry.ParentProcessId; }
        while (Process32Next(snapshot, ref entry));
        if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error(), "La lista de aplicaciones quedó incompleta.");
        return parents;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Executable;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
}
