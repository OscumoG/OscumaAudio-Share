package com.oscuma.audioshare;

/** Device preferences are copied once when opening a native audio route; no capture consent is stored. */
final class DeviceAudioOptions {
    static final class Snapshot {
        final int inputDeviceId, outputDeviceId;
        final String microphoneSource;
        final boolean echoCancellation, noiseSuppression, hardwareAgc, adaptiveBuffer;
        Snapshot(int inputDeviceId, int outputDeviceId, String microphoneSource,
                 boolean echoCancellation, boolean noiseSuppression, boolean hardwareAgc, boolean adaptiveBuffer) {
            if (inputDeviceId < 0 || outputDeviceId < 0) throw new IllegalArgumentException("Dispositivo inválido");
            if (!microphoneSource.matches("mic|voiceCommunication|voiceRecognition|unprocessed|camcorder"))
                throw new IllegalArgumentException("Fuente de micrófono inválida");
            this.inputDeviceId = inputDeviceId; this.outputDeviceId = outputDeviceId;
            this.microphoneSource = microphoneSource;
            this.echoCancellation = echoCancellation; this.noiseSuppression = noiseSuppression;
            this.hardwareAgc = hardwareAgc; this.adaptiveBuffer = adaptiveBuffer;
        }
    }
    private volatile Snapshot current = new Snapshot(0, 0, "mic", false, false, false, false);
    Snapshot snapshot() { return current; }
    void set(Snapshot value) { current = java.util.Objects.requireNonNull(value); }
}
