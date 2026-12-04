using System.Buffers.Binary;
using System.Diagnostics;

namespace OscumaAudioShare;

internal sealed record SessionStatisticsSnapshot(long TxBytes, long RxBytes, long TxFrames, long RxFrames,
    double TxBytesPerSecond, double RxBytesPerSecond, int QueuedFrames, long DroppedFrames,
    double MicPeakDbfs, double MicRmsDbfs, double DesktopPeakDbfs, double DesktopRmsDbfs,
    double? RttMs, double? JitterMs, double UptimeSeconds);

// Counts application frames (five-byte header included), not encrypted network
// bytes. Jitter is deviation of arrival spacing from the previous PCM duration;
// it is not one-way latency. Overflow counters are local queue discards.
internal sealed class SessionStatistics
{
    private readonly object sync = new();
    private readonly Func<long> timestamp;
    private readonly long start;
    private long txBytes, rxBytes, txFrames, rxFrames, previousTx, previousRx, rateAt;
    private double txRate, rxRate;
    private double micPeak = -96, micRms = -96, desktopPeak = -96, desktopRms = -96;
    private long micAt, desktopAt, arrivalAt, rttAt;
    private double previousDuration, jitter;
    private bool hasJitter, hasArrival, hasMic, hasDesktop;
    private double? rtt;
    public SessionStatistics(Func<long>? timestamp = null)
    {
        this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
        start = rateAt = this.timestamp();
    }
    public void Sent(byte kind, byte[] payload)
    {
        lock (sync)
        {
            txBytes += payload.Length + 5; txFrames++;
            if (kind is Protocol.Mic or Protocol.Desktop) Meter(kind, payload);
        }
    }
    public void Received(byte kind, byte[] payload)
    {
        lock (sync)
        {
            rxBytes += payload.Length + 5; rxFrames++;
            if (kind is not (Protocol.Mic or Protocol.Desktop)) return;
            ReceivedAudio(kind, payload);
        }
    }
    public void SourceAudio(byte kind, byte[] pcm) { lock (sync) Meter(kind, pcm); }
    public void ReceivedAudio(byte kind, byte[] payload)
    {
        lock (sync)
        {
            Meter(kind, payload);
            long now = timestamp();
            if (hasArrival && Seconds(now - arrivalAt) is >= 0 and < 1)
            {
                double deviation = Math.Abs(Seconds(now - arrivalAt) * 1000 - previousDuration);
                jitter += (deviation - jitter) / 16; hasJitter = true;
            }
            else { jitter = 0; hasJitter = false; }
            arrivalAt = now; hasArrival = true;
            previousDuration = payload.Length * 1000.0 / (48000 * (kind == Protocol.Mic ? 2 : 4));
        }
    }
    public void RoundTrip(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        lock (sync) { rtt = milliseconds; rttAt = timestamp(); }
    }
    public SessionStatisticsSnapshot Snapshot(int queueFrames, long droppedFrames, int activeFlags)
    {
        lock (sync)
        {
            long now = timestamp();
            double elapsed = Seconds(now - rateAt);
            if (elapsed >= .25)
            {
                txRate = (txBytes - previousTx) / elapsed; rxRate = (rxBytes - previousRx) / elapsed;
                previousTx = txBytes; previousRx = rxBytes; rateAt = now;
            }
            return new(txBytes, rxBytes, txFrames, rxFrames, txRate, rxRate, queueFrames, droppedFrames,
                (activeFlags & 1) == 0 || !hasMic || Seconds(now - micAt) > .5 ? -96 : micPeak, (activeFlags & 1) == 0 || !hasMic || Seconds(now - micAt) > .5 ? -96 : micRms,
                (activeFlags & 2) == 0 || !hasDesktop || Seconds(now - desktopAt) > .5 ? -96 : desktopPeak, (activeFlags & 2) == 0 || !hasDesktop || Seconds(now - desktopAt) > .5 ? -96 : desktopRms,
                rtt.HasValue && Seconds(now - rttAt) is >= 0 and < 3 ? rtt : null,
                hasJitter && Seconds(now - arrivalAt) is >= 0 and < 1 ? jitter : null, Seconds(now - start));
        }
    }
    private static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;
    private void Meter(byte kind, byte[] pcm)
    {
        double peak = 0, sum = 0;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            double sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2)) / 32768.0;
            peak = Math.Max(peak, Math.Abs(sample)); sum += sample * sample;
        }
        double rms = pcm.Length == 0 ? 0 : Math.Sqrt(sum / (pcm.Length / 2));
        double peakDb = peak > .0000158489319246 ? 20 * Math.Log10(peak) : -96;
        double rmsDb = rms > .0000158489319246 ? 20 * Math.Log10(rms) : -96;
        if (kind == Protocol.Mic) { micPeak = peakDb; micRms = rmsDb; micAt = timestamp(); hasMic = true; }
        else { desktopPeak = peakDb; desktopRms = rmsDb; desktopAt = timestamp(); hasDesktop = true; }
    }
}

// All probe writes run on the session's sole writer. One bounded pending reply
// and one outstanding request; a stale/unrequested pong cannot alter RTT.
internal sealed class TelemetryProbe
{
    private readonly object sync = new();
    private readonly Func<long> timestamp;
    private byte[]? pong;
    private long token, sentAt, lastAt;
    private bool outstanding, hasSent;
    public TelemetryProbe(Func<long>? timestamp = null) => this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
    public void ReceivePing(byte[] payload) { lock (sync) pong = (byte[])payload.Clone(); }
    public byte[]? TakePong() { lock (sync) { byte[]? result = pong; pong = null; return result; } }
    public byte[]? NextPing()
    {
        lock (sync)
        {
            long now = timestamp();
            if ((hasSent && now - lastAt < Stopwatch.Frequency) || (outstanding && now - sentAt < 3 * Stopwatch.Frequency)) return null;
            token++; sentAt = lastAt = now; outstanding = hasSent = true;
            byte[] result = new byte[8]; BinaryPrimitives.WriteInt64BigEndian(result, token); return result;
        }
    }
    public double? ReceivePong(byte[] payload)
    {
        lock (sync)
        {
            if (!outstanding || payload.Length != 8 || BinaryPrimitives.ReadInt64BigEndian(payload) != token) return null;
            long elapsed = timestamp() - sentAt;
            outstanding = false;
            // The writer may be delayed by audio backpressure. A late reply
            // must not resurrect an expired request before NextPing runs.
            return elapsed is >= 0 && elapsed < 3 * Stopwatch.Frequency
                ? elapsed * 1000.0 / Stopwatch.Frequency : null;
        }
    }
}
