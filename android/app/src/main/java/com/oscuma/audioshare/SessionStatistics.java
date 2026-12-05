package com.oscuma.audioshare;

import java.util.function.LongSupplier;

/** Application-framed bytes, local queue discards and measured PCM. Arrival
 * spacing variation and TLS round-trip are not end-to-end audible latency. */
final class SessionStatistics {
    static final class Snapshot {
        final long txBytes, rxBytes, txFrames, rxFrames, droppedFrames;
        final int queuedFrames;
        final double txBytesPerSecond, rxBytesPerSecond, micPeakDbfs, micRmsDbfs, desktopPeakDbfs, desktopRmsDbfs, uptimeSeconds;
        final Double rttMs, jitterMs;
        Snapshot(long txBytes,long rxBytes,long txFrames,long rxFrames,double txRate,double rxRate,int queuedFrames,long droppedFrames,
                 double micPeak,double micRms,double desktopPeak,double desktopRms,Double rtt,Double jitter,double elapsed) {
            this.txBytes=txBytes;this.rxBytes=rxBytes;this.txFrames=txFrames;this.rxFrames=rxFrames;
            txBytesPerSecond=txRate;rxBytesPerSecond=rxRate;this.queuedFrames=queuedFrames;this.droppedFrames=droppedFrames;
            micPeakDbfs=micPeak;micRmsDbfs=micRms;desktopPeakDbfs=desktopPeak;desktopRmsDbfs=desktopRms;
            rttMs=rtt;jitterMs=jitter;uptimeSeconds=elapsed;
        }
    }
    private final LongSupplier clock;
    private final long start;
    private long txBytes,rxBytes,txFrames,rxFrames,previousTx,previousRx,rateAt;
    private double txRate,rxRate,micPeak=-96,micRms=-96,desktopPeak=-96,desktopRms=-96,previousDuration,jitter;
    private long micAt,desktopAt,arrivalAt,rttAt;
    private boolean hasJitter,hasArrival,hasMic,hasDesktop;
    private Double rtt;
    SessionStatistics() { this(System::nanoTime); }
    SessionStatistics(LongSupplier clock) {
        this.clock=clock;
        start=rateAt=clock.getAsLong();
    }
    synchronized void sent(int kind,byte[] payload) {
        txBytes+=payload.length+5;txFrames++;
        if (kind==Protocol.MIC || kind==Protocol.DESKTOP) meter(kind,payload);
    }
    synchronized void received(int kind,byte[] payload) {
        rxBytes+=payload.length+5;rxFrames++;
        if (kind!=Protocol.MIC && kind!=Protocol.DESKTOP) return;
        receivedAudio(kind,payload);
    }
    synchronized void sourceAudio(int kind,byte[] pcm){meter(kind,pcm);}
    synchronized void receivedAudio(int kind,byte[] payload){
        meter(kind,payload);
        long now=clock.getAsLong();
        if (hasArrival && now-arrivalAt>=0 && now-arrivalAt<1_000_000_000L) {
            double deviation=Math.abs((now-arrivalAt)/1_000_000.0-previousDuration);
            jitter+=(deviation-jitter)/16;hasJitter=true;
        } else {jitter=0;hasJitter=false;}
        arrivalAt=now;hasArrival=true;previousDuration=payload.length*1000.0/(48000*(kind==Protocol.MIC?2:4));
    }
    synchronized void roundTrip(double ms) {
        if(Double.isNaN(ms)||Double.isInfinite(ms)||ms<0)throw new IllegalArgumentException("RTT inválido");
        rtt=ms;rttAt=clock.getAsLong();
    }
    synchronized Snapshot snapshot(int queued,long dropped,int activeFlags) {
        long now=clock.getAsLong();
        double elapsed=(now-rateAt)/1_000_000_000.0;
        if(elapsed>=.25){txRate=(txBytes-previousTx)/elapsed;rxRate=(rxBytes-previousRx)/elapsed;previousTx=txBytes;previousRx=rxBytes;rateAt=now;}
        return new Snapshot(txBytes,rxBytes,txFrames,rxFrames,txRate,rxRate,queued,dropped,
                (activeFlags&1)==0||!hasMic||now-micAt>500_000_000L?-96:micPeak,(activeFlags&1)==0||!hasMic||now-micAt>500_000_000L?-96:micRms,
                (activeFlags&2)==0||!hasDesktop||now-desktopAt>500_000_000L?-96:desktopPeak,(activeFlags&2)==0||!hasDesktop||now-desktopAt>500_000_000L?-96:desktopRms,
                rtt!=null&&now-rttAt>=0&&now-rttAt<3_000_000_000L?rtt:null,
                hasJitter&&now-arrivalAt>=0&&now-arrivalAt<1_000_000_000L?jitter:null,(now-start)/1_000_000_000.0);
    }
    private void meter(int kind,byte[] pcm) {
        double peak=0,sum=0;
        for(int i=0;i<pcm.length;i+=2){double v=(short)((pcm[i]&255)|(pcm[i+1]<<8))/32768.0;peak=Math.max(peak,Math.abs(v));sum+=v*v;}
        double rms=pcm.length==0?0:Math.sqrt(sum/(pcm.length/2));
        double peakDb=peak>.0000158489319246?20*Math.log10(peak):-96,rmsDb=rms>.0000158489319246?20*Math.log10(rms):-96;
        if(kind==Protocol.MIC){micPeak=peakDb;micRms=rmsDb;micAt=clock.getAsLong();hasMic=true;}
        else{desktopPeak=peakDb;desktopRms=rmsDb;desktopAt=clock.getAsLong();hasDesktop=true;}
    }
}
