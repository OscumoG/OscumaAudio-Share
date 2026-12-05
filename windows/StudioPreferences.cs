using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OscumaAudioShare;

// Data only: loading a profile never grants audio consent, starts a server,
// opens a device, invokes an executable or changes Windows startup registration.
internal sealed record StudioPreferences
{
    public int SchemaVersion { get; init; } = 1;
    // Local migration marker, excluded from portable profiles and UI patches.
    public int CaptureRouteRevision { get; init; } = 2;
    public string Theme { get; init; } = "dark";
    public string Accent { get; init; } = "purple";
    public string Density { get; init; } = "comfortable";
    public int FontScale { get; init; } = 100;
    public bool ReduceMotion { get; init; }
    public string Profile { get; init; } = "balanced";
    public int DesktopPercent { get; init; } = 100;
    public int MonitorPercent { get; init; } = 100;
    public int Port { get; init; } = Protocol.DefaultPort;
    public string? CaptureDeviceId { get; init; }
    public string CaptureScope { get; init; } = "endpoint";
    public string? MonitorDeviceId { get; init; }
    public string MicrophoneMode { get; init; } = "integrated";
    public string? ExistingDeviceId { get; init; }
    public string? ExistingMicrophoneId { get; init; }
    public bool ExcludeOwnAudio { get; init; }
    public string ConnectionMode { get; init; } = "lan";
    public bool MinimizeToTray { get; init; }
    public bool CloseToTray { get; init; } = true;
    public bool StartWithWindows { get; init; }
    public bool ShortcutsEnabled { get; init; }
    public bool PushToTalk { get; init; }
    public int IdleTimeoutMinutes { get; init; }
    public DspSettings Desktop { get; init; } = new();
    public AudioQualitySettings DesktopQuality { get; init; } = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };

    public StudioPreferences Validate()
    {
        if (SchemaVersion != 1) throw new InvalidDataException("Versión de ajustes desconocida.");
        if (CaptureRouteRevision != 2) throw new InvalidDataException("Versión de captura desconocida.");
        if (Theme is not ("dark" or "light" or "system")) throw new InvalidDataException("Tema desconocido.");
        if (Accent is not ("purple" or "blue" or "teal" or "rose")) throw new InvalidDataException("Color de acento desconocido.");
        if (Density is not ("comfortable" or "compact")) throw new InvalidDataException("Densidad desconocida.");
        if (FontScale is < 85 or > 125) throw new InvalidDataException("El tamaño del texto debe estar entre 85 y 125 %.");
        if (Profile is not ("balanced" or "voice" or "gaming" or "music" or "custom")) throw new InvalidDataException("Perfil desconocido.");
        if (DesktopPercent is < 0 or > 100 || MonitorPercent is < 0 or > 100) throw new InvalidDataException("El nivel debe estar entre 0 y 100 %.");
        if (Port is < 1024 or > 65535) throw new InvalidDataException("El puerto debe estar entre 1024 y 65535.");
        if (MicrophoneMode is not ("integrated" or "existing")) throw new InvalidDataException("Destino de micrófono desconocido.");
        if (ConnectionMode is not ("lan" or "wifiDirect" or "usb")) throw new InvalidDataException("Tipo de conexión desconocido.");
        if (CaptureScope is not ("system" or "endpoint" or "application")) throw new InvalidDataException("Origen del audio del PC desconocido.");
        if (IdleTimeoutMinutes is < 0 or > 240) throw new InvalidDataException("La desconexión por inactividad debe estar entre 0 y 240 minutos.");
        if (PushToTalk && !ShortcutsEnabled) throw new InvalidDataException("Pulsar para hablar necesita que los atajos globales estén activados.");
        foreach (string? id in new[] { CaptureDeviceId, MonitorDeviceId, ExistingDeviceId, ExistingMicrophoneId })
            if (id != null && (id.Length > 4096 || id.Any(char.IsControl))) throw new InvalidDataException("Identificador de dispositivo inválido.");
        if (Desktop == null) throw new InvalidDataException("Faltan los ajustes del audio del PC.");
        Desktop.Validate();
        if (DesktopQuality == null) throw new InvalidDataException("Falta la configuración de calidad del PC.");
        DesktopQuality.Validate(2);
        return this;
    }

    public static StudioPreferences FromLegacy(AppPreferences legacy) => new()
    {
        Port = legacy.Port, DesktopPercent = legacy.DesktopPercent,
        MonitorPercent = legacy.MonitorPercent, CaptureDeviceId = legacy.CaptureDeviceId,
        MonitorDeviceId = legacy.MonitorDeviceId, ExistingDeviceId = legacy.ExistingDeviceId,
        ExistingMicrophoneId = legacy.ExistingMicrophoneId,
        // Earlier native versions enabled all-endpoint process capture by
        // default. Start their web profile with the single-output route too.
        ExcludeOwnAudio = false, CaptureScope = "endpoint",
        MicrophoneMode = legacy.MicrophoneMode == MicrophoneDestinationMode.ExistingDevice ? "existing" : "integrated"
    };

    public StudioPreferences Patch(JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Se esperaba un objeto de ajustes.");
        var target = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        MergeKnown(target, patch, 0);
        var result = target.Deserialize<StudioPreferences>(Json)!.Validate();
        // Appearance/connection edits must not reset the running audio filters.
        if (!patch.TryGetProperty("desktop", out _)) result = result with { Desktop = Desktop };
        if (!patch.TryGetProperty("desktopQuality", out _)) result = result with { DesktopQuality = DesktopQuality };
        return result;
    }

    private static void MergeKnown(JsonObject target, JsonElement patch, int depth)
    {
        if (depth > 4) throw new InvalidDataException("Ajustes demasiado anidados.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in patch.EnumerateObject())
        {
            if (!seen.Add(field.Name) || !target.ContainsKey(field.Name) || field.Name is "schemaVersion" or "captureRouteRevision")
                throw new InvalidDataException("Ajuste desconocido o duplicado: " + field.Name);
            if (target[field.Name] is JsonObject nested && field.Value.ValueKind == JsonValueKind.Object)
                MergeKnown(nested, field.Value, depth + 1);
            else target[field.Name] = JsonNode.Parse(field.Value.GetRawText());
        }
    }

    public StudioPreferences WithProfile(string name)
    {
        DspSettings dsp = name switch
        {
            "balanced" => new(),
            "voice" => new() { Enabled = true, HighPassHz = 100, CompressorEnabled = true,
                CompressorThresholdDb = -20, CompressorRatio = 3, LimiterEnabled = true,
                Eq = [-3, -2, 0, 0, 1, 2, 2, 1, 0, -1] },
            "gaming" => new() { Enabled = true, CompressorEnabled = true,
                CompressorThresholdDb = -16, CompressorRatio = 2, LimiterEnabled = true,
                Eq = [-2, -1, 0, 0, 1, 2, 2, 1, 0, 0] },
            "music" => new(),
            _ => throw new InvalidDataException("Perfil desconocido.")
        };
        // Profiles never change routes, consent flags or operating-system integration.
        var quality = name switch
        {
            "voice" => new AudioQualitySettings { Codec = "opus", BitrateKbps = 64, BandwidthHz = 12000, Complexity = 5, FrameMs = 20 },
            "gaming" => new AudioQualitySettings { Codec = "opus", BitrateKbps = 160, BandwidthHz = 20000, Complexity = 5, FrameMs = 10 },
            _ => new AudioQualitySettings()
        };
        return (this with { Profile = name, Desktop = dsp, DesktopQuality = quality, DesktopPercent = 100 }).Validate();
    }

    public string Export()
    {
        var node = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        node.Remove("schemaVersion"); node.Remove("captureRouteRevision");
        // Startup and global shortcuts require an explicit local opt-in.
        node.Remove("startWithWindows"); node.Remove("shortcutsEnabled"); node.Remove("pushToTalk");
        return new JsonObject { ["application"] = "OscumaAudioShare", ["schemaVersion"] = 1, ["settings"] = node }.ToJsonString(Json);
    }

    public StudioPreferences Import(string json)
    {
        if (json.Length > 65536) throw new InvalidDataException("El perfil supera los 64 KB.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema) || schema.GetInt32() != 1 ||
            !root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Formato de perfil no compatible.");
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "application", "schemaVersion", "platform", "settings" };
        foreach (var field in root.EnumerateObject())
            if (!allowed.Remove(field.Name)) throw new InvalidDataException("Campo de perfil desconocido o duplicado.");
        if (root.TryGetProperty("application", out var application) && application.GetString() != "OscumaAudioShare")
            throw new InvalidDataException("Este archivo no es un perfil de OscumaAudio Share.");
        var applicable = new JsonObject();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var androidOnly = new HashSet<string>(StringComparer.Ordinal)
        {
            "mic", "micQuality", "microphonePercent", "playbackPercent", "bufferScale", "loudnessGainMb", "adaptiveBuffer",
            "inputDeviceId", "outputDeviceId", "microphoneSource", "echoCancellation", "noiseSuppression", "hardwareAgc", "host"
        };
        foreach (var field in settings.EnumerateObject())
        {
            if (!seen.Add(field.Name)) throw new InvalidDataException("Ajuste duplicado: " + field.Name);
            if (field.Name is "startWithWindows" or "shortcutsEnabled" or "pushToTalk")
                throw new InvalidDataException("Inicio de Windows y atajos se activan desde los controles locales, no desde un perfil.");
            if (!androidOnly.Contains(field.Name)) applicable[field.Name] = JsonNode.Parse(field.Value.GetRawText());
        }
        // Old profiles selected a render endpoint. Resolve its capture partner
        // at the host; never retain an unrelated capture from the current profile.
        if (applicable.ContainsKey("existingDeviceId") && !applicable.ContainsKey("existingMicrophoneId"))
            applicable["existingMicrophoneId"] = null;
        else if (applicable.ContainsKey("existingMicrophoneId") &&
            string.IsNullOrWhiteSpace(applicable["existingMicrophoneId"]?.GetValue<string>()))
        {
            applicable["existingMicrophoneId"] = null;
            applicable["existingDeviceId"] = null;
        }
        return Patch(JsonSerializer.SerializeToElement(applicable, Json));
    }
}

