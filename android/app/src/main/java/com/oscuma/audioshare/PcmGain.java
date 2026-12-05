package com.oscuma.audioshare;

import java.util.Objects;

/** Integer PCM16 gain with saturation, preserving sample order and unread buffer data. */
final class PcmGain {
    private PcmGain() { }

    static void apply(short[] samples, int offset, int count, int percent) {
        Objects.requireNonNull(samples, "samples");
        AudioLevels.requirePercent(percent, AudioLevels.MAX_MICROPHONE_PERCENT);
        if (offset < 0 || count < 0 || offset > samples.length - count)
            throw new IndexOutOfBoundsException("Rango PCM fuera del búfer");
        if (percent == AudioLevels.DEFAULT_PERCENT) return;
        for (int i = offset, end = offset + count; i < end; i++) {
            // PCM16 * 200 fits in int. Division truncates toward zero; gain never wraps.
            int amplified = samples[i] * percent / 100;
            samples[i] = (short) Math.max(Short.MIN_VALUE, Math.min(Short.MAX_VALUE, amplified));
        }
    }
}
