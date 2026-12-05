package com.oscuma.audioshare;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.media.AudioDeviceInfo;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.media.audiofx.AcousticEchoCanceler;
import android.media.audiofx.AudioEffect;
import android.media.audiofx.AutomaticGainControl;
import android.media.audiofx.NoiseSuppressor;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;

/** All AudioRecord/AudioTrack and effect access is confined to the owning audio worker. */
final class AndroidAudio implements AudioDevices {
    private final Context context;
    private final AudioLevels levels;
    private final AudioSharePlaybackOptions playbackOptions;
    private final DeviceAudioOptions deviceOptions;
    private final AudioProcessingOptions processing;
    private final AndroidAudioTelemetry telemetry;
    private final RecordingController recording;
    private final Consumer<String> playbackInfo;
    AndroidAudio(Context context, AudioLevels levels, AudioSharePlaybackOptions playbackOptions,
                 DeviceAudioOptions deviceOptions, AudioProcessingOptions processing, AndroidAudioTelemetry telemetry,
                 RecordingController recording, Consumer<String> playbackInfo) {
        this.context = context.getApplicationContext();
        this.levels = java.util.Objects.requireNonNull(levels, "levels");
        this.playbackOptions = java.util.Objects.requireNonNull(playbackOptions, "playbackOptions");
        this.deviceOptions = java.util.Objects.requireNonNull(deviceOptions, "deviceOptions");
        this.processing = java.util.Objects.requireNonNull(processing, "processing");
        this.telemetry = telemetry; this.recording = recording;
        this.playbackInfo = java.util.Objects.requireNonNull(playbackInfo, "playbackInfo");
    }

    static boolean hasEchoCanceler() {
        try { return AcousticEchoCanceler.isAvailable(); } catch (RuntimeException ignored) { return false; }
    }
    static boolean hasNoiseSuppressor() {
        try { return NoiseSuppressor.isAvailable(); } catch (RuntimeException ignored) { return false; }
    }
    static boolean hasAutomaticGain() {
        try { return AutomaticGainControl.isAvailable(); } catch (RuntimeException ignored) { return false; }
    }
    static boolean hasUnprocessedSource(Context context) {
        try { return "true".equalsIgnoreCase(context.getSystemService(AudioManager.class)
                .getProperty(AudioManager.PROPERTY_SUPPORT_AUDIO_SOURCE_UNPROCESSED)); }
        catch (RuntimeException ignored) { return false; }
    }
    private static int audioSource(String source) {
        switch (source) {
            case "voiceCommunication": return MediaRecorder.AudioSource.VOICE_COMMUNICATION;
            case "voiceRecognition": return MediaRecorder.AudioSource.VOICE_RECOGNITION;
            case "unprocessed": return MediaRecorder.AudioSource.UNPROCESSED;
            case "camcorder": return MediaRecorder.AudioSource.CAMCORDER;
            default: return MediaRecorder.AudioSource.MIC;
        }
    }
    private static String applyEffect(AudioEffect effect, boolean requested, String name, List<AudioEffect> owned) {
        if (effect == null) return name + (requested ? ": no disponible" : ": apagado");
        owned.add(effect);
        try {
            if (effect.setEnabled(requested) == AudioEffect.SUCCESS && effect.getEnabled() == requested)
                return name + (requested ? ": activo" : ": apagado");
        } catch (RuntimeException ignored) { }
        return name + ": el teléfono no confirmó el cambio";
    }
    private static void releaseEffects(List<AudioEffect> effects) {
        for (AudioEffect effect : effects) try { effect.release(); } catch (RuntimeException ignored) { }
    }

