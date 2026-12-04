using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OscumaAudioShare;

internal sealed class WindowsAudioBackend(AudioRoutingOptions routing, AudioLevels levels) : IAudioBackend
{
    public bool SupportsDuplex => routing.SupportsDuplex;
    public void ValidateFlags(int flags) => routing.ValidateFlags(flags);
    public IAudioCapture CreateCapture(Action<byte[]> onData, Action<Exception> onError)
    {
        routing.ValidateFlags(Protocol.DesktopFlag);
        void Deliver(byte[] data) => onData(Pcm16Gain.ScaleCopy(data, levels.DesktopPercent));
        return routing.ExcludeOwnAudio ? new ProcessLoopbackCapture(Deliver, onError)
            : new DeviceCapture(routing.CaptureId!, Deliver, onError);
    }
    public IAudioPlayback CreatePlayback(Action<Exception> onError)
    {
        routing.ValidateFlags(Protocol.MicFlag);
        var sinks = new List<IAudioPlayback>();
        try
        {
            if (routing.HasSystemMicrophone) sinks.Add(IntegratedMicrophone.OpenSink(routing.MicrophoneDevicePath!));
            if (routing.MonitorEnabled) sinks.Add(new LevelControlledPlayback(
                new DevicePlayback(routing.MonitorDeviceId!, onError), () => levels.MonitorPercent));
            return new MicrophoneDestinations(sinks);
        }
        catch
        {
            foreach (var sink in sinks) try { sink.Dispose(); } catch { /* Preserve the opening failure. */ }
            throw;
        }
    }
    private sealed class MicrophoneDestinations(List<IAudioPlayback> sinks) : IAudioPlayback
    {
        public void Write(byte[] pcm) { foreach (var sink in sinks) sink.Write(pcm); }
        public void Dispose()
        {
            Exception? failure = null;
            foreach (var sink in sinks)
                try { sink.Dispose(); } catch (Exception e) { failure ??= e; }
            if (failure != null) throw failure;
        }
    }

    private sealed class DeviceCapture : IAudioCapture
    {
        private readonly MMDevice device;
        private readonly LoopbackCapture capture;
        private int disposed;
        public DeviceCapture(string id, Action<byte[]> onData, Action<Exception> onError)
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDevice(id);
            try
            {
                capture = new LoopbackCapture(device) { WaveFormat = new WaveFormat(48000, 16, 2) };
                capture.DataAvailable += (_, e) =>
                {
                    if (Volatile.Read(ref disposed) != 0) return;
                    for (int offset = 0; offset + 4 <= e.BytesRecorded;)
                    {
                        int count = Math.Min(Protocol.DesktopBytes, e.BytesRecorded - offset) & ~3;
                        onData(e.Buffer.AsSpan(offset, count).ToArray());
                        offset += count;
                    }
                };
                capture.RecordingStopped += (_, e) =>
                { if (e.Exception != null && Volatile.Read(ref disposed) == 0) onError(e.Exception); };
            }
            catch { device.Dispose(); throw; }
        }
        public void Start() => capture.StartRecording();
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { capture.Dispose(); } finally { device.Dispose(); }
        }
    }

    private sealed class DevicePlayback : IAudioPlayback
    {
        private readonly MMDevice device;
        private readonly WasapiOut output;
        private readonly BufferedWaveProvider buffer;
        private int disposed;
        public DevicePlayback(string id, Action<Exception> onError)
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDevice(id);
            buffer = new BufferedWaveProvider(new WaveFormat(48000, 16, 1))
            { BufferDuration = TimeSpan.FromMilliseconds(160), DiscardOnBufferOverflow = true };
            output = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
            try
            {
                output.PlaybackStopped += (_, e) =>
                { if (e.Exception != null && Volatile.Read(ref disposed) == 0) onError(e.Exception); };
                output.Init(buffer); output.Play();
            }
            catch { output.Dispose(); device.Dispose(); throw; }
        }
        public void Write(byte[] pcm)
        {
            if (buffer.BufferedDuration > TimeSpan.FromMilliseconds(100)) buffer.ClearBuffer();
            buffer.AddSamples(pcm, 0, pcm.Length);
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { output.Stop(); buffer.ClearBuffer(); output.Dispose(); }
            finally { device.Dispose(); }
        }
    }
    private sealed class LoopbackCapture(MMDevice device) : WasapiCapture(device, false, 20)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }
}
