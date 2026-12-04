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
 * Modified for OscumaAudio Share: Java port of onReceiveAudioFormat,
 * onReceiveAudioData and handleRelease from
 * android-app/app/src/main/java/io/github/mkckr0/audio_share_app/service/AudioPlayer.kt
 * in mkckr0/audio-share commit 342751fe675367483170b002ec6054e243966dc0.
 * Retains the AudioTrack stream, minimum-buffer multiplier, per-session
 * LoudnessEnhancer and nonblocking writes. Uses OAS1 PCM16 stereo at 48 kHz,
 * returns partial writes to our duplex worker, applies live controls there,
 * validates native results and isolates optional-effect failures.
 */
package com.oscuma.audioshare;

import android.content.Context;
import android.media.AudioDeviceInfo;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.media.audiofx.AudioEffect;
import android.media.audiofx.LoudnessEnhancer;
import java.io.IOException;
import java.util.function.Consumer;

/** Owns only PC-audio playback; every method runs on Session's playback worker. */
final class AudioSharePlayback implements AudioDevices.Speaker {
    private final AudioTrack track;
    private final AudioLevels levels;
    private final AudioSharePlaybackOptions options;
    private final AudioShareLoudness loudness;
    private final Consumer<String> report;
    private final int bufferScale, bufferBytes;
    private int appliedVolume = -1;
    private boolean closed;
    private final DeviceAudioOptions.Snapshot deviceOptions;
    private final AndroidAudioTelemetry telemetry;
    private final RecordingController recording;
    private final int minimumFrames;
    private int currentScale, lastUnderruns;
    private long lastAdaptation, stableSince;
    private final long openedAt = android.os.SystemClock.elapsedRealtime();

    static AudioSharePlayback open(Context context, AudioLevels levels, AudioSharePlaybackOptions options,
                                   DeviceAudioOptions.Snapshot deviceOptions, AndroidAudioTelemetry telemetry,
                                   RecordingController recording, Consumer<String> report) throws IOException {
        java.util.Objects.requireNonNull(levels);
        java.util.Objects.requireNonNull(options);
        java.util.Objects.requireNonNull(report);
        AudioSharePlaybackOptions.Snapshot selected = options.snapshot();
        int minimum = AudioTrack.getMinBufferSize(48000, AudioFormat.CHANNEL_OUT_STEREO,
                AudioFormat.ENCODING_PCM_16BIT);
        final int bufferBytes;
        try { bufferBytes = AudioSharePlaybackOptions.bufferSizeInBytes(minimum, deviceOptions.adaptiveBuffer ? 10 : selected.bufferScale); }
        catch (IllegalArgumentException error) { throw new IOException(error.getMessage(), error); }
        try {
            AudioTrack track = new AudioTrack.Builder()
                    .setAudioAttributes(new AudioAttributes.Builder()
                            .setUsage(AudioAttributes.USAGE_MEDIA)
                            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                    .setAudioFormat(new AudioFormat.Builder()
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
                            .setSampleRate(48000).build())
                    .setBufferSizeInBytes(bufferBytes)
                    .setTransferMode(AudioTrack.MODE_STREAM)
                    .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY).build();
            boolean ownershipTransferred = false;
            try {
                AudioDeviceInfo preferred = AndroidDeviceCatalog.find(context, deviceOptions.outputDeviceId, false);
                if (preferred != null && !track.setPreferredDevice(preferred)) throw new IOException("Android rechazó la salida seleccionada");
                ownershipTransferred = true;
                return new AudioSharePlayback(track, levels, options, report, selected.bufferScale, bufferBytes,
                        minimum, deviceOptions, telemetry, recording);
            } catch (IOException | RuntimeException error) { if (!ownershipTransferred) track.release(); throw error; }
        } catch (RuntimeException error) {
            throw new IOException("No se pudo abrir la salida de audio del teléfono: " + error.getMessage(), error);
        }
    }

