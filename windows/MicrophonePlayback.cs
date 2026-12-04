namespace OscumaAudioShare;

// This composition is shared by the real Windows backend and the synthetic
// tests. The selected destination always receives the original microphone PCM;
// only the optional listening monitor applies its own level.
internal static class MicrophonePlayback
{
    public static IAudioPlayback Open(AudioRoutingOptions routing, AudioLevels levels,
        Func<string, IAudioPlayback> openIntegrated, Func<string, IAudioPlayback> openRender)
    {
        routing.ValidateFlags(Protocol.MicFlag);
        var sinks = new List<IAudioPlayback>();
        try
        {
            if (routing.HasExistingDevice) sinks.Add(openRender(routing.ExistingDeviceId!));
            else if (routing.HasSystemMicrophone) sinks.Add(openIntegrated(routing.MicrophoneDevicePath!));
            if (routing.MonitorEnabled)
                sinks.Add(new LevelControlledPlayback(openRender(routing.MonitorDeviceId!), () => levels.MonitorPercent));
            return new Destinations(sinks);
        }
        catch
        {
            foreach (var sink in sinks) try { sink.Dispose(); } catch { /* Preserve the opening failure. */ }
            throw;
        }
    }

    private sealed class Destinations(List<IAudioPlayback> sinks) : IAudioPlayback
    {
        private int disposed;
        public void Write(byte[] pcm)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            foreach (var sink in sinks) sink.Write(pcm);
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            Exception? failure = null;
            foreach (var sink in sinks)
                try { sink.Dispose(); } catch (Exception e) { failure ??= e; }
            if (failure != null) throw failure;
        }
    }
}
