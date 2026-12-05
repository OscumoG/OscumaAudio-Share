using System.Globalization;

namespace OscumaAudioShare;

internal sealed record UsbAdbDevice(string Serial, string State, string Model, ulong TransportId, bool UsbReported)
{
    // Windows' native ADB USB backend can omit the usb: path. Never infer USB
    // for an emulator, TCP endpoint or Android wireless-debugging service.
    public bool IsUsbCandidate => !Serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase)
        && !Serial.Contains(':') && !Serial.Contains("._adb-", StringComparison.OrdinalIgnoreCase);
    public bool CanPrepare => State == "device" && TransportId != 0 && IsUsbCandidate;
    public override string ToString()
    {
        string status = State switch
        {
            "device" when TransportId == 0 => "actualiza Android Platform-Tools",
            "device" => UsbReported ? "USB autorizado" : "ADB autorizado; comprueba el cable USB",
            "unauthorized" => "acepta la autorización en el teléfono",
            "offline" => "sin conexión",
            _ => State
        };
        return $"{(Model.Length == 0 ? Serial : Model.Replace('_', ' ') + " · " + Serial)} — {status}";
    }
}

internal sealed record UsbAdbMapping(UsbAdbDevice Device, int Port, bool CreatedHere);

// This helper configures a local ADB tunnel only. It neither starts an audio
// session nor changes its independent microphone/desktop permissions.
internal sealed class UsbAdbClient
{
    private readonly IUsbAdbRunner runner;
    private readonly SemaphoreSlim operation = new(1, 1);
    private UsbAdbMapping? mapping;
    public string ExecutablePath { get; }
    public UsbAdbMapping? Mapping => Volatile.Read(ref mapping);

    public UsbAdbClient(string executable, IUsbAdbRunner? runner = null)
    {
        ExecutablePath = UsbAdbDiscovery.ValidateExecutablePath(executable);
        this.runner = runner ?? new UsbAdbProcessRunner();
    }

    public async Task<IReadOnlyList<UsbAdbDevice>> ListDevicesAsync(CancellationToken ct = default)
    {
        await operation.WaitAsync(ct);
        try { return await ReadDevices(ct); }
        finally { operation.Release(); }
    }