    private AudioSharePlayback(AudioTrack track, AudioLevels levels, AudioSharePlaybackOptions options,
                               Consumer<String> report, int bufferScale, int bufferBytes, int minimumBytes,
                               DeviceAudioOptions.Snapshot deviceOptions, AndroidAudioTelemetry telemetry,
                               RecordingController recording) throws IOException {
        this.track = track;
        this.levels = levels;
        this.options = options;
        this.report = report;
        this.bufferScale = bufferScale;
        this.bufferBytes = bufferBytes;
        this.deviceOptions = deviceOptions; this.telemetry = telemetry; this.recording = recording;
        this.minimumFrames = (minimumBytes + 3) / 4;
        this.currentScale = bufferScale;
        loudness = new AudioShareLoudness(() -> {
            LoudnessEnhancer enhancer = new LoudnessEnhancer(track.getAudioSessionId());
            return new AudioShareLoudness.Effect() {
                @Override public void setGain(int milliBel) { enhancer.setTargetGain(milliBel); }
                @Override public boolean enable() {
                    return enhancer.setEnabled(true) == AudioEffect.SUCCESS && enhancer.getEnabled();
                }
                @Override public void close() {
                    try { enhancer.setEnabled(false); }
                    catch (RuntimeException ignored) { /* release is still required. */ }
                    enhancer.release();
                }
            };
        });
        try {
            if (track.getState() != AudioTrack.STATE_INITIALIZED) throw new IOException("No se pudo abrir la salida PCM");
            if (deviceOptions.adaptiveBuffer && track.setBufferSizeInFrames(minimumFrames * bufferScale) <= 0)
                throw new IOException("Android no permite ajustar el búfer adaptativo");
            telemetry.bufferFrames = track.getBufferSizeInFrames();
            lastUnderruns = track.getUnderrunCount();
            telemetry.underruns = lastUnderruns;
            lastAdaptation = stableSince = android.os.SystemClock.elapsedRealtime();
            applyVolume();
            loudness.apply(options.snapshot().loudnessGainMb);
            track.play();
            // A silent frame lets Android resolve the route without exposing PC audio to a fallback output.
            if (deviceOptions.outputDeviceId != 0) track.write(new byte[4], 0, 4, AudioTrack.WRITE_NON_BLOCKING);
            reportStatus();
        } catch (IOException | RuntimeException error) {
            close();
            throw error;
        }
    }

    @Override public int write(byte[] pcm, int offset, int count) throws IOException {
        if (closed) throw new IOException("La reproducción está cerrada");
        if (deviceOptions.outputDeviceId != 0) {
            AudioDeviceInfo actual = track.getRoutedDevice();
            if (actual == null) {
                if (android.os.SystemClock.elapsedRealtime() - openedAt > 2000) throw new IOException("Android no confirmó la salida elegida");
                return 0;
            }
            if (actual.getId() != deviceOptions.outputDeviceId) throw new IOException("Android cambió la salida elegida; recepción detenida");
        }
        applyVolume();
        if (loudness.apply(options.snapshot().loudnessGainMb)) reportStatus();
        // Session retains any bytes not accepted. Playback never blocks its mic worker.
        int written = track.write(pcm, offset, count, AudioTrack.WRITE_NON_BLOCKING);
        if (written < 0) throw new IOException("AudioTrack: " + written);
        if (written > 0) recording.offer("desktop", pcm, offset, written);
        updateNativeState();
        return written;
    }

    private void updateNativeState() throws IOException {
        long now = android.os.SystemClock.elapsedRealtime();
        if (now - lastAdaptation < 1000) return;
        lastAdaptation = now;
        AudioDeviceInfo actual = track.getRoutedDevice();
        telemetry.outputRoute = actual == null ? "Android está eligiendo la salida" : actual.getProductName().toString();
        if (actual != null && deviceOptions.outputDeviceId != 0 && actual.getId() != deviceOptions.outputDeviceId)
            throw new IOException("Android cambió la salida elegida; vuelve a seleccionar el dispositivo");
        int underruns = track.getUnderrunCount();
        telemetry.underruns = underruns;
        if (deviceOptions.adaptiveBuffer) {
            int next = currentScale;
            if (underruns > lastUnderruns) { next = Math.min(10, currentScale + 1); stableSince = now; }
            else if (now - stableSince >= 20000 && currentScale > bufferScale) { next--; stableSince = now; }
            if (next != currentScale) {
                int frames = track.setBufferSizeInFrames(minimumFrames * next);
                if (frames > 0) { currentScale = next; telemetry.bufferFrames = frames; reportStatus(); }
            }
        }
        lastUnderruns = underruns;
        telemetry.bufferFrames = track.getBufferSizeInFrames();
    }

    private void applyVolume() throws IOException {
        int percent = levels.snapshot().playbackPercent;
        if (percent == appliedVolume) return;
        if (track.setVolume(percent / 100f) != AudioTrack.SUCCESS)
            throw new IOException("No se pudo ajustar el volumen del audio del PC");
        appliedVolume = percent;
    }

    private void reportStatus() {
        String effect;
        switch (loudness.state()) {
            case ACTIVE: effect = "Realce activo: " + (loudness.requestedGainMb() / 100) + " dB"; break;
            case DISABLED: effect = "Realce desactivado"; break;
            default:
                effect = loudness.requestedGainMb() == 0
                        ? "No se pudo confirmar el cierre del realce; apaga y vuelve a activar la recepción"
                        : "El teléfono no pudo aplicar el realce; la reproducción continúa";
        }
        // This is the requested AudioTrack buffer, not a measured end-to-end latency.
        report.accept("Búfer de reproducción: " + currentScale + "× (" + telemetry.bufferFrames + " fotogramas nativos; "
                + (deviceOptions.adaptiveBuffer ? "adaptativo" : "manual") + "). " + effect);
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        telemetry.bufferFrames = 0; telemetry.outputRoute = "";
        loudness.close();
        try { track.pause(); } catch (RuntimeException ignored) { }
        try { track.flush(); } catch (RuntimeException ignored) { }
        try { track.release(); } catch (RuntimeException ignored) { }
    }
}
