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
    public IAudioPlayback CreatePlayback(Action<Exception> onError) =>
        MicrophonePlayback.Open(routing, levels, IntegratedMicrophone.OpenSink,
            id => new DevicePlayback(id, onError));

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
            MMDevice? openedDevice = null;
            WasapiOut? openedOutput = null;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                // Resolve this exact endpoint when capture is enabled. A removed
                // or changed device must never redirect voice to the default output.
                openedDevice = enumerator.GetDevice(id);
                if (openedDevice.DataFlow != DataFlow.Render || (openedDevice.State & DeviceState.Active) == 0)
                    throw new InvalidOperationException("El dispositivo seleccionado ya no es una salida de reproducción activa.");
                device = openedDevice;
                buffer = new BufferedWaveProvider(new WaveFormat(48000, 16, 1))
                { BufferDuration = TimeSpan.FromMilliseconds(160), DiscardOnBufferOverflow = true };
                openedOutput = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
                output = openedOutput;
                output.PlaybackStopped += (_, e) =>
                { if (e.Exception != null && Volatile.Read(ref disposed) == 0) onError(e.Exception); };
                output.Init(buffer); output.Play();
            }
            catch (Exception error)
            {
                Interlocked.Exchange(ref disposed, 1);
                try { openedOutput?.Dispose(); } catch { /* Preserve the opening failure. */ }
                try { openedDevice?.Dispose(); } catch { /* Preserve the opening failure. */ }
                throw new InvalidOperationException("No se pudo abrir la salida elegida para la voz. Actualiza dispositivos y comprueba que el controlador permita reproducción WASAPI compartida. " + error.Message, error);
            }
        }
        public void Write(byte[] pcm)
        {
            if (buffer.BufferedDuration > TimeSpan.FromMilliseconds(100)) buffer.ClearBuffer();
            buffer.AddSamples(pcm, 0, pcm.Length);
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { try { output.Stop(); } finally { buffer.ClearBuffer(); output.Dispose(); } }
            finally { device.Dispose(); }
        }
    }
    private sealed class LoopbackCapture(MMDevice device) : WasapiCapture(device, false, 20)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }
}
