namespace OscumaAudioShare;

// Immutable snapshots shared by the UI and an audio worker. Arrays are copied
// on both sides of the public property; callers cannot mutate a running chain.
internal sealed record DspSettings
{
    private readonly double[] eq = new double[10];
    public bool Enabled { get; init; }
    public double GainDb { get; init; }
    public double[] Eq { get => (double[])eq.Clone(); init => eq = value == null ? throw new ArgumentNullException(nameof(Eq)) : (double[])value.Clone(); }
    public double HighPassHz { get; init; }
    public bool GateEnabled { get; init; }
    public double GateDb { get; init; } = -50;
    public bool CompressorEnabled { get; init; }
    public double CompressorThresholdDb { get; init; } = -18;
    public double CompressorRatio { get; init; } = 3;
    public bool LimiterEnabled { get; init; }
    public bool AgcEnabled { get; init; }
    public double AgcTargetDb { get; init; } = -18;
    public double Balance { get; init; }
    public double Width { get; init; } = 100;
    internal double Band(int index) => eq[index];

    public DspSettings Validate()
    {
        Check(GainDb, -24, 24, nameof(GainDb));
        if (eq.Length != 10) throw new ArgumentException("El ecualizador requiere diez bandas.", nameof(Eq));
        foreach (double value in eq) Check(value, -12, 12, nameof(Eq));
        Check(HighPassHz, 0, 300, nameof(HighPassHz));
        Check(GateDb, -90, 0, nameof(GateDb));
        Check(CompressorThresholdDb, -60, 0, nameof(CompressorThresholdDb));
        Check(CompressorRatio, 1, 12, nameof(CompressorRatio));
        Check(AgcTargetDb, -30, -3, nameof(AgcTargetDb));
        Check(Balance, -100, 100, nameof(Balance));
        Check(Width, 0, 200, nameof(Width));
        return this;
    }
    private static void Check(double value, double min, double max, string name)
    {
        if (!double.IsFinite(value) || value < min || value > max)
            throw new ArgumentOutOfRangeException(name, $"Valor fuera del intervalo {min}…{max}.");
    }
}

internal sealed class AudioProcessingOptions
{
    private DspSettings mic = new(), desktop = new();
    public DspSettings Mic { get => Volatile.Read(ref mic); set => Volatile.Write(ref mic, value.Validate()); }
    public DspSettings Desktop { get => Volatile.Read(ref desktop); set => Volatile.Write(ref desktop, value.Validate()); }
}