internal sealed class StudioPreferencesFile(string path)
{
    private const string CaptureMigrationNotice = "Se actualizó la captura a la salida de Windows seleccionada (WASAPI, como Audio Share) para evitar mezclar rutas virtuales y físicas. Puedes volver a elegir la captura avanzada de todas las aplicaciones en Ajustes.";
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(PreferencesFile.DefaultPath)!, "studio.json");
    public StudioPreferences Load(AppPreferences legacy, out string? error)
    {
        error = null;
        try
        {
            StudioPreferences loaded;
            bool migrateCapture;
            using (var file = File.OpenRead(path))
            {
                if (file.Length > 65536) throw new InvalidDataException("El archivo de ajustes supera los 64 KB.");
                using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 12 });
                loaded = (document.RootElement.Deserialize<StudioPreferences>(StudioPreferences.Json)
                    ?? throw new InvalidDataException("Ajustes vacíos.")).Validate();
                migrateCapture = !document.RootElement.TryGetProperty("captureRouteRevision", out _) && loaded.CaptureScope == "system";
            }
            if (!migrateCapture) return loaded;
            // The previous all-endpoint default can mix a source's original
            // render with a second render from an audio processor. Migrate
            // once, visibly; a later explicit advanced choice is preserved.
            loaded = loaded with { CaptureScope = "endpoint", ExcludeOwnAudio = false };
            error = CaptureMigrationNotice;
            try { Save(loaded); }
            catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
            { error += " El cambio no se pudo guardar: " + saveError.Message; }
            return loaded;
        }
        catch (FileNotFoundException) { return StudioPreferences.FromLegacy(legacy); }
        catch (DirectoryNotFoundException) { return StudioPreferences.FromLegacy(legacy); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            error = "Se conservaron los ajustes anteriores: " + e.Message;
            return StudioPreferences.FromLegacy(legacy);
        }
    }
    public void Save(StudioPreferences value)
    {
        value.Validate();
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, ".studio-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, value, StudioPreferences.Json);
                output.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
