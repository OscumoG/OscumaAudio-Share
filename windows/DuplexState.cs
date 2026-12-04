namespace OscumaAudioShare;

internal readonly record struct DuplexSnapshot(int Local, int Remote, int Effective,
    long Revision, long MicGeneration, long DesktopGeneration);
internal readonly record struct AudioFrame(long Generation, byte[] Pcm);

// El apagado invalida inmediatamente las colas y los callbacks de la captura anterior.
internal sealed class DuplexState
{
    private readonly object sync = new();
    private readonly Queue<AudioFrame> mic = new(), desktop = new();
    private const int Capacity = 6;
    private int local, remote, effective;
    private long revision, micGeneration, desktopGeneration;
    private long droppedFrames;
    public int QueuedFrames { get { lock (sync) return mic.Count + desktop.Count; } }
    public long DroppedFrames { get { lock (sync) return droppedFrames; } }
    public DuplexSnapshot Snapshot
    {
        get { lock (sync) return new(local, remote, effective, revision, micGeneration, desktopGeneration); }
    }
    public void SetLocal(int flags)
    {
        ValidateFlags(flags);
        lock (sync)
        {
            if (local == flags) return;
            local = flags; revision++; UpdateEffective();
        }
    }
    public void SetRemote(int flags)
    {
        ValidateFlags(flags);
        lock (sync) { remote = flags; UpdateEffective(); }
    }
    public void Reset()
    {
        lock (sync)
        {
            local = remote = effective = 0; revision++;
            micGeneration++; desktopGeneration++;
            mic.Clear(); desktop.Clear();
        }
    }
    private void UpdateEffective()
    {
        int next = local & remote;
        if (((effective ^ next) & Protocol.MicFlag) != 0) { micGeneration++; mic.Clear(); }
        if (((effective ^ next) & Protocol.DesktopFlag) != 0) { desktopGeneration++; desktop.Clear(); }
        effective = next;
    }
    public bool IsCurrent(int direction, long generation)
    {
        ValidateDirection(direction);
        lock (sync) return (effective & direction) != 0 && generation == Generation(direction);
    }
    public void Enqueue(int direction, long generation, byte[] pcm)
    {
        ValidateDirection(direction);
        lock (sync)
        {
            if ((effective & direction) == 0 || Generation(direction) != generation) return;
            var queue = direction == Protocol.MicFlag ? mic : desktop;
            if (queue.Count == Capacity) { queue.Dequeue(); droppedFrames++; }
            queue.Enqueue(new(generation, pcm));
        }
    }
    public bool TryDequeue(int direction, out AudioFrame frame)
    {
        ValidateDirection(direction);
        lock (sync)
        {
            var queue = direction == Protocol.MicFlag ? mic : desktop;
            if ((effective & direction) == 0 || queue.Count == 0) { frame = default; return false; }
            frame = queue.Dequeue(); return true;
        }
    }
    private long Generation(int direction) => direction == Protocol.MicFlag ? micGeneration : desktopGeneration;
    private static void ValidateDirection(int direction)
    {
        if (direction != Protocol.MicFlag && direction != Protocol.DesktopFlag) throw new ArgumentOutOfRangeException(nameof(direction));
    }
    private static void ValidateFlags(int flags)
    {
        if ((flags & ~3) != 0) throw new ArgumentOutOfRangeException(nameof(flags));
    }
}
