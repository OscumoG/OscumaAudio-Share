namespace OscumaAudioShare;

internal static class UsbAdbDiscovery
{
    public static string ValidateExecutablePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path)
            || !string.Equals(Path.GetFileName(path), "adb.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Selecciona el archivo adb.exe de Android Platform-Tools mediante una ruta completa.", nameof(path));
        return Path.GetFullPath(path);
    }

    public static string? FindInstalledExecutable()
    {
        var candidates = new List<string>();
        void AddDirectory(string? value, bool sdk)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)) return;
            try
            {
                string directory = value.Trim().Trim('"');
                if (!Path.IsPathFullyQualified(directory)) return;
                candidates.Add(sdk ? Path.Combine(directory, "platform-tools", "adb.exe") : Path.Combine(directory, "adb.exe"));
            }
            catch (Exception e) when (e is ArgumentException or IOException or System.Security.SecurityException)
            { /* A malformed SDK/PATH entry must not prevent the app opening. */ }
        }
        foreach (string name in new[] { "ANDROID_SDK_ROOT", "ANDROID_HOME" })
            AddDirectory(Environment.GetEnvironmentVariable(name), sdk: true);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) AddDirectory(Path.Combine(local, "Android", "Sdk"), sdk: true);
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            // Do not search the current working directory or invoke a shell.
            AddDirectory(entry, sdk: false);
        }
        foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { if (File.Exists(candidate)) return ValidateExecutablePath(candidate); }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return null;
    }
}
