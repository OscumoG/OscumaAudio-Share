using System.Buffers.Binary;

namespace OscumaAudioShare;

internal sealed record DspMeterSnapshot(double PeakDbfs, double RmsDbfs, long ClippedSamples);

// A source-owned 48 kHz chain: Android microphone or Windows desktop. Each
// instance belongs to one stream/worker. No look-ahead or extra audio queue.
internal sealed class Pcm16Dsp
{
    private static readonly double[] Frequencies = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private readonly int channels;
    private readonly Func<DspSettings> settings;
    private readonly Filter[,] filters;
    private DspSettings? current;
    private DspMeterSnapshot meter = new(-96, -96, 0);
    private long clipped;
    private double envelope, gateGain = 1, compressionGain = 1, agcGain = 1, power;
    private bool gateOpen = true;
    private static readonly double EnvelopeAttack = Math.Exp(-1.0 / (48000 * .003));
    private static readonly double EnvelopeRelease = Math.Exp(-1.0 / (48000 * .080));
    private static readonly double PowerRate = 1 - Math.Exp(-1.0 / 2400), AgcRise = Math.Exp(-1.0 / 24000), AgcFall = Math.Exp(-1.0 / 960), CompressorRise = Math.Exp(-1.0 / 4800), CompressorFall = Math.Exp(-1.0 / 240);

