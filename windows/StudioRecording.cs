using System.Buffers.Binary;
using System.Threading.Channels;

namespace OscumaAudioShare;

// Explicit local WAV recording. The audio callback never waits for disk I/O;
// an overloaded writer stops recording and retains a finalized partial file.
internal sealed class StudioRecording : IDisposable
{
    private readonly object sync = new();
    private readonly Action<string> report;
    private RecordingRun? active;
    private RecordingRun? latest;
    private Task pendingStops = Task.CompletedTask;
    private string[] files = [];
    private string status = "Sin grabación";
    public StudioRecording(Action<string> report) { this.report = report; }
    public object Snapshot { get { lock (sync) return new { active = active != null, files = files.ToArray(), status }; } }
    public bool IsActive { get { lock (sync) return active != null; } }

    public void Start(string directory, string direction)
    {
        if (direction is not ("desktop" or "mic" or "both")) throw new ArgumentException("Dirección de grabación desconocida.");
        lock (sync)
        {
            if (active != null) throw new InvalidOperationException("Ya hay una grabación en curso.");
            Directory.CreateDirectory(directory);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
            var next = new RecordingRun(directory, stamp, direction, Completed);
            active = latest = next; files = next.Files;
            status = "Grabando WAV local. Solo se guardan los bloques de las direcciones que hayas activado.";
            next.Start();
        }
    }
    public void Write(bool desktop, byte[] pcm)
    {
        RecordingRun? target;
        lock (sync) target = active;
        target?.Enqueue(desktop, pcm);
    }
    public Task StopAsync()
    {
        lock (sync)
        {
            if (active is { } previous)
            {
                active = null;
                status = "Finalizando el archivo WAV…";
                previous.Stop();
                pendingStops = pendingStops.IsCompletedSuccessfully ? previous.Completion
                    : Task.WhenAll(pendingStops, previous.Completion);
            }
            // A timer may already have requested stop. Closing the window must
            // still await that writer, and any earlier writer being finalized.
            return pendingStops;
        }
    }
    private void Completed(RecordingRun run, string message)
    {
        lock (sync)
        {
            if (!ReferenceEquals(latest, run)) return;
            if (ReferenceEquals(active, run)) active = null;
            status = message;
        }
        report(message);
    }
    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private sealed class RecordingRun
    {
        private readonly Channel<(bool Desktop, byte[] Pcm)> queue = Channel.CreateBounded<(bool, byte[])>(new BoundedChannelOptions(100)
        { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
        private readonly WaveWriter? desktop, microphone;
        private readonly Action<RecordingRun, string> completed;
        private string? issue;
        private int stopped;
        public string[] Files { get; }
        public Task Completion { get; private set; } = Task.CompletedTask;
        public RecordingRun(string directory, string stamp, string direction, Action<RecordingRun, string> completed)
        {
            this.completed = completed;
            try
            {
                if (direction is "desktop" or "both") desktop = new WaveWriter(Path.Combine(directory, "Oscuma-PC-" + stamp + ".wav"), 2);
                if (direction is "mic" or "both") microphone = new WaveWriter(Path.Combine(directory, "Oscuma-Mic-" + stamp + ".wav"), 1);
                Files = new[] { desktop?.Path, microphone?.Path }.OfType<string>().ToArray();
            }
            catch { desktop?.Dispose(); microphone?.Dispose(); throw; }
        }
        public void Start() => Completion = Task.Run(Run);
        public void Enqueue(bool isDesktop, byte[] data)
        {
            if (Volatile.Read(ref stopped) != 0 || (isDesktop ? desktop : microphone) == null) return;
            if (!queue.Writer.TryWrite((isDesktop, data.ToArray())))
            {
                // Stop can complete the channel after the initial check. That
                // ordinary shutdown is not an overloaded disk.
                if (Volatile.Read(ref stopped) != 0) return;
                Interlocked.CompareExchange(ref issue, "La grabación se detuvo porque el disco no pudo seguir el ritmo. Se conservaron los bloques escritos.", null);
                Stop();
            }
        }
        public void Stop()
        {
            if (Interlocked.Exchange(ref stopped, 1) == 0) queue.Writer.TryComplete();
        }
        private async Task Run()
        {
            try
            {
                await foreach (var block in queue.Reader.ReadAllAsync())
                    (block.Desktop ? desktop : microphone)?.Write(block.Pcm);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { issue = "La grabación se detuvo: " + e.Message; }
            finally
            {
                Stop();
                try { desktop?.Dispose(); } catch (IOException e) { issue = "No se pudo finalizar el WAV del PC: " + e.Message; }
                try { microphone?.Dispose(); } catch (IOException e) { issue = "No se pudo finalizar el WAV del micrófono: " + e.Message; }
                completed(this, issue ?? "Grabación guardada en WAV (PCM16, 48 kHz). Los intervalos pausados no añaden silencio.");
            }
        }
    }

    private sealed class WaveWriter : IDisposable
    {
        private readonly FileStream file;
        private readonly int channels;
        private uint bytes;
        public string Path { get; }
        public WaveWriter(string path, int channels)
        {
            Path = path; this.channels = channels;
            file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            try { file.Write(new byte[44]); }
            catch { file.Dispose(); throw; }
        }
        public void Write(byte[] pcm)
        {
            if (pcm.Length % (channels * 2) != 0) throw new IOException("Bloque PCM incompleto.");
            if (bytes + (long)pcm.Length > 2_000_000_000) throw new IOException("Se alcanzó el límite de 2 GB por WAV. Inicia otra grabación.");
            file.Write(pcm); bytes += (uint)pcm.Length;
        }
        public void Dispose()
        {
            try
            {
                byte[] header = new byte[44];
                "RIFF"u8.CopyTo(header); BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 36 + bytes);
                "WAVEfmt "u8.CopyTo(header.AsSpan(8)); BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 16);
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(20), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(22), (ushort)channels);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), 48000);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), (uint)(48000 * channels * 2));
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), (ushort)(channels * 2));
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(34), 16);
                "data"u8.CopyTo(header.AsSpan(36)); BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), bytes);
                file.Position = 0; file.Write(header); file.Flush(true);
            }
            finally { file.Dispose(); }
        }
    }
}
