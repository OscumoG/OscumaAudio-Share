using System.Runtime.InteropServices;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace OscumaAudioShare;

/// <summary>
/// Captures render streams from every process except OscumaAudio Share and its children.
/// Unlike endpoint loopback this covers ALL rendering endpoints. In particular, playback
/// of the remote microphone by this process is not sent straight back to the telephone.
/// </summary>
internal sealed class ProcessLoopbackCapture : IAudioCapture
{
    private const string ProcessLoopbackDevice = @"VAD\Process_Loopback";
    private const int BytesPerFrame = 4; // Stereo, signed PCM16, 48 kHz.
    private readonly Action<byte[]> onData;
    private readonly Action<Exception> onError;
    private readonly CaptureApplication? application;
    private readonly CancellationTokenSource stop = new();
    private readonly object lifecycle = new();
    private Thread? worker;
    private bool disposed, disposeOnWorkerExit;

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);

    public ProcessLoopbackCapture(Action<byte[]> onData, Action<Exception> onError, CaptureApplication? application = null)
    {
        this.onData = onData ?? throw new ArgumentNullException(nameof(onData));
        this.onError = onError ?? throw new ArgumentNullException(nameof(onError));
        this.application = application;
    }

    public void Start()
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!IsSupported)
                throw new PlatformNotSupportedException("La captura por aplicación requiere Windows build 20348 o posterior.");
            if (worker != null) throw new InvalidOperationException("La captura ya se inició.");
            worker = new Thread(Capture) { IsBackground = true, Name = "OAS-process-loopback" };
            try
            {
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }
            catch { worker = null; throw; }
        }
    }

    private void Capture()
    {
        CancellationToken ct = stop.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            using Process? selectedProcess = application == null ? null : ApplicationCapture.OpenVerified(application.ProcessId, application.StartTicks);
            // Keep the event alive until AFTER the IAudioClient has stopped and been released.
            using var samplesReady = new AutoResetEvent(false);
            using AudioClient client = WaitForActivation(ct, application);
            ct.ThrowIfCancellationRequested();
            client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback |
                AudioClientStreamFlags.AutoConvertPcm,
                0, 0, new WaveFormat(48000, 16, 2), Guid.Empty);
            client.SetEventHandle(samplesReady.SafeWaitHandle.DangerousGetHandle());
            AudioCaptureClient capture = client.AudioCaptureClient;
            WaitHandle[] signals = { ct.WaitHandle, samplesReady };
            bool started = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                client.Start();
                started = true;
                while (!ct.IsCancellationRequested)
                {
                    if (WaitHandle.WaitAny(signals, 1000) == 0) break;
                    if (selectedProcess?.HasExited == true)
                        throw new InvalidOperationException("La aplicación seleccionada se cerró. Elige otra aplicación antes de reanudar el audio.");
                    while (!ct.IsCancellationRequested && capture.GetNextPacketSize() > 0)
                    {
                        IntPtr source = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags);
                        try
                        {
                            int byteCount = checked(frames * BytesPerFrame);
                            for (int offset = 0; offset < byteCount && !ct.IsCancellationRequested;)
                            {
                                int count = Math.Min(Protocol.DesktopBytes, byteCount - offset);
                                byte[] packet = new byte[count];
                                if ((flags & AudioClientBufferFlags.Silent) == 0)
                                    Marshal.Copy(IntPtr.Add(source, offset), packet, 0, count);
                                // The owner only enqueues here. Never do socket I/O on this thread.
                                if (!ct.IsCancellationRequested) onData(packet);
                                offset += count;
                            }
                        }
                        finally { capture.ReleaseBuffer(frames); }
                    }
                }
            }
            finally { if (started) client.Stop(); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (!ct.IsCancellationRequested)
            {
                // Exceptions must never escape a background thread and kill the GUI process.
                try { onError(exception); } catch { }
            }
        }
        finally
        {
            lock (lifecycle)
                if (disposeOnWorkerExit) stop.Dispose();
        }
    }

    private static AudioClient WaitForActivation(CancellationToken ct, CaptureApplication? application)
    {
        Task<AudioClient> pending = ActivateAsync(application);
        try
        {
            return pending.WaitAsync(TimeSpan.FromSeconds(10), ct).GetAwaiter().GetResult();
        }
        catch
        {
            // ActivateAudioInterfaceAsync has no cancellation API. A stopped session must not
            // wait for it, free its input memory early, or leak a client delivered afterwards.
            _ = pending.ContinueWith(completed =>
            {
                if (completed.IsCompletedSuccessfully) completed.Result.Dispose();
                else _ = completed.Exception; // Observe a late activation failure.
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    private static async Task<AudioClient> ActivateAsync(CaptureApplication? application)
    {
        IntPtr parametersPointer = IntPtr.Zero, variantPointer = IntPtr.Zero;
        IActivateAudioInterfaceAsyncOperation? operation = null;
        var completion = new ProcessLoopbackActivationCompletion();
        try
        {
            var parameters = new ActivationParameters
            {
                ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
                ProcessId = checked((uint)(application?.ProcessId ?? Environment.ProcessId)),
                ProcessLoopbackMode = application == null ? 1 : 0 // EXCLUDE own tree / INCLUDE selected tree
            };
            parametersPointer = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParameters>());
            Marshal.StructureToPtr(parameters, parametersPointer, false);
            var variant = new BlobPropVariant
            {
                Type = 65, // VT_BLOB
                Blob = new NativeBlob
                {
                    Size = checked((uint)Marshal.SizeOf<ActivationParameters>()),
                    Data = parametersPointer
                }
            };
            variantPointer = Marshal.AllocHGlobal(Marshal.SizeOf<BlobPropVariant>());
            Marshal.StructureToPtr(variant, variantPointer, false);
            Guid iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(
                ProcessLoopbackDevice, ref iid, variantPointer, completion, out operation));
            // Do not query MixFormat: this virtual interface is initialized with an explicit format.
            return new AudioClient(await completion.Result.ConfigureAwait(false));
        }
        finally
        {
            // These allocations survive until the native callback, including cancellation by
            // the caller. The native operation retains the COM-visible completion object.
            if (operation != null) Marshal.ReleaseComObject(operation);
            if (variantPointer != IntPtr.Zero) Marshal.FreeHGlobal(variantPointer);
            if (parametersPointer != IntPtr.Zero) Marshal.FreeHGlobal(parametersPointer);
            GC.KeepAlive(completion);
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
            if (toJoin == Thread.CurrentThread)
            {
                disposeOnWorkerExit = true;
                return;
            }
        }
        toJoin?.Join();
        stop.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int ActivationType;
        public uint ProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBlob
    {
        public uint Size;
        public IntPtr Data;
    }

    // PROPVARIANT's union starts at offset 8. NativeBlob's pointer is naturally aligned:
    // BlobPropVariant is 16 bytes on x86 and 24 on x64, without hard-coded pointer offsets.
    [StructLayout(LayoutKind.Explicit)]
    private struct BlobPropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public NativeBlob Blob;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [In] ref Guid iid,
        IntPtr activationParameters,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);
}

// Public only to make their COM visibility unambiguous. No automatic class/IDispatch
// interface is exposed. Windows invokes the imported completion interface on an MTA.
[ComImport, ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IProcessLoopbackAgileObject { }

[ComVisible(true), ClassInterface(ClassInterfaceType.None),
 ComDefaultInterface(typeof(IActivateAudioInterfaceCompletionHandler))]
public sealed class ProcessLoopbackActivationCompletion :
    IActivateAudioInterfaceCompletionHandler, IProcessLoopbackAgileObject
{
    private readonly TaskCompletionSource<IAudioClient> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task<IAudioClient> Result => result.Task;

    public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
    {
        object? activated = null;
        try
        {
            operation.GetActivateResult(out int hr, out activated);
            Marshal.ThrowExceptionForHR(hr);
            var client = (IAudioClient)activated;
            activated = null; // Ownership passes to the task and then to AudioClient.
            if (!result.TrySetResult(client)) Marshal.ReleaseComObject(client);
        }
        catch (Exception exception)
        {
            try
            {
                if (activated != null && Marshal.IsComObject(activated)) Marshal.ReleaseComObject(activated);
            }
            finally { result.TrySetException(exception); }
        }
    }
}