    public Pcm16Dsp(int channels, Func<DspSettings> settings)
    {
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));
        this.channels = channels; this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        filters = new Filter[channels, 11];
    }
    public DspMeterSnapshot Snapshot => Volatile.Read(ref meter);

    public byte[] Process(byte[] pcm)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        if (pcm.Length % (channels * 2) != 0) throw new ArgumentException("PCM16 incompleto.", nameof(pcm));
        DspSettings selected = settings();
        if (!ReferenceEquals(selected, current)) Configure(selected.Validate());
        if (!selected.Enabled) { Measure(pcm); return pcm; }
        byte[] output = new byte[pcm.Length];
        double preGain = Math.Pow(10, selected.GainDb / 20);
        double threshold = Math.Pow(10, selected.GateDb / 20);
        double leftBalance = selected.Balance > 0 ? 1 - selected.Balance / 100 : 1;
        double rightBalance = selected.Balance < 0 ? 1 + selected.Balance / 100 : 1;
        double width = selected.Width / 100;
        const double ceiling = .8912509381337456; // -1 dBFS, zero-lookahead peak ceiling.
        for (int offset = 0; offset < pcm.Length; offset += channels * 2)
        {
            double left = Sample(pcm, offset) * preGain, right = channels == 2 ? Sample(pcm, offset + 2) * preGain : left;
            for (int filter = 0; filter < 11; filter++)
            {
                left = filters[0, filter].Run(left);
                if (channels == 2) right = filters[1, filter].Run(right);
            }
            if (channels == 1) right = left;
            if (channels == 2)
            {
                double mid = (left + right) * .5, side = (left - right) * .5 * width;
                left = (mid + side) * leftBalance; right = (mid - side) * rightBalance;
            }
            double peak = Math.Max(Math.Abs(left), Math.Abs(right));
            envelope = Smooth(envelope, peak, EnvelopeAttack, EnvelopeRelease);
            power += (((left * left + right * right) * .5) - power) * PowerRate;
            if (selected.GateEnabled)
            {
                if (envelope >= threshold) gateOpen = true;
                else if (envelope < threshold * .5) gateOpen = false;
            }
            else gateOpen = true;
            gateGain = Smooth(gateGain, gateOpen ? 1 : 0, EnvelopeAttack, EnvelopeRelease);
            double desiredAgc = 1;
            if (selected.AgcEnabled && power > 1e-8 && gateOpen)
                desiredAgc = Math.Clamp(Math.Pow(10, selected.AgcTargetDb / 20) / Math.Sqrt(power), .25, 4);
            agcGain = Smooth(agcGain, desiredAgc, AgcRise, AgcFall);
            if (!selected.AgcEnabled) agcGain = 1;
            double desiredCompression = 1;
            if (selected.CompressorEnabled && envelope * agcGain > 0)
            {
                double above = 20 * Math.Log10(envelope * agcGain) - selected.CompressorThresholdDb;
                if (above > 0) desiredCompression = Math.Pow(10, -above * (1 - 1 / selected.CompressorRatio) / 20);
            }
            // Gain reduction attacks quickly and releases slowly; both channels
            // share one detector so their stereo image does not wander.
            compressionGain = Smooth(compressionGain, desiredCompression,
                CompressorRise, CompressorFall);
            if (!selected.CompressorEnabled) compressionGain = 1;
            double gain = gateGain * agcGain * compressionGain;
            left *= gain; right *= gain;
            if (selected.LimiterEnabled)
            {
                double maximum = Math.Max(Math.Abs(left), Math.Abs(right));
                if (maximum > ceiling) { double reduction = ceiling / maximum; left *= reduction; right *= reduction; }
            }
            Write(output, offset, left);
            if (channels == 2) Write(output, offset + 2, right);
        }
        Measure(output);
        return output;
    }
    private static double Smooth(double previous, double target, double rising, double falling)
        => target + (previous - target) * (target > previous ? rising : falling);
    private static double Sample(byte[] pcm, int offset) => BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset, 2)) / 32768.0;
    private void Write(byte[] data, int offset, double value)
    {
        if (!double.IsFinite(value)) value = 0;
        if (value > 32767.0 / 32768 || value < -1) clipped++;
        int quantized = (int)Math.Round(Math.Clamp(value, -1, 32767.0 / 32768) * 32768, MidpointRounding.AwayFromZero);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(offset, 2), (short)quantized);
    }
    private void Measure(byte[] pcm)
    {
        double peak = 0, sum = 0;
        for (int i = 0; i < pcm.Length; i += 2) { double sample = Sample(pcm, i); peak = Math.Max(peak, Math.Abs(sample)); sum += sample * sample; }
        double rms = pcm.Length == 0 ? 0 : Math.Sqrt(sum / (pcm.Length / 2));
        Volatile.Write(ref meter, new(Db(peak), Db(rms), clipped));
    }
    private static double Db(double value) => value < .0000158489319246 ? -96 : 20 * Math.Log10(value);
    private void Configure(DspSettings next)
    {
        current = next;
        for (int channel = 0; channel < channels; channel++)
        {
            filters[channel, 0] = next.HighPassHz > 0 ? Filter.HighPass(next.HighPassHz) : Filter.Identity();
            for (int band = 0; band < 10; band++)
                filters[channel, band + 1] = next.Band(band) == 0 ? Filter.Identity() : Filter.Peak(Frequencies[band], next.Band(band));
        }
        envelope = power = 0; gateGain = compressionGain = agcGain = 1; gateOpen = true;
    }
    // RBJ biquads, direct form II transposed. Each channel has independent
    // delay state; coefficients are replaced only at a settings boundary.
    private struct Filter(double b0, double b1, double b2, double a1, double a2)
    {
        private double z1, z2;
        public double Run(double input)
        {
            double output = input * b0 + z1;
            z1 = input * b1 - output * a1 + z2; z2 = input * b2 - output * a2;
            if (Math.Abs(z1) < 1e-20) z1 = 0;
            if (Math.Abs(z2) < 1e-20) z2 = 0;
            return output;
        }
        public static Filter Identity() => new(1, 0, 0, 0, 0);
        public static Filter HighPass(double hz)
        {
            double w = 2 * Math.PI * hz / 48000, c = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
            return new((1 + c) / (2 * a0), -(1 + c) / a0, (1 + c) / (2 * a0), -2 * c / a0, (1 - alpha) / a0);
        }
        public static Filter Peak(double hz, double db)
        {
            double a = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / 48000, c = Math.Cos(w), alpha = Math.Sin(w) / (2 * Math.Sqrt(2)), a0 = 1 + alpha / a;
            return new((1 + alpha * a) / a0, -2 * c / a0, (1 - alpha * a) / a0, -2 * c / a0, (1 - alpha / a) / a0);
        }
    }
}
