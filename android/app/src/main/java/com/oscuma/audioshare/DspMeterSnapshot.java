package com.oscuma.audioshare;

final class DspMeterSnapshot {
    final double peakDbfs, rmsDbfs;
    final long clippedSamples;
    DspMeterSnapshot(double peakDbfs, double rmsDbfs, long clippedSamples) {
        this.peakDbfs = peakDbfs; this.rmsDbfs = rmsDbfs; this.clippedSamples = clippedSamples;
    }
}
