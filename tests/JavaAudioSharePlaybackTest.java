package com.oscuma.audioshare;

/** Exercises preferences, byte bounds and the exact optional-effect controller used by playback. */
public final class JavaAudioSharePlaybackTest {
    public static void main(String[] args) {
        optionsAndBufferBounds();
        effectLifecycle();
        unsupportedEffectAndRetry();
        partialEffectFailures();
        System.out.println("PASS Audio Share playback settings, bounded frame-aligned buffers, live effect changes and optional OEM failure isolation");
    }

    private static void optionsAndBufferBounds() {
        AudioSharePlaybackOptions options = new AudioSharePlaybackOptions();
        AudioSharePlaybackOptions.Snapshot initial = options.snapshot();
        check(initial.bufferScale == 2 && initial.loudnessGainMb == 0, "Initial playback settings unexpectedly amplify audio");
        options.set(10, 3000);
        check(initial.bufferScale == 2 && initial.loudnessGainMb == 0, "Published snapshot was mutated");
        for (int invalid : new int[]{0, -1, 11, Integer.MAX_VALUE})
            reject(() -> options.set(invalid, 0), "Invalid buffer multiplier accepted");
        for (int invalid : new int[]{-1, 1, 99, 3001, Integer.MAX_VALUE})
            reject(() -> options.set(1, invalid), "Invalid loudness accepted");
        check(options.snapshot().bufferScale == 10 && options.snapshot().loudnessGainMb == 3000,
                "Rejected update partially changed the live configuration");
        Object[] invalidScales = {null, "2", true, 2L, 2.0, -1, 0, 11};
        for (Object invalid : invalidScales) {
            AudioSharePlaybackOptions.Snapshot saved = AudioSharePlaybackOptions.fromSaved(invalid, 600).snapshot();
            check(saved.bufferScale == 2 && saved.loudnessGainMb == 600, "Bad buffer preference damaged valid loudness");
        }
        Object[] invalidGains = {null, "600", true, 600L, 600.0, -1, 42, 3001};
        for (Object invalid : invalidGains) {
            AudioSharePlaybackOptions.Snapshot saved = AudioSharePlaybackOptions.fromSaved(3, invalid).snapshot();
            check(saved.bufferScale == 3 && saved.loudnessGainMb == 0, "Bad loudness preference damaged valid buffer");
        }
        AudioSharePlaybackOptions.Snapshot saved = AudioSharePlaybackOptions.fromSaved(1, 3000).snapshot();
        check(saved.bufferScale == 1 && saved.loudnessGainMb == 3000, "Valid boundary preferences were not restored");

        check(AudioSharePlaybackOptions.bufferSizeInBytes(1920, 2) == 3840, "Upstream minimum-buffer multiplier changed");
        check(AudioSharePlaybackOptions.bufferSizeInBytes(5, 2) == 12, "PCM frame rounding truncated the requested buffer");
        check(AudioSharePlaybackOptions.bufferSizeInBytes(1, 1) == 4, "A partial stereo frame was accepted");
        check(AudioSharePlaybackOptions.bufferSizeInBytes(262144, 4) == AudioSharePlaybackOptions.MAX_BUFFER_BYTES,
                "Maximum supported buffer rejected");
        for (int invalid : new int[]{-6, -1, 0, Integer.MAX_VALUE})
            reject(() -> AudioSharePlaybackOptions.bufferSizeInBytes(invalid, 10), "Invalid or overflowed minimum accepted");
        reject(() -> AudioSharePlaybackOptions.bufferSizeInBytes(262145, 4), "Excessive aligned buffer accepted");
        reject(() -> AudioSharePlaybackOptions.bufferSizeInBytes(1920, 11), "Invalid multiplier reached native audio");
    }

