namespace OscumaAudioShare;

// La publicación del micrófono no es una ruta de reproducción. Solo el monitor
// opcional puede realimentarse a la captura del audio del PC.
internal sealed record AudioRoutingOptions(string? CaptureId, bool ExcludeOwnAudio,
    string? MicrophoneDevicePath, bool MonitorEnabled, string? MonitorDeviceId)
{
    public bool HasSystemMicrophone => !string.IsNullOrWhiteSpace(MicrophoneDevicePath);
    public bool HasMicrophoneDestination => HasSystemMicrophone ||
        (MonitorEnabled && !string.IsNullOrWhiteSpace(MonitorDeviceId));
    public bool CanShareDesktop => ExcludeOwnAudio || !string.IsNullOrWhiteSpace(CaptureId);
    public bool SupportsDuplex => !MonitorEnabled || ExcludeOwnAudio || CaptureId != MonitorDeviceId;

    public void ValidateFlags(int flags)
    {
        if ((flags & ~3) != 0) throw new ArgumentOutOfRangeException(nameof(flags));
        if ((flags & Protocol.DesktopFlag) != 0 && !CanShareDesktop)
            throw new InvalidOperationException("Windows no tiene un dispositivo de reproducción disponible para capturar su audio.");
        if ((flags & Protocol.MicFlag) == 0) return;
        if (!HasMicrophoneDestination)
            throw new InvalidOperationException("El micrófono de OscumaAudio no está instalado. Puedes seguir escuchando el PC en el teléfono.");
        if (MonitorEnabled && string.IsNullOrWhiteSpace(MonitorDeviceId))
            throw new InvalidOperationException("Elige auriculares o altavoces para escuchar tu voz, o desactiva Escucharme en el PC.");
        if (flags == 3 && !SupportsDuplex)
            throw new InvalidOperationException("El monitor de tu voz se recapturaría. Desactiva Escucharme en el PC, usa otro dispositivo para el monitor o activa la exclusión de esta aplicación.");
    }
}
