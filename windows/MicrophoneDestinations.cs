using System.Text.RegularExpressions;

namespace OscumaAudioShare;

internal sealed record AudioEndpointInfo(string Id, string Name, string? InterfaceName = null);

// Id is always the recording endpoint presented to Windows applications. The
// render endpoint is only the internal, writable end of a known virtual cable.
internal sealed record MicrophoneDestination(string Id, string Name, string? RenderDeviceId, string Hint)
{
    public override string ToString() => Name;
}

internal static class MicrophoneDestinations
{
    private static readonly Regex WhiteSpace = new(@"\s+", RegexOptions.CultureInvariant);
    private static readonly Regex SteamAdapter = new(
        @"\A(?:(?<instance>[1-9][0-9]*)\s*-\s*)?STEAM STREAMING MICROPHONE\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex CableAdapter = new(
        @"\A(?:(?<instance>[1-9][0-9]*)\s*-\s*)?VB-AUDIO (?:VIRTUAL )?CABLE(?: (?<cable>[A-D]))?\z",
        RegexOptions.CultureInvariant);

    public static IReadOnlyList<MicrophoneDestination> Build(
        IReadOnlyList<AudioEndpointInfo> captures, IReadOnlyList<AudioEndpointInfo> renders)
    {
        ArgumentNullException.ThrowIfNull(captures);
        ArgumentNullException.ThrowIfNull(renders);
        var inputs = captures.Select(device => (Device: device, Identity: VirtualIdentity(device))).ToArray();
        var outputs = renders.Select(device => (Device: device, Identity: VirtualIdentity(device))).ToArray();
        var result = new List<MicrophoneDestination>(inputs.Length);
        foreach (var input in inputs)
        {
            string? renderId = null;
            string hint;
            if (input.Identity == null)
            {
                hint = IsVoicemeeter(input.Device)
                    ? "Configura la entrada virtual y su bus en Voicemeeter; esta conexión no se detecta automáticamente."
                    : "Esta entrada no tiene una ruta compatible para recibir el audio del teléfono.";
            }
            else
            {
                var candidates = outputs.Where(output => output.Identity == input.Identity).ToArray();
                int captureCount = inputs.Count(other => other.Identity == input.Identity);
                if (captureCount > 1 || candidates.Length > 1)
                    hint = "Hay varias conexiones para este micrófono virtual; no se puede identificar una pareja única.";
                else if (candidates.Length == 0)
                    hint = "Falta la conexión de este micrófono virtual. Comprueba que esté habilitado y actualiza los dispositivos.";
                else
                {
                    renderId = candidates[0].Device.Id;
                    hint = $"Selecciona «{input.Device.Name}» como micrófono en tus aplicaciones.";
                }
            }
            result.Add(new(input.Device.Id, input.Device.Name, renderId, hint));
        }
        return result;
    }

    // A stored capture selection always wins, including an unavailable or
    // unsupported one. Never replace it with a default or a legacy render route.
    public static MicrophoneDestination? ResolveSelection(IReadOnlyList<MicrophoneDestination> destinations,
        string? captureId, string? legacyRenderId)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        if (!string.IsNullOrWhiteSpace(captureId))
            return Unique(destinations.Where(destination =>
                string.Equals(destination.Id, captureId, StringComparison.OrdinalIgnoreCase)));
        if (string.IsNullOrWhiteSpace(legacyRenderId)) return null;
        return Unique(destinations.Where(destination => destination.RenderDeviceId != null &&
            string.Equals(destination.RenderDeviceId, legacyRenderId, StringComparison.OrdinalIgnoreCase)));
    }

    private static MicrophoneDestination? Unique(IEnumerable<MicrophoneDestination> candidates)
    {
        using var iterator = candidates.GetEnumerator();
        if (!iterator.MoveNext()) return null;
        var candidate = iterator.Current;
        return iterator.MoveNext() ? null : candidate;
    }

    private static string? VirtualIdentity(AudioEndpointInfo endpoint)
    {
        // The adapter property survives endpoint renaming. When supplied, it is
        // authoritative: a friendly label must not override a different adapter.
        string adapter = !string.IsNullOrWhiteSpace(endpoint.InterfaceName)
            ? endpoint.InterfaceName : AdapterFromName(endpoint.Name);
        adapter = Normalize(adapter);
        var steam = SteamAdapter.Match(adapter);
        if (steam.Success) return "steam-microphone:" + steam.Groups["instance"].Value;
        var cable = CableAdapter.Match(adapter);
        if (!cable.Success) return null;
        // Keep the letter AND Windows' numbered adapter instance. Matching only
        // "VB-Audio" would cross independent A/B/C/D cables or duplicate installs.
        return "vb-cable:" + cable.Groups["cable"].Value + ":" + cable.Groups["instance"].Value;
    }

    private static string AdapterFromName(string name)
    {
        string value = name.Trim();
        int start = value.LastIndexOf('(');
        return start >= 0 && value.EndsWith(')')
            ? value[(start + 1)..^1] : value;
    }

    private static string Normalize(string value) => WhiteSpace.Replace(value.Trim(), " ").ToUpperInvariant();

    private static bool IsVoicemeeter(AudioEndpointInfo endpoint) =>
        (endpoint.InterfaceName ?? endpoint.Name).Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase);
}
