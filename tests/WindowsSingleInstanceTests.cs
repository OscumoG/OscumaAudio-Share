using System.ComponentModel;
using System.Runtime.InteropServices;
using OscumaAudioShare;

internal static class WindowsSingleInstanceTests
{
    public static void Run()
    {
        string name = "OscumaAudioShare.Test." + Guid.NewGuid().ToString("N");
        using (var primary = new WindowsSingleInstance(name))
        {
            Check.That(primary.IsPrimary, "The first app could not own the session store");
            bool concurrent = OnThread(() =>
            {
                using var second = new WindowsSingleInstance(name);
                return second.IsPrimary;
            });
            Check.That(!concurrent, "A second app was allowed to write the same session store");
        }
        Check.That(OnThread(() =>
        {
            using var reopened = new WindowsSingleInstance(name);
            return reopened.IsPrimary;
        }), "Closing the first app prevented a later launch");

        Mutex? abandoned = null;
        Check.That(OnThread(() =>
        {
            abandoned = new Mutex(initiallyOwned: false, name);
            return abandoned.WaitOne(0);
            // Simulate an owner thread ending without releasing its mutex.
        }), "The simulated crashed owner never acquired the mutex");
        try
        {
            using var recovered = new WindowsSingleInstance(name);
            Check.That(recovered.IsPrimary, "A crashed owner permanently blocked reopening the app");
        }
        finally { abandoned?.Dispose(); }
        if (OperatingSystem.IsWindows()) HiddenWindowReceivesRestore();
        Console.WriteLine("PASS single-instance store ownership, normal reopening and abandoned-owner recovery");
    }

    private static T OnThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception failure) { error = failure; }
        }) { IsBackground = true };
        thread.Start();
        Check.That(thread.Join(TimeSpan.FromSeconds(5)), "Single-instance operation blocked instead of returning immediately");
        if (error != null) throw new Exception("Single-instance worker failed", error);
        return result;
    }

    private static void HiddenWindowReceivesRestore()
    {
        // Exercise the actual native broadcast used by a second process. The
        // unowned popup is never shown, as with MainWindow.Hide() in the tray.
        nint window = CreateWindowEx(0, "STATIC", "OscumaAudio hidden restore test", 0x80000000,
            0, 0, 1, 1, 0, 0, 0, 0);
        if (window == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            Check.That(!IsWindowVisible(window), "The restore fixture unexpectedly displayed a window");
            int message = WindowsSingleInstance.RestoreMessage;
            WindowsSingleInstance.RestoreExistingWindow();
            bool received = false;
            long deadline = Environment.TickCount64 + 3000;
            do
            {
                if (PeekMessage(out var item, window, (uint)message, (uint)message, 1))
                {
                    Check.That(item.Window == window && item.Parameter == 0 && item.Data == 0,
                        "Restore notification carried an unexpected target or payload");
                    received = true; break;
                }
                Thread.Sleep(10);
            } while (Environment.TickCount64 < deadline);
            Check.That(received, "A hidden top-level window did not receive the second-launch restore message");
            Console.WriteLine("PASS native Windows restore notification reaches an invisible top-level window");
        }
        finally { DestroyWindow(window); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Window;
        public uint Message;
        public nuint Parameter;
        public nint Data;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowEx(uint style, string className, string name, uint windowStyle,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMessage message, nint window, uint minimum, uint maximum, uint remove);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
