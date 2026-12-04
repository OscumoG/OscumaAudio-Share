using System.Buffers.Binary;
using System.Diagnostics;
using OscumaAudioShare;

internal static class DspTests
{
    public static void Run()
    {
        var random = new Random(12); byte[] input = new byte[4096]; random.NextBytes(input);
        var bypass = new Pcm16Dsp(2, () => new DspSettings());
        Check.That(ReferenceEquals(input, bypass.Process(input)), "DSP bypass copied or changed PCM");
        var neutral = new DspSettings { Enabled = true };
        Check.That(new Pcm16Dsp(2, () => neutral).Process(input).SequenceEqual(input), "Neutral DSP not bit exact");
        double[] bands = new double[10];
        var safe = new DspSettings { Eq = bands }; bands[0] = 9; safe.Eq[0] = 8;
        Check.That(safe.Eq[0] == 0, "DSP EQ array mutable after snapshot");
        foreach (var invalid in new[] { new DspSettings { GainDb = double.NaN }, new DspSettings { Eq = [0] },
            new DspSettings { Width = 201 }, new DspSettings { GateDb = double.NegativeInfinity }, new DspSettings { CompressorRatio = 0 } })
        {
            bool rejected = false; try { invalid.Validate(); } catch (ArgumentException) { rejected = true; }
            Check.That(rejected, "Invalid DSP settings accepted");
        }
        byte[] pair = Pcm(1000, -1000);
        var gain = new DspSettings { Enabled = true, GainDb = 6.020599913279624 };
        Check.That(new Pcm16Dsp(1, () => gain).Process(pair).SequenceEqual(Pcm(2000, -2000)), "DSP gain scaling");
        var wide = new DspSettings { Enabled = true, Width = 0 };
        Check.That(new Pcm16Dsp(2, () => wide).Process(Pcm(1000, -1000)).All(x => x == 0), "Stereo width zero did not sum to mono");
        var pan = new DspSettings { Enabled = true, Balance = 100 };
        Check.That(new Pcm16Dsp(2, () => pan).Process(Pcm(2000, 3000)).SequenceEqual(Pcm(0, 3000)), "Stereo balance");
        var boost = new DspSettings { Enabled = true, GainDb = 24 };
        var clipper = new Pcm16Dsp(1, () => boost);
        Check.That(clipper.Process(Pcm(30000, -30000)).SequenceEqual(Pcm(short.MaxValue, short.MinValue)), "DSP clipping wrapped PCM");
        Check.That(clipper.Snapshot.ClippedSamples == 2, "Clipping counter incorrect");
        var limited = boost with { LimiterEnabled = true };
        byte[] limit = new Pcm16Dsp(1, () => limited).Process(Pcm(30000, -30000));
        Check.That(Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(limit)) <= 29206, "Limiter exceeded -1 dBFS");

        var hp = new DspSettings { Enabled = true, HighPassHz = 150 };
        double low = TailRms(new Pcm16Dsp(1, () => hp).Process(Tone(20, .2, 48000)));
        double high = TailRms(new Pcm16Dsp(1, () => hp).Process(Tone(1000, .2, 48000)));
        Check.That(low < high * .03 && high > .13, "High-pass does not reject low frequencies");
        bands = new double[10]; bands[5] = 6;
        var equalizer = new DspSettings { Enabled = true, Eq = bands };
        byte[] tone = Tone(1000, .1, 48000);
        double eqRms = TailRms(new Pcm16Dsp(1, () => equalizer).Process(tone));
        Check.That(eqRms > .135 && eqRms < .145, "1 kHz EQ gain differs from 6 dB");
        var stream = new Pcm16Dsp(1, () => equalizer);
        byte[] chunked = new byte[tone.Length];
        for (int offset = 0; offset < tone.Length; offset += 960)
            stream.Process(tone.AsSpan(offset, Math.Min(960, tone.Length - offset)).ToArray()).CopyTo(chunked, offset);
        Check.That(chunked.SequenceEqual(new Pcm16Dsp(1, () => equalizer).Process(tone)), "DSP filter history lost between packets");
        var gate = new DspSettings { Enabled = true, GateEnabled = true, GateDb = -40 };
        Check.That(TailRms(new Pcm16Dsp(1, () => gate).Process(Tone(1000, .0005, 48000))) < .00004, "Gate does not attenuate quiet input");
        var comp = new DspSettings { Enabled = true, CompressorEnabled = true, CompressorThresholdDb = -18, CompressorRatio = 4 };
        Check.That(TailRms(new Pcm16Dsp(1, () => comp).Process(Tone(1000, .8, 48000))) < .25, "Compressor fails to reduce loud audio");
        var agc = new DspSettings { Enabled = true, AgcEnabled = true, AgcTargetDb = -18 };
        double agcRms = TailRms(new Pcm16Dsp(1, () => agc).Process(Tone(1000, .02, 96000)));
        Check.That(agcRms > .04 && agcRms < .06, "AGC does not approach its bounded gain");

