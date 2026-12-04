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
 * Modified for OscumaAudio Share: adapts LoudnessEnhancer creation, target gain,
 * enable and release from AudioPlayer.kt in mkckr0/audio-share at commit
 * 342751fe675367483170b002ec6054e243966dc0. Adds live updates, an injectable
 * effect boundary and failure isolation so an optional OEM effect cannot stop
 * either audio direction.
 */
package com.oscuma.audioshare;

/** Confined to the playback worker. No Android dependency for lifecycle tests. */
final class AudioShareLoudness implements AutoCloseable {
    interface Effect extends AutoCloseable {
        void setGain(int milliBel);
        boolean enable();
        @Override void close();
    }
    interface Factory { Effect create(); }
    enum State { DISABLED, ACTIVE, UNAVAILABLE }

    private final Factory factory;
    private Effect effect;
    private int attemptedGain = -1;
    private State state = State.DISABLED;
    private boolean closed;

    AudioShareLoudness(Factory factory) { this.factory = java.util.Objects.requireNonNull(factory); }
    State state() { return state; }
    int requestedGainMb() { return Math.max(0, attemptedGain); }

    /** Returns true when the requested value changed; failure is not retried per packet. */
    boolean apply(int gainMb) {
        if (closed) throw new IllegalStateException("Efecto de audio cerrado");
        AudioSharePlaybackOptions.requireLoudness(gainMb);
        if (gainMb == attemptedGain) return false;
        attemptedGain = gainMb;
        if (gainMb == 0) {
            state = releaseEffect() ? State.DISABLED : State.UNAVAILABLE;
            return true;
        }
        try {
            if (effect == null) effect = java.util.Objects.requireNonNull(factory.create());
            effect.setGain(gainMb);
            if (!effect.enable()) throw new IllegalStateException("El dispositivo rechazó el realce");
            state = State.ACTIVE;
        } catch (RuntimeException unavailable) {
            releaseEffect();
            state = State.UNAVAILABLE;
        }
        return true;
    }

    private boolean releaseEffect() {
        Effect previous = effect;
        effect = null;
        if (previous == null) return true;
        try { previous.close(); return true; }
        catch (RuntimeException ignored) { return false; }
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        releaseEffect();
    }
}
