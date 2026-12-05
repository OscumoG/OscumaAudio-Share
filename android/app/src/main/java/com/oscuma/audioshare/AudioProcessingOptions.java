package com.oscuma.audioshare;

final class AudioProcessingOptions {
    private volatile DspSettings mic = DspSettings.defaults(), desktop = DspSettings.defaults();
    DspSettings mic() { return mic; }
    DspSettings desktop() { return desktop; }
    void setMic(DspSettings value) { if (value == null) throw new IllegalArgumentException("mic"); mic = value; }
    void setDesktop(DspSettings value) { if (value == null) throw new IllegalArgumentException("desktop"); desktop = value; }
}
