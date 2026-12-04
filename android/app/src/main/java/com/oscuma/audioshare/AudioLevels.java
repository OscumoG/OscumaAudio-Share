package com.oscuma.audioshare;

/** Live levels only. This object never enables an audio direction or owns a device. */
final class AudioLevels {
    static final int DEFAULT_PERCENT = 100;
    static final int MAX_MICROPHONE_PERCENT = 200;
    static final int MAX_PLAYBACK_PERCENT = 100;

    static final class Snapshot {
        final int microphonePercent;
        final int playbackPercent;

        private Snapshot(int microphonePercent, int playbackPercent) {
            this.microphonePercent = microphonePercent;
            this.playbackPercent = playbackPercent;
        }
    }

    // Audio workers read one immutable snapshot; UI updates never take an audio lock.
    private volatile Snapshot current = new Snapshot(DEFAULT_PERCENT, DEFAULT_PERCENT);

    Snapshot snapshot() { return current; }

    void set(int microphonePercent, int playbackPercent) {
        requirePercent(microphonePercent, MAX_MICROPHONE_PERCENT);
        requirePercent(playbackPercent, MAX_PLAYBACK_PERCENT);
        current = new Snapshot(microphonePercent, playbackPercent);
    }

    /** Bad types or out-of-range persisted values fall back independently to 100%. */
    static AudioLevels fromSaved(Object microphonePercent, Object playbackPercent) {
        AudioLevels levels = new AudioLevels();
        levels.set(savedPercent(microphonePercent, MAX_MICROPHONE_PERCENT),
                savedPercent(playbackPercent, MAX_PLAYBACK_PERCENT));
        return levels;
    }

    static void requirePercent(int value, int maximum) {
        if (value < 0 || value > maximum) throw new IllegalArgumentException("Nivel de audio fuera de rango");
    }

    private static int savedPercent(Object value, int maximum) {
        if (!(value instanceof Integer)) return DEFAULT_PERCENT;
        int percent = (Integer) value;
        return percent < 0 || percent > maximum ? DEFAULT_PERCENT : percent;
    }
}
