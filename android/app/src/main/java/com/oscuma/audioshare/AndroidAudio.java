package com.oscuma.audioshare;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.AudioTrack;
import android.media.MediaRecorder;
import android.media.audiofx.AcousticEchoCanceler;
import android.media.audiofx.AudioEffect;
import java.io.IOException;
import java.util.function.Consumer;

/** All AudioRecord/AudioTrack access is confined to the owning audio worker. */
final class AndroidAudio implements AudioDevices {
    private final Context context;
    private final AudioLevels levels;
    AndroidAudio(Context context, AudioLevels levels) {
        this.context = context.getApplicationContext();
        this.levels = java.util.Objects.requireNonNull(levels, "levels");
    }

    static boolean hasEchoCanceler() {
        try { return AcousticEchoCanceler.isAvailable(); }
        catch (RuntimeException ignored) { return false; }
    }

    @Override public Microphone openMicrophone(boolean echoRequested, Consumer<String> echoStatus) throws IOException {
        // Re-check at the native boundary: runtime permission can be revoked after the UI check.
        if (context.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
            throw new SecurityException("El permiso del micrófono fue revocado");
        int min = AudioRecord.getMinBufferSize(48000, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        if (min <= 0) throw new IOException("Micrófono PCM no compatible");
        AudioRecord record = new AudioRecord.Builder()
                .setAudioSource(echoRequested ? MediaRecorder.AudioSource.VOICE_COMMUNICATION : MediaRecorder.AudioSource.MIC)
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000)
                        .setChannelMask(AudioFormat.CHANNEL_IN_MONO).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                .setBufferSizeInBytes(Math.max(min, Protocol.MIC_BYTES * 2)).build();
        AcousticEchoCanceler aec = null;
        try {
            if (record.getState() != AudioRecord.STATE_INITIALIZED) throw new IOException("No se pudo abrir el micrófono");
            String info = "Reducción de eco desactivada";
            // An OEM effect can be absent or unavailable even if isAvailable() returned true.
            try {
                if (hasEchoCanceler()) {
                    aec = AcousticEchoCanceler.create(record.getAudioSessionId());
                    if (aec != null) {
                        int result = aec.setEnabled(echoRequested);
                        info = echoRequested && result == AudioEffect.SUCCESS && aec.getEnabled()
                                ? "Reducción de eco del dispositivo activa; usa auriculares si persiste eco"
                                : echoRequested ? "No se pudo activar la reducción de eco; usa auriculares"
                                : "Reducción de eco desactivada";
                    } else if (echoRequested) info = "Reducción de eco no disponible; usa auriculares";
                } else if (echoRequested) info = "Reducción de eco no disponible; usa auriculares";
            } catch (RuntimeException ignored) {
                if (aec != null) { aec.release(); aec = null; }
                info = "Reducción de eco no disponible; usa auriculares";
            }
            echoStatus.accept(info);
            record.startRecording();
            if (record.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING)
                throw new IOException("Captura no iniciada");
            final AcousticEchoCanceler effect = aec;
            return new Microphone() {
                @Override public int read(short[] samples) throws IOException {
                    int result = record.read(samples, 0, samples.length, AudioRecord.READ_NON_BLOCKING);
                    if (result < 0) throw new IOException("AudioRecord: " + result);
                    // Only the samples returned by this read belong to the current block.
                    PcmGain.apply(samples, 0, result, levels.snapshot().microphonePercent);
                    return result;
                }
                @Override public void close() {
                    try { record.stop(); } catch (IllegalStateException ignored) { }
                    try { if (effect != null) effect.release(); }
                    finally { record.release(); }
                }
            };
        } catch (IOException | RuntimeException e) {
            try { if (aec != null) aec.release(); }
            finally { record.release(); }
            throw e;
        }
    }

    @Override public Speaker openSpeaker() throws IOException {
        int min = AudioTrack.getMinBufferSize(48000, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_16BIT);
        if (min <= 0) throw new IOException("Salida PCM no compatible");
        AudioTrack track = new AudioTrack.Builder()
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000)
                        .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                .setBufferSizeInBytes(Math.max(min, Protocol.DESKTOP_BYTES * 2))
                .setTransferMode(AudioTrack.MODE_STREAM)
                .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY).build();
        try {
            if (track.getState() != AudioTrack.STATE_INITIALIZED) throw new IOException("No se pudo abrir la salida");
            int initialVolume = levels.snapshot().playbackPercent;
            setTrackVolume(track, initialVolume);
            track.play();
            return new Speaker() {
                private int appliedVolume = initialVolume;
                @Override public int write(byte[] pcm, int offset, int count) throws IOException {
                    int requestedVolume = levels.snapshot().playbackPercent;
                    if (requestedVolume != appliedVolume) {
                        // Native AudioTrack calls stay on the playback worker, even for live UI edits.
                        setTrackVolume(track, requestedVolume);
                        appliedVolume = requestedVolume;
                    }
                    int written = track.write(pcm, offset, count, AudioTrack.WRITE_NON_BLOCKING);
                    if (written < 0) throw new IOException("AudioTrack: " + written);
                    return written;
                }
                @Override public void close() {
                    try { track.pause(); track.flush(); }
                    catch (IllegalStateException ignored) { }
                    finally { track.release(); }
                }
            };
        } catch (IOException | RuntimeException e) { track.release(); throw e; }
    }

    private static void setTrackVolume(AudioTrack track, int percent) throws IOException {
        if (track.setVolume(percent / 100f) != AudioTrack.SUCCESS)
            throw new IOException("No se pudo ajustar el volumen del audio del PC");
    }
}