    @Override public Microphone openMicrophone(boolean ignoredEchoRequest, Consumer<String> echoStatus) throws IOException {
        // Re-check permission and exact selected device at the native boundary.
        if (context.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
            throw new SecurityException("El permiso del micrófono fue revocado");
        final DeviceAudioOptions.Snapshot selected = deviceOptions.snapshot();
        AudioDeviceInfo preferred = AndroidDeviceCatalog.find(context, selected.inputDeviceId, true);
        if ("unprocessed".equals(selected.microphoneSource) && !hasUnprocessedSource(context))
            throw new IOException("La fuente sin procesar no está disponible en este teléfono");
        int min = AudioRecord.getMinBufferSize(48000, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        if (min <= 0) throw new IOException("Micrófono PCM no compatible");
        AudioRecord record = new AudioRecord.Builder()
                .setAudioSource(audioSource(selected.microphoneSource))
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000)
                        .setChannelMask(AudioFormat.CHANNEL_IN_MONO).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                .setBufferSizeInBytes(Math.max(min, Protocol.MIC_BYTES * 2)).build();
        final List<AudioEffect> effects = new ArrayList<>();
        try {
            if (record.getState() != AudioRecord.STATE_INITIALIZED) throw new IOException("No se pudo abrir el micrófono");
            if (preferred != null && !record.setPreferredDevice(preferred)) throw new IOException("Android rechazó la entrada seleccionada");
            List<String> reports = new ArrayList<>();
            try { reports.add(applyEffect(hasEchoCanceler() ? AcousticEchoCanceler.create(record.getAudioSessionId()) : null,
                    selected.echoCancellation, "Eco", effects)); }
            catch (RuntimeException ignored) { reports.add("Eco: no disponible"); }
            try { reports.add(applyEffect(hasNoiseSuppressor() ? NoiseSuppressor.create(record.getAudioSessionId()) : null,
                    selected.noiseSuppression, "Reducción de ruido del teléfono", effects)); }
            catch (RuntimeException ignored) { reports.add("Reducción de ruido del teléfono: no disponible"); }
            try { reports.add(applyEffect(hasAutomaticGain() ? AutomaticGainControl.create(record.getAudioSessionId()) : null,
                    selected.hardwareAgc, "Ganancia automática del teléfono", effects)); }
            catch (RuntimeException ignored) { reports.add("Ganancia automática del teléfono: no disponible"); }
            telemetry.effects = String.join(" · ", reports);
            echoStatus.accept(telemetry.effects);
            record.startRecording();
            if (record.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING)
                throw new IOException("Captura no iniciada");
            final Pcm16Dsp dsp = new Pcm16Dsp(1, processing::mic);
            return new Microphone() {
                private long lastRouteCheck;
                private final long openedAt = android.os.SystemClock.elapsedRealtime();
                @Override public int read(short[] samples) throws IOException {
                    int result = record.read(samples, 0, samples.length, AudioRecord.READ_NON_BLOCKING);
                    if (result < 0) throw new IOException("AudioRecord: " + result);
                    long now = android.os.SystemClock.elapsedRealtime();
                    if (selected.inputDeviceId != 0 || now - lastRouteCheck >= 1000) {
                        lastRouteCheck = now;
                        AudioDeviceInfo actual = record.getRoutedDevice();
                        telemetry.inputRoute = actual == null ? "Android está eligiendo la entrada" : actual.getProductName().toString();
                        if (selected.inputDeviceId != 0) {
                            if (actual == null) {
                                if (now - openedAt > 2000) throw new IOException("Android no confirmó la entrada elegida");
                                return 0; // Discard capture until the explicit route is confirmed.
                            }
                            if (actual.getId() != selected.inputDeviceId)
                                throw new IOException("Android cambió la entrada seleccionada; el micrófono se ha detenido");
                        }
                    }
                    if (result > 0) {
                        PcmGain.apply(samples, 0, result, levels.snapshot().microphonePercent);
                        byte[] pcm = new byte[result * 2];
                        for (int i = 0; i < result; i++) { pcm[2 * i] = (byte) samples[i]; pcm[2 * i + 1] = (byte) (samples[i] >>> 8); }
                        byte[] processed = dsp.process(pcm);
                        for (int i = 0; i < result; i++) samples[i] = (short) ((processed[2 * i] & 255) | (processed[2 * i + 1] << 8));
                        recording.offer("mic", processed, 0, processed.length);
                    }
                    return result;
                }
                @Override public void close() {
                    try { record.stop(); } catch (IllegalStateException ignored) { }
                    releaseEffects(effects); record.release(); telemetry.inputRoute = ""; telemetry.effects = "";
                }
            };
        } catch (IOException | RuntimeException error) {
            releaseEffects(effects); record.release(); throw error;
        }
    }

    @Override public Speaker openSpeaker() throws IOException {
        return AudioSharePlayback.open(context, levels, playbackOptions, deviceOptions.snapshot(), telemetry, recording, playbackInfo);
    }
}
