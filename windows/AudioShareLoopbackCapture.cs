/*
   Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
*/

// Modified for OscumaAudio Share: C# port of do_loopback_recording from
// mkckr0/audio-share, server-core/src/win32/audio_manager_impl.cpp,
// commit 342751fe675367483170b002ec6054e243966dc0 (v0.3.4).
// Uses existing NAudio COM bindings, exact endpoint IDs, native format negotiation
// and the device period. Added OAS1 conversion, cancellation, deterministic cleanup
// and recoverable session errors in place of upstream's process-wide exit().
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OscumaAudioShare;

internal sealed class AudioShareLoopbackCapture : IAudioCapture
{
    private readonly string deviceId;
    private readonly Action<byte[]> onData;
    private readonly Action<Exception> onError;
    private readonly CancellationTokenSource stop = new();
    private readonly object lifecycle = new();
    private Thread? worker;
    private bool disposed, disposeOnWorkerExit;

    public AudioShareLoopbackCapture(string deviceId, Action<byte[]> onData, Action<Exception> onError)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) throw new ArgumentException("Selecciona una salida de audio del PC.", nameof(deviceId));
        this.deviceId = deviceId;
        this.onData = onData ?? throw new ArgumentNullException(nameof(onData));
        this.onError = onError ?? throw new ArgumentNullException(nameof(onError));
    }

    public void Start()
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (worker != null) throw new InvalidOperationException("La captura ya se inició.");
            worker = new Thread(Capture) { IsBackground = true, Name = "OAS-AudioShare-loopback" };
            try { worker.SetApartmentState(ApartmentState.MTA); worker.Start(); }
            catch { worker = null; throw; }
        }
    }

    private void Capture()
    {
        CancellationToken cancellation = stop.Token;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = enumerator.GetDevice(deviceId);
            if (device.DataFlow != DataFlow.Render || (device.State & DeviceState.Active) == 0)
                throw new InvalidOperationException("La salida seleccionada ya no está activa. Actualiza los dispositivos.");
            using AudioClient client = device.AudioClient;
            WaveFormat format = client.MixFormat;
            if (!client.IsFormatSupported(AudioClientShareMode.Shared, format, out WaveFormatExtensible closest))
                format = closest ?? throw new NotSupportedException("La salida no admite un formato de captura compartido.");
            var converter = new AudioSharePcmConverter(format, onData);
            long devicePeriod = client.MinimumDevicePeriod;
            int pollMilliseconds = (int)Math.Clamp((devicePeriod + 9999) / 10000, 1, 20);
            cancellation.ThrowIfCancellationRequested();
            // As in Audio Share, this is capacity, not an intentional one-second
            // playback delay: every available packet is drained each device tick.
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback,
                10_000_000, 0, format, Guid.Empty);
            AudioCaptureClient capture = client.AudioCaptureClient; // Owned/disposed by AudioClient.
            var source = new NativeSource(capture);
            var pump = new AudioShareCapturePump(converter, client.BufferSize);
            bool started = false;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                client.Start();
                started = true;
                while (!cancellation.WaitHandle.WaitOne(pollMilliseconds))
                    pump.Drain(source, cancellation);
            }
            finally { if (started) client.Stop(); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
                try { onError(error); } catch { /* Never terminate the GUI from an audio worker. */ }
        }
        finally
        {
            lock (lifecycle)
                if (disposeOnWorkerExit) stop.Dispose();
        }
    }

    public void Dispose()
    {
        Thread? toJoin;
        lock (lifecycle)
        {
            if (disposed) return;
            disposed = true;
            stop.Cancel();
            toJoin = worker;
            if (toJoin == Thread.CurrentThread) { disposeOnWorkerExit = true; return; }
        }
        toJoin?.Join();
        stop.Dispose();
    }

    private sealed class NativeSource(AudioCaptureClient capture) : IAudioShareCaptureSource
    {
        public int GetNextPacketSize() => capture.GetNextPacketSize();
        public AudioShareCaptureBuffer GetBuffer()
        {
            IntPtr data = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags);
            return new(data, frames, (flags & AudioClientBufferFlags.Silent) != 0,
                (flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
        }
        public void ReleaseBuffer(int frames) => capture.ReleaseBuffer(frames);
    }
}
