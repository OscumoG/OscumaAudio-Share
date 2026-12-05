namespace OscumaAudioShare;

internal enum MicrophoneDestinationMode { Integrated, ExistingDevice }

// La entrada propia recibe PCM por KS. Un cable/mezclador existente se alimenta
// por su extremo de reproducción; tanto este extremo como el monitor pueden
// realimentarse si se capturan directamente como audio del PC.
internal sealed record AudioRoutingOptions(string? CaptureId, bool ExcludeOwnAudio,
    string? MicrophoneDevicePath, bool MonitorEnabled, string? MonitorDeviceId,
    MicrophoneDestinationMode MicrophoneMode = MicrophoneDestinationMode.Integrated,
    string? ExistingDeviceId = null,
    int? CaptureProcessId = null, long? CaptureProcessStartTicks = null, bool CaptureApplication = false,
    string? ExistingMicrophoneId = null)
{
    // An arbitrary render endpoint does not prove that a paired system input exists.
    public bool HasSystemMicrophone => MicrophoneMode == MicrophoneDestinationMode.Integrated &&
        !string.IsNullOrWhiteSpace(MicrophoneDevicePath);
    public bool HasExistingDevice => MicrophoneMode == MicrophoneDestinationMode.ExistingDevice &&
        !string.IsNullOrWhiteSpace(ExistingMicrophoneId) && !string.IsNullOrWhiteSpace(ExistingDeviceId);
    public bool HasMicrophoneDestination => MicrophoneMode switch
    {
        MicrophoneDestinationMode.Integrated => HasSystemMicrophone ||
            (MonitorEnabled && !string.IsNullOrWhiteSpace(MonitorDeviceId)),
        MicrophoneDestinationMode.ExistingDevice => HasExistingDevice,
        _ => false
    };
    public bool CanShareDesktop => CaptureApplication ? CaptureProcessId is > 0 && CaptureProcessStartTicks is > 0
        : ExcludeOwnAudio || !string.IsNullOrWhiteSpace(CaptureId);
    public bool HasDuplicateMonitor => HasExistingDevice && MonitorEnabled &&
        SameEndpoint(ExistingDeviceId, MonitorDeviceId);
    public bool SupportsDuplex => !HasDuplicateMonitor && (CaptureApplication || ExcludeOwnAudio ||
        ((!MonitorEnabled || !SameEndpoint(CaptureId, MonitorDeviceId)) &&
         (!HasExistingDevice || !SameEndpoint(CaptureId, ExistingDeviceId))));

    private static bool SameEndpoint(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    public void ValidateFlags(int flags)
    {
        if ((flags & ~3) != 0) throw new ArgumentOutOfRangeException(nameof(flags));
        if ((flags & Protocol.DesktopFlag) != 0 && !CanShareDesktop)
            throw new InvalidOperationException(CaptureApplication ? "Selecciona una aplicación abierta para compartir su audio."
                : "Windows no tiene un dispositivo de reproducción disponible para capturar su audio.");
        if ((flags & Protocol.MicFlag) == 0) return;
        if (MicrophoneMode is not (MicrophoneDestinationMode.Integrated or MicrophoneDestinationMode.ExistingDevice))
            throw new InvalidOperationException("Selecciona un modo de destino válido para el micrófono.");
        if (!HasMicrophoneDestination)
            throw new InvalidOperationException(MicrophoneMode == MicrophoneDestinationMode.ExistingDevice
                ? "Selecciona una entrada de micrófono compatible para recibir la voz del teléfono. Comprueba el estado del dispositivo en Dispositivos."
                : "El micrófono de OscumaAudio no está instalado. Puedes elegir un dispositivo existente o seguir escuchando el PC en el teléfono.");
        if (MonitorEnabled && string.IsNullOrWhiteSpace(MonitorDeviceId))
            throw new InvalidOperationException("Elige auriculares o altavoces para escuchar tu voz, o desactiva Escucharme en el PC.");
        if (HasDuplicateMonitor)
            throw new InvalidOperationException("El destino existente y el monitor son el mismo dispositivo. Desactiva Escucharme en el PC o elige otros auriculares para evitar duplicar la voz.");
        if (flags == 3 && !SupportsDuplex)
            throw new InvalidOperationException(HasExistingDevice && !ExcludeOwnAudio && SameEndpoint(CaptureId, ExistingDeviceId)
                ? "La captura del PC incluye el destino del micrófono y devolvería tu voz al teléfono. Captura tus altavoces o auriculares habituales, o activa la exclusión de OscumaAudio."
                : "El monitor de tu voz se recapturaría. Desactiva Escucharme en el PC, usa otro dispositivo para el monitor o activa la exclusión de esta aplicación.");
    }
}
