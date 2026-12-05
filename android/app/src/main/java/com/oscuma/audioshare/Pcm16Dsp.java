package com.oscuma.audioshare;

import java.util.function.Supplier;

/** Source-owned 48 kHz PCM16 DSP. Persistent state, independent stereo filters,
 * linked dynamics, no look-ahead or additional queue. Mirrors Windows chain. */
final class Pcm16Dsp {
    private static final double[] FREQUENCIES = {31,63,125,250,500,1000,2000,4000,8000,16000};
    private static final double ATTACK = Math.exp(-1.0 / (48000 * .003)), RELEASE = Math.exp(-1.0 / (48000 * .080));
    private static final double POWER_RATE = 1 - Math.exp(-1.0 / 2400), AGC_RISE = Math.exp(-1.0 / 24000), AGC_FALL = Math.exp(-1.0 / 960), COMP_RISE = Math.exp(-1.0 / 4800), COMP_FALL = Math.exp(-1.0 / 240);
    private final int channels;
    private final Supplier<DspSettings> settings;
    private final Filter[][] filters;
    private DspSettings current;
    private volatile DspMeterSnapshot meter = new DspMeterSnapshot(-96, -96, 0);
    private long clipped;
    private double envelope, gateGain = 1, compressionGain = 1, agcGain = 1, power;
    private boolean gateOpen = true;
    Pcm16Dsp(int channels, Supplier<DspSettings> settings) {
        if (channels < 1 || channels > 2 || settings == null) throw new IllegalArgumentException("DSP inválido");
        this.channels = channels; this.settings = settings; filters = new Filter[channels][11];
    }
    DspMeterSnapshot snapshot() { return meter; }
    byte[] process(byte[] pcm) {
        if (pcm == null || pcm.length % (channels * 2) != 0) throw new IllegalArgumentException("PCM16 incompleto");
        DspSettings selected = settings.get();
        if (selected != current) configure(selected);
        if (!selected.enabled) { measure(pcm); return pcm; }
        byte[] output = new byte[pcm.length];
        double preGain = Math.pow(10, selected.gainDb / 20), threshold = Math.pow(10, selected.gateDb / 20);
        double leftBalance = selected.balance > 0 ? 1 - selected.balance / 100 : 1;
        double rightBalance = selected.balance < 0 ? 1 + selected.balance / 100 : 1;
        double width = selected.width / 100, ceiling = .8912509381337456;
        for (int offset = 0; offset < pcm.length; offset += channels * 2) {
            double left = sample(pcm, offset) * preGain, right = channels == 2 ? sample(pcm, offset + 2) * preGain : left;
            for (int filter = 0; filter < 11; filter++) {
                left = filters[0][filter].run(left);
                if (channels == 2) right = filters[1][filter].run(right);
            }
            if (channels == 1) right = left;
            if (channels == 2) {
                double mid = (left + right) * .5, side = (left - right) * .5 * width;
                left = (mid + side) * leftBalance; right = (mid - side) * rightBalance;
            }
            double peak = Math.max(Math.abs(left), Math.abs(right));
            envelope = smooth(envelope, peak, ATTACK, RELEASE);
            power += (((left * left + right * right) * .5) - power) * POWER_RATE;
            if (selected.gateEnabled) {
                if (envelope >= threshold) gateOpen = true;
                else if (envelope < threshold * .5) gateOpen = false;
            } else gateOpen = true;
            gateGain = smooth(gateGain, gateOpen ? 1 : 0, ATTACK, RELEASE);
            double desiredAgc = 1;
            if (selected.agcEnabled && power > 1e-8 && gateOpen)
                desiredAgc = clamp(Math.pow(10, selected.agcTargetDb / 20) / Math.sqrt(power), .25, 4);
            agcGain = smooth(agcGain, desiredAgc, AGC_RISE, AGC_FALL);
            if (!selected.agcEnabled) agcGain = 1;
            double desiredCompression = 1;
            if (selected.compressorEnabled && envelope * agcGain > 0) {
                double above = 20 * Math.log10(envelope * agcGain) - selected.compressorThresholdDb;
                if (above > 0) desiredCompression = Math.pow(10, -above * (1 - 1 / selected.compressorRatio) / 20);
            }
            compressionGain = smooth(compressionGain, desiredCompression, COMP_RISE, COMP_FALL);
            if (!selected.compressorEnabled) compressionGain = 1;
            double gain = gateGain * agcGain * compressionGain;
            left *= gain; right *= gain;
            if (selected.limiterEnabled) {
                double maximum = Math.max(Math.abs(left), Math.abs(right));
                if (maximum > ceiling) { double reduction = ceiling / maximum; left *= reduction; right *= reduction; }
            }
            write(output, offset, left);
            if (channels == 2) write(output, offset + 2, right);
        }
        measure(output); return output;
    }
    private static double smooth(double previous, double target, double rising, double falling) {
        return target + (previous - target) * (target > previous ? rising : falling);
    }
    private static double clamp(double value, double minimum, double maximum) { return Math.max(minimum, Math.min(maximum, value)); }
    private static double sample(byte[] pcm, int offset) { return (short) ((pcm[offset] & 255) | (pcm[offset + 1] << 8)) / 32768.0; }
    private void write(byte[] data, int offset, double value) {
        if (Double.isNaN(value) || Double.isInfinite(value)) value = 0;
        if (value > 32767.0 / 32768 || value < -1) clipped++;
        double scaled = clamp(value, -1, 32767.0 / 32768) * 32768;
        int quantized = scaled >= 0 ? (int) Math.floor(scaled + .5) : (int) Math.ceil(scaled - .5);
        data[offset] = (byte) quantized; data[offset + 1] = (byte) (quantized >> 8);
    }
    private void measure(byte[] pcm) {
        double peak = 0, sum = 0;
        for (int i = 0; i < pcm.length; i += 2) { double value = sample(pcm, i); peak = Math.max(peak, Math.abs(value)); sum += value * value; }
        double rms = pcm.length == 0 ? 0 : Math.sqrt(sum / (pcm.length / 2));
        meter = new DspMeterSnapshot(db(peak), db(rms), clipped);
    }
    private static double db(double value) { return value < .0000158489319246 ? -96 : 20 * Math.log10(value); }
    private void configure(DspSettings next) {
        if (next == null) throw new IllegalArgumentException("Ajustes DSP ausentes");
        current = next;
        for (int channel = 0; channel < channels; channel++) {
            filters[channel][0] = next.highPassHz > 0 ? Filter.highPass(next.highPassHz) : Filter.identity();
            for (int band = 0; band < 10; band++)
                filters[channel][band + 1] = next.band(band) == 0 ? Filter.identity() : Filter.peak(FREQUENCIES[band], next.band(band));
        }
        envelope = power = 0; gateGain = compressionGain = agcGain = 1; gateOpen = true;
    }
    private static final class Filter {
        final double b0,b1,b2,a1,a2;
        double z1,z2;
        Filter(double b0,double b1,double b2,double a1,double a2) { this.b0=b0;this.b1=b1;this.b2=b2;this.a1=a1;this.a2=a2; }
        double run(double input) {
            double output = input * b0 + z1;
            z1 = input * b1 - output * a1 + z2; z2 = input * b2 - output * a2;
            if (Math.abs(z1) < 1e-20) z1 = 0;
            if (Math.abs(z2) < 1e-20) z2 = 0;
            return output;
        }
        static Filter identity() { return new Filter(1,0,0,0,0); }
        static Filter highPass(double hz) {
            double w = 2 * Math.PI * hz / 48000, c = Math.cos(w), alpha = Math.sin(w) / Math.sqrt(2), a0 = 1 + alpha;
            return new Filter((1+c)/(2*a0),-(1+c)/a0,(1+c)/(2*a0),-2*c/a0,(1-alpha)/a0);
        }
        static Filter peak(double hz, double db) {
            double a = Math.pow(10,db/40), w = 2*Math.PI*hz/48000, c = Math.cos(w), alpha = Math.sin(w)/(2*Math.sqrt(2)), a0 = 1+alpha/a;
            return new Filter((1+alpha*a)/a0,-2*c/a0,(1-alpha*a)/a0,-2*c/a0,(1-alpha/a)/a0);
        }
    }
}
