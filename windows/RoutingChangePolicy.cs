namespace OscumaAudioShare;

// Route changes use local permission, not the peer's effective state. A peer
// may resume a locally enabled direction at any time without another UI action.
internal static class RoutingChangePolicy
{
    public static bool CanChange(int localFlags, int direction, bool busy)
        => !busy && (localFlags & direction) == 0;

    public static bool CaptureChanged(AudioRoutingOptions previous, AudioRoutingOptions next)
        => previous.CaptureId != next.CaptureId || previous.ExcludeOwnAudio != next.ExcludeOwnAudio ||
           previous.CaptureApplication != next.CaptureApplication || previous.CaptureProcessId != next.CaptureProcessId ||
           previous.CaptureProcessStartTicks != next.CaptureProcessStartTicks;

    public static bool MicrophoneChanged(AudioRoutingOptions previous, AudioRoutingOptions next)
        => previous.MicrophoneMode != next.MicrophoneMode || previous.ExistingDeviceId != next.ExistingDeviceId ||
           previous.ExistingMicrophoneId != next.ExistingMicrophoneId ||
           previous.MicrophoneDevicePath != next.MicrophoneDevicePath || previous.MonitorEnabled != next.MonitorEnabled ||
           previous.MonitorDeviceId != next.MonitorDeviceId;

    public static void Validate(AudioRoutingOptions previous, AudioRoutingOptions next, int localFlags, bool busy)
    {
        if (CaptureChanged(previous, next) && !CanChange(localFlags, Protocol.DesktopFlag, busy))
            throw new InvalidOperationException("Pausa el audio del PC y espera a que termine la operación actual antes de cambiar su captura.");
        if (MicrophoneChanged(previous, next) && !CanChange(localFlags, Protocol.MicFlag, busy))
            throw new InvalidOperationException("Pausa el micrófono y espera a que termine la operación actual antes de cambiar su destino o monitor.");
        // Incomplete settings are permitted only for paused directions. Enabling
        // them later validates the complete route, including duplex feedback.
        next.ValidateFlags(localFlags);
    }
}

// Each open receives one immutable route. Replacing the current configuration
// never reroutes an already-open sink/capture underneath the audio worker.
internal sealed class AudioRoutingSource(Func<AudioRoutingOptions> current)
{
    public AudioRoutingOptions Snapshot(int flags)
    {
        AudioRoutingOptions snapshot = current();
        snapshot.ValidateFlags(flags);
        return snapshot;
    }
}
