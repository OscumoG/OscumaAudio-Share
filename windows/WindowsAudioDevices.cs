using NAudio.CoreAudioApi;

namespace OscumaAudioShare;

internal static class WindowsAudioDevices
{
    public static IReadOnlyList<AudioEndpointInfo> Enumerate(MMDeviceEnumerator devices, DataFlow flow)
    {
        var result = new List<AudioEndpointInfo>();
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                // Unlike the endpoint's user-editable label, this property names
                // the driver interface. Missing metadata never hides an input.
                string? interfaceName = null;
                try { interfaceName = device.DeviceFriendlyName; }
                catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidCastException) { }
                if (interfaceName == "Unknown") interfaceName = null;
                result.Add(new(device.ID, device.FriendlyName, interfaceName));
            }
        }
        return result;
    }

    public static IReadOnlyList<MicrophoneDestination> Microphones(MMDeviceEnumerator devices)
        => MicrophoneDestinations.Build(Enumerate(devices, DataFlow.Capture), Enumerate(devices, DataFlow.Render));

    public static void ValidateMicrophone(AudioRoutingOptions route)
    {
        if (route.MicrophoneMode != MicrophoneDestinationMode.ExistingDevice) return;
        using var devices = new MMDeviceEnumerator();
        var selected = MicrophoneDestinations.ResolveSelection(Microphones(devices), route.ExistingMicrophoneId, null);
        if (selected?.RenderDeviceId == null ||
            !string.Equals(selected.RenderDeviceId, route.ExistingDeviceId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La entrada de micrófono elegida ya no tiene una ruta compatible disponible. Actualiza los dispositivos y vuelve a seleccionarla.");
    }
}