    private static void effectLifecycle() {
        Factory factory = new Factory();
        AudioShareLoudness controller = new AudioShareLoudness(factory);
        controller.apply(0);
        check(factory.created == 0 && controller.state() == AudioShareLoudness.State.DISABLED,
                "Disabled loudness created a native effect");
        controller.apply(600);
        FakeEffect first = factory.last;
        check(factory.created == 1 && first.gain == 600 && first.enableCalls == 1 &&
                controller.state() == AudioShareLoudness.State.ACTIVE, "Initial effect not applied to the playback session");
        check(!controller.apply(600) && first.gainCalls == 1, "Same value repeated native operations per audio block");
        controller.apply(1200);
        check(factory.created == 1 && first.gain == 1200, "Live gain recreated the effect instead of updating it");
        controller.apply(0);
        check(first.closeCalls == 1 && controller.state() == AudioShareLoudness.State.DISABLED,
                "Turning off loudness did not release the effect");
        controller.apply(100);
        check(factory.created == 2 && factory.last != first, "Re-enabling reused a released effect");
        FakeEffect last = factory.last;
        controller.close(); controller.close();
        check(last.closeCalls == 1, "Closing playback released the optional effect more than once");
        boolean rejected = false;
        try { controller.apply(100); } catch (IllegalStateException expected) { rejected = true; }
        check(rejected, "A closed playback session recreated its audio effect");
    }

    private static void unsupportedEffectAndRetry() {
        int[] attempts = {0};
        FakeEffect recovered = new FakeEffect();
        AudioShareLoudness controller = new AudioShareLoudness(() -> {
            if (++attempts[0] == 1) throw new UnsupportedOperationException("OEM effect absent");
            return recovered;
        });
        controller.apply(800); // Must not propagate: the same worker still has to play PCM.
        check(controller.state() == AudioShareLoudness.State.UNAVAILABLE, "Unavailable effect claimed it was active");
        for (int i = 0; i < 1000; i++) check(!controller.apply(800), "Failed effect was retried on each PCM packet");
        check(attempts[0] == 1, "Unavailable OEM effect was repeatedly instantiated");
        controller.apply(0); controller.apply(800);
        check(attempts[0] == 2 && controller.state() == AudioShareLoudness.State.ACTIVE,
                "Explicit off/on did not retry an effect that may now be available");
        controller.close();
        check(recovered.closeCalls == 1, "Recovered effect leaked at playback close");
    }

    private static void partialEffectFailures() {
        FakeEffect rejectedGain = new FakeEffect(); rejectedGain.failGain = true;
        AudioShareLoudness gainFailure = new AudioShareLoudness(() -> rejectedGain);
        gainFailure.apply(100);
        check(rejectedGain.closeCalls == 1 && gainFailure.state() == AudioShareLoudness.State.UNAVAILABLE,
                "A failed gain update leaked its newly opened effect");
        gainFailure.close();
        check(rejectedGain.closeCalls == 1, "Failed partial open was released twice");

        FakeEffect rejectedEnable = new FakeEffect(); rejectedEnable.enableResult = false;
        AudioShareLoudness enableFailure = new AudioShareLoudness(() -> rejectedEnable);
        enableFailure.apply(100);
        check(rejectedEnable.closeCalls == 1 && enableFailure.state() == AudioShareLoudness.State.UNAVAILABLE,
                "An OEM enable rejection was ignored or leaked resources");
        enableFailure.close();

        AudioShareLoudness noEffect = new AudioShareLoudness(() -> null);
        noEffect.apply(100);
        check(noEffect.state() == AudioShareLoudness.State.UNAVAILABLE, "Null native effect escaped failure isolation");
        noEffect.close();

        FakeEffect rejectedClose = new FakeEffect(); rejectedClose.failClose = true;
        AudioShareLoudness closeFailure = new AudioShareLoudness(() -> rejectedClose);
        closeFailure.apply(100); closeFailure.apply(0);
        check(closeFailure.state() == AudioShareLoudness.State.UNAVAILABLE,
                "A failed effect shutdown was falsely reported as disabled");
        closeFailure.close(); // Release failure must not stop native AudioTrack cleanup.
    }

    private static final class Factory implements AudioShareLoudness.Factory {
        int created;
        FakeEffect last;
        @Override public AudioShareLoudness.Effect create() { created++; return last = new FakeEffect(); }
    }
    private static final class FakeEffect implements AudioShareLoudness.Effect {
        int gain, gainCalls, enableCalls, closeCalls;
        boolean failGain, failClose, enableResult = true;
        @Override public void setGain(int gain) {
            gainCalls++;
            if (failGain) throw new IllegalArgumentException("OEM rejected gain");
            this.gain = gain;
        }
        @Override public boolean enable() { enableCalls++; return enableResult; }
        @Override public void close() {
            closeCalls++;
            if (failClose) throw new IllegalStateException("OEM release failure");
        }
    }
    private static void reject(Runnable action, String message) {
        try { action.run(); } catch (IllegalArgumentException expected) { return; }
        throw new AssertionError(message);
    }
    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
