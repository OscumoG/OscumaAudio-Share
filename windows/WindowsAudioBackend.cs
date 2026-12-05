using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OscumaAudioShare;

internal sealed class WindowsAudioBackend(Func<AudioRoutingOptions> routing, AudioLevels levels,
    AudioProcessingOptions? processing = null, StudioRecording? recording = null) : IAudioBackend
{
    private readonly AudioRoutingSource routes = new(routing);
    public bool SupportsDuplex => routes.Snapshot(0).SupportsDuplex;
    public void ValidateFlags(int flags)
    {
        var selected = routes.Snapshot(flags);
        if ((flags & Protocol.DesktopFlag) == 0 || !selected.CaptureApplication) return;
        try { using var process = ApplicationCapture.OpenVerified(selected.CaptureProcessId!.Value, selected.CaptureProcessStartTicks!.Value); }
        catch (System.ComponentModel.Win32Exception e)
        { throw new InvalidOperationException("No se puede acceder a la aplicación elegida. Actualiza la lista y selecciona una aplicación disponible.", e); }
    }
    public IAudioCapture CreateCapture(Action<byte[]> onData, Action<Exception> onError)
    {
        var selected = routes.Snapshot(Protocol.DesktopFlag);
        var dsp = new Pcm16Dsp(2, () => processing?.Desktop ?? new DspSettings());
        void Deliver(byte[] data)
        {
            byte[] output = dsp.Process(Pcm16Gain.ScaleCopy(data, levels.DesktopPercent));
            recording?.Write(true, output);
            onData(output);
        }
        return selected.CaptureApplication ? new ProcessLoopbackCapture(Deliver, onError,
                new CaptureApplication(selected.CaptureProcessId!.Value, selected.CaptureProcessStartTicks!.Value, "Aplicación seleccionada"))
            : selected.ExcludeOwnAudio ? new ProcessLoopbackCapture(Deliver, onError)
            : new AudioShareLoopbackCapture(selected.CaptureId!, Deliver, onError);
    }
    public IAudioPlayback CreatePlayback(Action<Exception> onError)
    {
        var selected = routes.Snapshot(Protocol.MicFlag);
        WindowsAudioDevices.ValidateMicrophone(selected);
        var output = MicrophonePlayback.Open(selected, levels, IntegratedMicrophone.OpenSink,
            id => new DevicePlayback(id, onError));
        return recording == null ? output : new RecordedPlayback(output, recording);
    }

    private sealed class RecordedPlayback(IAudioPlayback output, StudioRecording recording) : IAudioPlayback
    {
        public void Write(byte[] pcm) { recording.Write(false, pcm); output.Write(pcm); }
        public void Dispose() => output.Dispose();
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
}
