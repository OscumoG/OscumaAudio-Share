package com.oscuma.audioshare;

import java.util.Arrays;
import java.util.concurrent.atomic.AtomicReference;

/** Exercises the production level model and PCM16 processing without Android devices. */
public final class JavaAudioLevelsTest {
    public static void main(String[] args) throws Exception {
        levelsAndPersistence();
        pcmSamples();
        atomicSnapshots();
        System.out.println("PASS Android live levels, persisted-value validation and PCM16 saturation");
    }

    private static void levelsAndPersistence() {
        AudioLevels levels = new AudioLevels();
        check(levels.snapshot().microphonePercent == 100 && levels.snapshot().playbackPercent == 100,
                "New controls must preserve original audio levels");
        AudioLevels.Snapshot before = levels.snapshot();
        levels.set(175, 30);
        check(before.microphonePercent == 100 && before.playbackPercent == 100,
                "Audio worker snapshot changed after a UI update");
        check(levels.snapshot().microphonePercent == 175 && levels.snapshot().playbackPercent == 30,
                "Directions cannot be adjusted independently");
        for (int invalid : new int[]{-1, 201, Integer.MIN_VALUE, Integer.MAX_VALUE})
            reject(IllegalArgumentException.class, () -> levels.set(invalid, 70), "Invalid microphone gain accepted");
        for (int invalid : new int[]{-1, 101, Integer.MIN_VALUE, Integer.MAX_VALUE})
            reject(IllegalArgumentException.class, () -> levels.set(50, invalid), "Invalid playback volume accepted");
        check(levels.snapshot().microphonePercent == 175 && levels.snapshot().playbackPercent == 30,
                "Rejected update partially changed live levels");
        AudioLevels restored = AudioLevels.fromSaved(200, 0);
        check(restored.snapshot().microphonePercent == 200 && restored.snapshot().playbackPercent == 0,
                "Valid saved endpoints were not restored");
        for (Object bad : new Object[]{null, "50", 50L, 50f, -1, 201}) {
            AudioLevels.Snapshot values = AudioLevels.fromSaved(bad, 25).snapshot();
            check(values.microphonePercent == 100 && values.playbackPercent == 25,
                    "Corrupt microphone preference damaged valid playback preference");
        }
        for (Object bad : new Object[]{null, "50", 50L, 50f, -1, 101}) {
            AudioLevels.Snapshot values = AudioLevels.fromSaved(125, bad).snapshot();
            check(values.microphonePercent == 125 && values.playbackPercent == 100,
                    "Corrupt playback preference damaged valid microphone preference");
        }
        levels.set(0, 0);
        check(levels.snapshot().microphonePercent == 0 && levels.snapshot().playbackPercent == 0,
                "A silent level is a valid setting");
        levels.set(100, 100);
        check(levels.snapshot().microphonePercent == 100 && levels.snapshot().playbackPercent == 100,
                "Reset did not restore original levels");
    }

    private static void pcmSamples() {
        // Unity must preserve every possible PCM16 code word bit for bit.
        short[] domain = new short[65536];
        for (int i = 0; i < domain.length; i++) domain[i] = (short) i;
        short[] original = domain.clone();
        PcmGain.apply(domain, 0, domain.length, 100);
        check(Arrays.equals(domain, original), "100% changed PCM data");

        short[] peaks = {32767, -32768, 16383, 16384, -16384, -16385, 1, -1, 0};
        PcmGain.apply(peaks, 0, peaks.length, 200);
        check(Arrays.equals(peaks, new short[]{32767, -32768, 32766, 32767, -32768, -32768, 2, -2, 0}),
                "Amplified PCM wrapped instead of saturating at the signed limits");
        short[] half = {32000, -32000, 3, -3, 32767, -32768};
        PcmGain.apply(half, 0, half.length, 50);
        check(Arrays.equals(half, new short[]{16000, -16000, 1, -1, 16383, -16384}),
                "Attenuation changed sign or sample order");
        short[] quarter = {8000, -8000, 26000, -28000};
        PcmGain.apply(quarter, 0, quarter.length, 125);
        check(Arrays.equals(quarter, new short[]{10000, -10000, 32500, -32768}),
                "Fractional gain or clipping is incorrect");

        // AudioRecord can return only a prefix of its reusable buffer. Never touch
        // its unread tail, nor an adjacent channel/frame outside a selected region.
        short[] partial = {111, 1000, -2000, 222, 333};
        PcmGain.apply(partial, 1, 2, 200);
        check(Arrays.equals(partial, new short[]{111, 2000, -4000, 222, 333}), "Gain modified unread samples");
        PcmGain.apply(partial, 1, 2, 0);
        check(Arrays.equals(partial, new short[]{111, 0, 0, 222, 333}), "0% did not silence only the recorded region");
        PcmGain.apply(partial, partial.length, 0, 200);
        check(partial[4] == 333, "Empty read modified PCM");

        reject(NullPointerException.class, () -> PcmGain.apply(null, 0, 0, 100), "Null PCM accepted");
        reject(IndexOutOfBoundsException.class, () -> PcmGain.apply(partial, -1, 1, 100), "Negative offset accepted");
        reject(IndexOutOfBoundsException.class, () -> PcmGain.apply(partial, 0, -1, 100), "Negative count accepted");
        reject(IndexOutOfBoundsException.class, () -> PcmGain.apply(partial, 3, 3, 100), "Out-of-buffer range accepted");
        reject(IndexOutOfBoundsException.class, () -> PcmGain.apply(partial, Integer.MAX_VALUE, 1, 100), "Offset overflow accepted");
        reject(IndexOutOfBoundsException.class, () -> PcmGain.apply(partial, 1, Integer.MAX_VALUE, 100), "Count overflow accepted");
        reject(IllegalArgumentException.class, () -> PcmGain.apply(partial, 0, 1, 201), "Excessive gain accepted");
        reject(IllegalArgumentException.class, () -> PcmGain.apply(partial, 0, 1, -1), "Negative gain accepted");
    }

    private static void atomicSnapshots() throws Exception {
        AudioLevels levels = new AudioLevels();
        AtomicReference<Throwable> failure = new AtomicReference<>();
        Thread audioWorker = new Thread(() -> {
            try {
                for (int i = 0; i < 100000; i++) {
                    AudioLevels.Snapshot snapshot = levels.snapshot();
                    boolean initial = snapshot.microphonePercent == 100 && snapshot.playbackPercent == 100;
                    boolean quiet = snapshot.microphonePercent == 50 && snapshot.playbackPercent == 25;
                    boolean loud = snapshot.microphonePercent == 200 && snapshot.playbackPercent == 0;
                    check(initial || quiet || loud, "Audio worker observed a partially updated level pair");
                }
            } catch (Throwable error) { failure.set(error); }
        }, "synthetic-level-reader");
        audioWorker.start();
        for (int i = 0; i < 10000; i++) { levels.set(50, 25); levels.set(200, 0); }
        audioWorker.join(3000);
        check(!audioWorker.isAlive(), "Live level reader was blocked by UI edits");
        if (failure.get() != null) throw new AssertionError("Live level update failed", failure.get());
    }

    private static void reject(Class<? extends Throwable> type, Runnable action, String message) {
        try { action.run(); }
        catch (Throwable error) { if (type.isInstance(error)) return; throw error; }
        throw new AssertionError(message);
    }
    private static void check(boolean condition, String message) { if (!condition) throw new AssertionError(message); }
}
