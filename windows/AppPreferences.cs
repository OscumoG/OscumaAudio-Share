using System.Text.Json;

namespace OscumaAudioShare;

// Only preferences live here. Capture permissions, monitor enablement, driver
// paths and pairing secrets deliberately belong to the current session only.
internal sealed record AppPreferences
{
    public int SchemaVersion { get; init; } = 1;
    public int Port { get; init; } = Protocol.DefaultPort;
    public string? CaptureDeviceId { get; init; }
    public string? MonitorDeviceId { get; init; }
    public MicrophoneDestinationMode MicrophoneMode { get; init; } = MicrophoneDestinationMode.Integrated;
    public string? ExistingDeviceId { get; init; }
    public string? ExistingMicrophoneId { get; init; }
    // Endpoint loopback matches the selected Windows output. Process-wide
    // capture is an explicit advanced choice because it combines endpoints.
    public bool ExcludeOwnAudio { get; init; }
    public int DesktopPercent { get; init; } = 100;
    public int MonitorPercent { get; init; } = 100;

    public AppPreferences Normalize()
    {
        if (SchemaVersion != 1) throw new InvalidDataException("Versión de ajustes desconocida.");
        return this with
        {
            Port = Port is >= 1024 and <= 65535 ? Port : Protocol.DefaultPort,
            CaptureDeviceId = NormalizeId(CaptureDeviceId),
            MonitorDeviceId = NormalizeId(MonitorDeviceId),
            MicrophoneMode = Enum.IsDefined(MicrophoneMode) ? MicrophoneMode : MicrophoneDestinationMode.Integrated,
            ExistingDeviceId = NormalizeId(ExistingDeviceId),
            ExistingMicrophoneId = NormalizeId(ExistingMicrophoneId),
            DesktopPercent = DesktopPercent is >= 0 and <= 100 ? DesktopPercent : 100,
            MonitorPercent = MonitorPercent is >= 0 and <= 100 ? MonitorPercent : 100
        };
    }
    private static string? NormalizeId(string? id)
        => string.IsNullOrWhiteSpace(id) || id.Length > 4096 ? null : id;
}

internal sealed class PreferencesFile(string path)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OscumaAudioShare", "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppPreferences Load(out string? problem)
    {
        problem = null;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > 16384) throw new InvalidDataException("El archivo de ajustes es demasiado grande.");
            return (JsonSerializer.Deserialize<AppPreferences>(file) ?? throw new InvalidDataException("Ajustes vacíos.")).Normalize();
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            problem = "Se usarán los ajustes iniciales: " + e.Message;
            return new();
        }
    }

    public void Save(AppPreferences preferences)
    {
        preferences = preferences.Normalize();
        string target = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, preferences, JsonOptions);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
