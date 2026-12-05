/*
 * Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 * Modified for OscumaAudio Share: Java port of Audio Share's buffer-scale and
 * loudness settings from AudioScreen.kt, AudioPlayer.kt and values.xml at
 * mkckr0/audio-share commit 342751fe675367483170b002ec6054e243966dc0.
 * Added immutable snapshots, validation, frame alignment and a bounded buffer.
 * The default buffer multiplier is 2 here (upstream uses 1).
 */
package com.oscuma.audioshare;

/** Playback preferences only: these values never authorize or start audio. */
final class AudioSharePlaybackOptions {
    static final int MIN_BUFFER_SCALE = 1, MAX_BUFFER_SCALE = 10, DEFAULT_BUFFER_SCALE = 2;
    static final int MAX_LOUDNESS_MB = 3000, LOUDNESS_STEP_MB = 100, DEFAULT_LOUDNESS_MB = 0;
    static final int FRAME_BYTES = 4; // OAS1 desktop: stereo PCM16.
    static final int MAX_BUFFER_BYTES = 1024 * 1024;

    static final class Snapshot {
        final int bufferScale, loudnessGainMb;
        private Snapshot(int bufferScale, int loudnessGainMb) {
            this.bufferScale = bufferScale;
            this.loudnessGainMb = loudnessGainMb;
        }
    }

    private volatile Snapshot current = new Snapshot(DEFAULT_BUFFER_SCALE, DEFAULT_LOUDNESS_MB);

    Snapshot snapshot() { return current; }

    void set(int bufferScale, int loudnessGainMb) {
        requireBufferScale(bufferScale);
        requireLoudness(loudnessGainMb);
        current = new Snapshot(bufferScale, loudnessGainMb);
    }

    static AudioSharePlaybackOptions fromSaved(Object bufferScale, Object loudnessGainMb) {
        int scale = DEFAULT_BUFFER_SCALE, gain = DEFAULT_LOUDNESS_MB;
        if (bufferScale instanceof Integer) {
            int value = (Integer) bufferScale;
            if (value >= MIN_BUFFER_SCALE && value <= MAX_BUFFER_SCALE) scale = value;
        }
        if (loudnessGainMb instanceof Integer) {
            int value = (Integer) loudnessGainMb;
            if (validLoudness(value)) gain = value;
        }
        AudioSharePlaybackOptions result = new AudioSharePlaybackOptions();
        result.set(scale, gain);
        return result;
    }

    /** Port of minBufferSize * bufferScale, with overflow and PCM frame guards. */
    static int bufferSizeInBytes(int minimumBytes, int bufferScale) {
        requireBufferScale(bufferScale);
        if (minimumBytes <= 0) throw new IllegalArgumentException("El teléfono no admite la salida PCM solicitada");
        long scaled = (long) minimumBytes * bufferScale;
        long aligned = ((scaled + FRAME_BYTES - 1) / FRAME_BYTES) * FRAME_BYTES;
        if (aligned > MAX_BUFFER_BYTES)
            throw new IllegalArgumentException("El tamaño de búfer anunciado por el teléfono es excesivo");
        return (int) aligned;
    }

    static void requireLoudness(int value) {
        if (!validLoudness(value)) throw new IllegalArgumentException("Realce de audio fuera de rango");
    }

    private static boolean validLoudness(int value) {
        return value >= 0 && value <= MAX_LOUDNESS_MB && value % LOUDNESS_STEP_MB == 0;
    }

    private static void requireBufferScale(int value) {
        if (value < MIN_BUFFER_SCALE || value > MAX_BUFFER_SCALE)
            throw new IllegalArgumentException("Multiplicador de búfer fuera de rango");
    }
}