    public async Task<UsbAdbMapping> PrepareAsync(UsbAdbDevice selected, int port, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ValidatePort(port);
        await operation.WaitAsync(ct);
        try
        {
            var previous = Mapping;
            if (previous != null && (previous.Port != port || !SameDevice(previous.Device, selected)))
                throw new InvalidOperationException("Retira el enlace USB actual antes de cambiar el dispositivo o puerto.");

            UsbAdbDevice device = await RequireDevice(selected, ct);
            string endpoint = Endpoint(port);
            var routes = await ReadReverse(device, ct);
            if (routes.TryGetValue(endpoint, out string? destination))
            {
                if (destination != endpoint)
                    throw new IOException($"El puerto {port} del teléfono ya está asignado a otro destino. No se modificó. Elige otro puerto o revisa esa configuración.");
                var reused = new UsbAdbMapping(device, port, previous?.CreatedHere == true);
                Volatile.Write(ref mapping, reused);
                return reused;
            }

            ct.ThrowIfCancellationRequested();
            // --no-rebind makes the creation itself refuse a competing mapping.
            // A failed/cancelled command is not evidence that we own its result.
            try { await Run(DeviceArguments(device, "reverse", "--no-rebind", endpoint, endpoint), ct); }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException)
            {
                Volatile.Write(ref mapping, null);
                throw new IOException("No se pudo confirmar la preparación USB. El enlace puede haber quedado creado; vuelve a comprobarlo. No se retirará un mapeo de propiedad incierta. " + e.Message, e);
            }
            var created = new UsbAdbMapping(device, port, true);
            Volatile.Write(ref mapping, created);
            await RequireRoute(created, ct);
            return created;
        }
        finally { operation.Release(); }
    }

    public async Task ValidateReadyAsync(int port, CancellationToken ct = default)
    {
        ValidatePort(port);
        await operation.WaitAsync(ct);
        try
        {
            var current = Mapping ?? throw new InvalidOperationException("Prepara primero el enlace USB.");
            if (current.Port != port) throw new InvalidOperationException("El puerto cambió. Retira y prepara de nuevo el enlace USB.");
            await RequireDevice(current.Device, ct);
            await RequireRoute(current, ct);
        }
        finally { operation.Release(); }
    }

    public async Task<string> ReleaseAsync(CancellationToken ct = default)
    {
        await operation.WaitAsync(ct);
        try
        {
            var current = Mapping;
            if (current == null) return "No hay un enlace USB propio que retirar.";
            if (!current.CreatedHere)
            {
                Volatile.Write(ref mapping, null);
                return "Se conservó el mapeo ADB que ya existía antes de abrir esta aplicación.";
            }
            var devices = await ReadDevices(ct);
            var device = devices.FirstOrDefault(d => SameDevice(d, current.Device));
            if (device == null || !device.CanPrepare)
            {
                Volatile.Write(ref mapping, null);
                return "El enlace USB ya no está disponible. No se modificó otro dispositivo ni transporte.";
            }
            var routes = await ReadReverse(device, ct);
            string endpoint = Endpoint(current.Port);
            if (!routes.TryGetValue(endpoint, out string? destination))
            {
                Volatile.Write(ref mapping, null);
                return "El mapeo USB ya había desaparecido.";
            }
            if (destination != endpoint)
            {
                Volatile.Write(ref mapping, null);
                return "El mapeo ADB cambió desde su creación y se conservó sin modificarlo.";
            }
            // ADB offers no compare-and-delete primitive. Recheck the current
            // endpoint and transport immediately before this single removal.
            // Never use --remove-all, kill-server, tcpip, connect or pair.
            await Run(DeviceArguments(device, "reverse", "--remove", endpoint), ct);
            Volatile.Write(ref mapping, null);
            return "Se retiró el enlace USB creado por esta aplicación.";
        }
        finally { operation.Release(); }
    }

    private async Task<UsbAdbDevice> RequireDevice(UsbAdbDevice selected, CancellationToken ct)
    {
        if (!selected.CanPrepare) throw new InvalidOperationException("Conecta el teléfono por USB y acepta su autorización de depuración. Se requiere Android Platform-Tools con transport_id.");
        var devices = await ReadDevices(ct);
        var device = devices.FirstOrDefault(d => SameDevice(d, selected));
        if (device == null || !device.CanPrepare)
            throw new IOException("El teléfono se desconectó, cambió de transporte o perdió su autorización. Actualiza los dispositivos y vuelve a preparar USB.");
        return device;
    }

    private async Task RequireRoute(UsbAdbMapping current, CancellationToken ct)
    {
        var routes = await ReadReverse(current.Device, ct);
        string endpoint = Endpoint(current.Port);
        if (!routes.TryGetValue(endpoint, out string? destination) || destination != endpoint)
            throw new IOException("El enlace USB desapareció o cambió. Retira y prepara de nuevo la conexión antes de iniciar el audio.");
    }

    private async Task<IReadOnlyList<UsbAdbDevice>> ReadDevices(CancellationToken ct)
        => ParseDevices(await Run(["devices", "-l"], ct));

    private async Task<IReadOnlyDictionary<string, string>> ReadReverse(UsbAdbDevice device, CancellationToken ct)
        => ParseReverse(await Run(DeviceArguments(device, "reverse", "--list"), ct));

    private async Task<string> Run(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        // ADB treats "localhost" specially: it uses its loopback socket helper
        // and may start the local daemon. A numeric 127.0.0.1 is classified as
        // remote by ADB's startup logic and fails when no daemon exists yet.
        string[] local = ["-H", "localhost", "-P", "5037", .. arguments];
        var result = await runner.RunAsync(ExecutablePath, local, ct);
        if (result.ExitCode != 0)
        {
            string detail = SanitizeDetail(result.StandardError.Length == 0 ? result.StandardOutput : result.StandardError);
            throw new IOException("ADB no completó la operación" + (detail.Length == 0 ? "." : ": " + detail));
        }
        return result.StandardOutput;
    }

    private static string[] DeviceArguments(UsbAdbDevice device, params string[] command)
        => ["-s", device.Serial, "-t", device.TransportId.ToString(CultureInfo.InvariantCulture), .. command];
    private static bool SameDevice(UsbAdbDevice left, UsbAdbDevice right)
        => left.TransportId == right.TransportId && left.Serial == right.Serial;
    private static string Endpoint(int port) => "tcp:" + port.ToString(CultureInfo.InvariantCulture);
    private static void ValidatePort(int port)
    { if (port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(port)); }

    internal static string SanitizeDetail(string text)
        => new(text.Take(800).Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray());

    internal static IReadOnlyList<UsbAdbDevice> ParseDevices(string output)
    {
        if (output.Length > UsbAdbProcessRunner.MaximumOutputCharacters) throw new InvalidDataException("La lista ADB supera el tamaño permitido.");
        var devices = new List<UsbAdbDevice>();
        var transports = new HashSet<ulong>();
        bool header = false;
        foreach (string raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (!header && line.StartsWith("* daemon ", StringComparison.Ordinal)) continue;
            if (!header)
            {
                if (line != "List of devices attached") throw new InvalidDataException("ADB devolvió una lista de dispositivos desconocida.");
                header = true; continue;
            }
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Length > 512 || parts[0][0] == '-' || parts[0].Any(char.IsControl))
                throw new InvalidDataException("ADB devolvió un dispositivo no válido.");
            string serial = parts[0], state = parts[1], model = "";
            ulong id = 0; bool usb = false;
            for (int i = 2; i < parts.Length; i++)
            {
                if (parts[i].StartsWith("transport_id:", StringComparison.Ordinal))
                {
                    if (id != 0 || !ulong.TryParse(parts[i].AsSpan(13), NumberStyles.None, CultureInfo.InvariantCulture, out id) || id == 0 || !transports.Add(id))
                        throw new InvalidDataException("ADB devolvió identificadores de transporte ambiguos.");
                }
                else if (parts[i].StartsWith("model:", StringComparison.Ordinal)) model = SanitizeDetail(parts[i][6..]);
                else if (parts[i].StartsWith("usb:", StringComparison.Ordinal)) usb = true;
            }
            var device = new UsbAdbDevice(serial, state, model, id, usb);
            if (device.IsUsbCandidate) devices.Add(device);
            if (devices.Count > 128) throw new InvalidDataException("ADB devolvió demasiados dispositivos.");
        }
        if (!header) throw new InvalidDataException("ADB no devolvió la cabecera de dispositivos.");
        return devices.AsReadOnly();
    }

    internal static IReadOnlyDictionary<string, string> ParseReverse(string output)
    {
        if (output.Length > UsbAdbProcessRunner.MaximumOutputCharacters) throw new InvalidDataException("La lista de enlaces ADB supera el tamaño permitido.");
        var routes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string raw in output.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string[] parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3 || !routes.TryAdd(parts[1], parts[2]))
                throw new InvalidDataException("ADB devolvió una lista de enlaces inválida o ambigua.");
            if (routes.Count > 512) throw new InvalidDataException("ADB devolvió demasiados enlaces.");
        }
        return routes;
    }
}