        var probe = new TelemetryProbe();
        Check.That(probe.ReceivePong(new byte[8]) == null, "Unsolicited pong became RTT");
        byte[]? ping = probe.NextPing(); Check.That(ping != null, "Probe did not send first request");
        Check.That(probe.ReceivePong(new byte[8]) == null, "Wrong pong token became RTT");
        Check.That(probe.ReceivePong(ping!) >= 0, "Matching pong missing RTT");
        Check.That(probe.ReceivePong(ping!) == null, "Duplicate pong changed RTT");
        StatisticsTimeBoundaries();
        Console.WriteLine("PASS DSP bypass, validation, gain, clipping, EQ/history, high-pass, gate, dynamics, stereo and telemetry nonce");
    }
    private static void StatisticsTimeBoundaries()
    {
        long second = Stopwatch.Frequency, now = -5 * second;
        var probe = new TelemetryProbe(() => now);
        byte[] first = probe.NextPing() ?? throw new Exception("Negative clock origin suppressed first probe");
        now += second / 8;
        Check.That(probe.ReceivePong(first) is double measured && Math.Abs(measured - 125) < .001,
            "Probe used an absolute clock instead of elapsed time");
        Check.That(probe.NextPing() == null, "Probe exceeded one request per second");
        now = 0;
        byte[] zero = probe.NextPing() ?? throw new Exception("Zero timestamp suppressed a request");
        now += second / 4;
        Check.That(probe.ReceivePong(zero) is double zeroMeasured && Math.Abs(zeroMeasured - 250) < .001,
            "Zero timestamp was confused with an absent pending request");
        now = second;
        byte[] expired = probe.NextPing()!;
        now += 3 * second;
        Check.That(probe.ReceivePong(expired) == null, "Late pong revived an expired request before writer polling");
        byte[] replacement = probe.NextPing() ?? throw new Exception("Timed-out probe could not be replaced");
        Check.That(probe.ReceivePong(expired) == null && probe.ReceivePong(replacement) == 0,
            "Stale pong consumed or altered the current request");

        now = -2 * second;
        var statistics = new SessionStatistics(() => now);
        byte[] microphone = Enumerable.Range(0, 960).SelectMany(_ => new byte[] { 0, 64 }).ToArray();
        statistics.Received(Protocol.Mic, microphone);
        now += second / 50; // 20 ms is exactly the duration of the preceding frame.
        statistics.Received(Protocol.Mic, microphone);
        Check.That(statistics.Snapshot(2, 0, 1).JitterMs == 0, "First arrival at a negative origin lost the interval");
        now += 3 * second / 100;
        statistics.Received(Protocol.Mic, microphone);
        Check.That(statistics.Snapshot(3, 7, 1).JitterMs is double jitter && Math.Abs(jitter - .625) < .00001,
            "Arrival jitter did not compare actual spacing with preceding PCM duration");
        statistics.Sent(Protocol.Desktop, Pcm(16384, 16384));
        now = -2 * second + second / 2;
        statistics.RoundTrip(125);
        var snapshot = statistics.Snapshot(3, 7, 3);
        Check.That(snapshot.RxBytes == 5775 && snapshot.TxBytes == 9 && snapshot.RxFrames == 3 && snapshot.TxFrames == 1 &&
            snapshot.RxBytesPerSecond == 11550 && snapshot.TxBytesPerSecond == 18 && snapshot.UptimeSeconds == .5,
            "Transport counters or rates included the absolute clock origin");
        Check.That(snapshot.QueuedFrames == 3 && snapshot.DroppedFrames == 7 && Math.Abs(snapshot.MicPeakDbfs + 6.0206) < .001,
            "Snapshot changed measured queue counters or PCM peak");
        now += second;
        var silent = statistics.Snapshot(0, 7, 3);
        Check.That(silent.MicPeakDbfs == -96 && silent.DesktopPeakDbfs == -96 && silent.JitterMs == null,
            "Old audio meters or jitter remained live without new samples");
        now += 2 * second;
        Check.That(statistics.Snapshot(0, 7, 0).RttMs == null,
            "RTT remained current after three seconds without a matching pong");
        Console.WriteLine("PASS measured transport rates, negative/zero clock origins, probe expiry and stale diagnostic decay");
    }
    private static byte[] Pcm(params short[] samples)
    {
        byte[] result = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(i * 2, 2), samples[i]);
        return result;
    }
    private static byte[] Tone(double frequency, double amplitude, int frames)
    {
        byte[] result = new byte[frames * 2];
        for (int i = 0; i < frames; i++) BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(i * 2, 2), (short)Math.Round(32767 * amplitude * Math.Sin(i * 2 * Math.PI * frequency / 48000)));
        return result;
    }
    private static double TailRms(byte[] pcm)
    {
        double sum = 0; int count = 0;
        for (int i = pcm.Length / 2; i < pcm.Length; i += 2)
        { double v = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2)) / 32768.0; sum += v * v; count++; }
        return Math.Sqrt(sum / count);
    }
}
