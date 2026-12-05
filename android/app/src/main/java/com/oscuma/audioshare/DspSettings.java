package com.oscuma.audioshare;

import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.HashSet;
import java.util.Arrays;

/** Immutable per-source DSP snapshot. EQ storage is never exposed mutably. */
final class DspSettings {
    final boolean enabled, gateEnabled, compressorEnabled, limiterEnabled, agcEnabled;
    final double gainDb, highPassHz, gateDb, compressorThresholdDb, compressorRatio, agcTargetDb, balance, width;
    private final double[] equalizer;
    DspSettings(Builder value) {
        enabled = value.enabled; gainDb = check(value.gainDb, -24, 24, "gainDb");
        if (value.eq == null || value.eq.length != 10) throw new IllegalArgumentException("El ecualizador requiere diez bandas");
        equalizer = value.eq.clone();
        for (double band : equalizer) check(band, -12, 12, "eq");
        highPassHz = check(value.highPassHz, 0, 300, "highPassHz");
        gateEnabled = value.gateEnabled; gateDb = check(value.gateDb, -90, 0, "gateDb");
        compressorEnabled = value.compressorEnabled;
        compressorThresholdDb = check(value.compressorThresholdDb, -60, 0, "compressorThresholdDb");
        compressorRatio = check(value.compressorRatio, 1, 12, "compressorRatio");
        limiterEnabled = value.limiterEnabled; agcEnabled = value.agcEnabled;
        agcTargetDb = check(value.agcTargetDb, -30, -3, "agcTargetDb");
        balance = check(value.balance, -100, 100, "balance");
        width = check(value.width, 0, 200, "width");
    }
    static DspSettings defaults() { return new Builder().build(); }
    double[] eq() { return equalizer.clone(); }
    double band(int index) { return equalizer[index]; }
    private static double check(double value, double min, double max, String name) {
        if (Double.isNaN(value) || Double.isInfinite(value) || value < min || value > max)
            throw new IllegalArgumentException(name + " fuera de intervalo");
        return value;
    }
    static final class Builder {
        boolean enabled, gateEnabled, compressorEnabled, limiterEnabled, agcEnabled;
        double gainDb, highPassHz, gateDb = -50, compressorThresholdDb = -18, compressorRatio = 3, agcTargetDb = -18, balance, width = 100;
        double[] eq = new double[10];
        Builder() { }
        Builder(DspSettings old) {
            enabled = old.enabled; gainDb = old.gainDb; eq = old.eq(); highPassHz = old.highPassHz;
            gateEnabled = old.gateEnabled; gateDb = old.gateDb; compressorEnabled = old.compressorEnabled;
            compressorThresholdDb = old.compressorThresholdDb; compressorRatio = old.compressorRatio;
            limiterEnabled = old.limiterEnabled; agcEnabled = old.agcEnabled; agcTargetDb = old.agcTargetDb;
            balance = old.balance; width = old.width;
        }
        DspSettings build() { return new DspSettings(this); }
    }
    static DspSettings fromMap(Map<String, ?> map) {
        if (map == null) throw new IllegalArgumentException("Ajustes DSP ausentes");
        Set<String> allowed = new HashSet<>(Arrays.asList("enabled", "gainDb", "eq", "highPassHz", "gateEnabled", "gateDb",
                "compressorEnabled", "compressorThresholdDb", "compressorRatio", "limiterEnabled",
                "agcEnabled", "agcTargetDb", "balance", "width"));
        for (String key : map.keySet()) if (!allowed.contains(key)) throw new IllegalArgumentException("Ajuste DSP desconocido: " + key);
        Builder b = new Builder();
        b.enabled = bool(map, "enabled", b.enabled); b.gainDb = number(map, "gainDb", b.gainDb);
        b.highPassHz = number(map, "highPassHz", b.highPassHz); b.gateEnabled = bool(map, "gateEnabled", b.gateEnabled);
        b.gateDb = number(map, "gateDb", b.gateDb); b.compressorEnabled = bool(map, "compressorEnabled", b.compressorEnabled);
        b.compressorThresholdDb = number(map, "compressorThresholdDb", b.compressorThresholdDb);
        b.compressorRatio = number(map, "compressorRatio", b.compressorRatio);
        b.limiterEnabled = bool(map, "limiterEnabled", b.limiterEnabled); b.agcEnabled = bool(map, "agcEnabled", b.agcEnabled);
        b.agcTargetDb = number(map, "agcTargetDb", b.agcTargetDb); b.balance = number(map, "balance", b.balance); b.width = number(map, "width", b.width);
        if (map.containsKey("eq")) {
            Object eq = map.get("eq");
            if (eq instanceof double[]) b.eq = ((double[]) eq).clone();
            else if (eq instanceof List<?>) {
                List<?> bands = (List<?>) eq;
                if (bands.size() != 10) throw new IllegalArgumentException("El ecualizador requiere diez bandas");
                for (int i = 0; i < 10; i++) {
                    if (!(bands.get(i) instanceof Number)) throw new IllegalArgumentException("Banda EQ no numérica");
                    b.eq[i] = ((Number) bands.get(i)).doubleValue();
                }
            } else throw new IllegalArgumentException("Formato EQ inválido");
        }
        return b.build();
    }
    private static double number(Map<String, ?> map, String key, double fallback) {
        if (!map.containsKey(key)) return fallback;
        Object value = map.get(key);
        if (!(value instanceof Number)) throw new IllegalArgumentException(key + " debe ser numérico");
        return ((Number) value).doubleValue();
    }
    private static boolean bool(Map<String, ?> map, String key, boolean fallback) {
        if (!map.containsKey(key)) return fallback;
        Object value = map.get(key);
        if (!(value instanceof Boolean)) throw new IllegalArgumentException(key + " debe ser booleano");
        return (Boolean) value;
    }
}
