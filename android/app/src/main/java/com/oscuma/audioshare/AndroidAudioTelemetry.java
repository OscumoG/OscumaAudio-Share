package com.oscuma.audioshare;

/** Native measurements, never estimated network or end-to-end latency. */
final class AndroidAudioTelemetry {
    volatile int bufferFrames, underruns;
    volatile String inputRoute = "", outputRoute = "", effects = "";
    void reset() { bufferFrames = underruns = 0; inputRoute = outputRoute = effects = ""; }
}
