package com.oscuma.audioshare;

import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import java.util.Random;

public final class JavaDspTest {
    public static void main(String[] args) {
        byte[] input = new byte[4096];new Random(12).nextBytes(input);
        check(new Pcm16Dsp(2,DspSettings::defaults).process(input)==input,"Bypass copied PCM");
        DspSettings.Builder b=new DspSettings.Builder();b.enabled=true;
        DspSettings neutral=b.build();
        check(Arrays.equals(new Pcm16Dsp(2,()->neutral).process(input),input),"Neutral DSP changed PCM");
        b.eq[0]=6;DspSettings immutable=b.build();b.eq[0]=12;immutable.eq()[0]=9;
        check(immutable.eq()[0]==6,"EQ array mutable");
        for(Map<String,?> invalid:Arrays.<Map<String,?>>asList(Collections.singletonMap("gainDb",Double.NaN),Collections.singletonMap("width",201),Collections.singletonMap("unknown",true),Collections.singletonMap("enabled","true"))) {
            boolean rejected=false;try{DspSettings.fromMap(invalid);}catch(IllegalArgumentException e){rejected=true;}check(rejected,"Invalid DSP accepted");
        }
        Map<String,Object> eqInput=new HashMap<>();eqInput.put("eq",Arrays.asList(0,0,0,0,0,6,0,0,0,0));eqInput.put("enabled",true);
        DspSettings eq=DspSettings.fromMap(eqInput);
        b=new DspSettings.Builder();b.enabled=true;b.gainDb=6.020599913279624;DspSettings gain=b.build();
        check(Arrays.equals(new Pcm16Dsp(1,()->gain).process(pcm(1000,-1000)),pcm(2000,-2000)),"Gain scaling");
        b=new DspSettings.Builder();b.enabled=true;b.width=0;DspSettings mono=b.build();
        check(Arrays.equals(new Pcm16Dsp(2,()->mono).process(pcm(1000,-1000)),pcm(0,0)),"Width fold-down");
        b=new DspSettings.Builder();b.enabled=true;b.balance=100;DspSettings pan=b.build();
        check(Arrays.equals(new Pcm16Dsp(2,()->pan).process(pcm(2000,3000)),pcm(0,3000)),"Balance");
        b=new DspSettings.Builder();b.enabled=true;b.gainDb=24;DspSettings boost=b.build();
        Pcm16Dsp clipper=new Pcm16Dsp(1,()->boost);
        check(Arrays.equals(clipper.process(pcm(30000,-30000)),pcm(32767,-32768)),"Clip wrapped");
        check(clipper.snapshot().clippedSamples==2,"Clip counter");
        b.limiterEnabled=true;DspSettings limiter=b.build();
        byte[] limited=new Pcm16Dsp(1,()->limiter).process(pcm(30000,-30000));
        check(Math.abs(value(limited,0))<=29206,"Limiter ceiling");
        b=new DspSettings.Builder();b.enabled=true;b.highPassHz=150;DspSettings hp=b.build();
        double low=tailRms(new Pcm16Dsp(1,()->hp).process(tone(20,.2,48000)));
        double high=tailRms(new Pcm16Dsp(1,()->hp).process(tone(1000,.2,48000)));
        check(low<high*.03&&high>.13,"High pass rejection");
        byte[] tone=tone(1000,.1,48000);double eqRms=tailRms(new Pcm16Dsp(1,()->eq).process(tone));
        check(eqRms>.135&&eqRms<.145,"1kHz EQ gain");
        Pcm16Dsp stream=new Pcm16Dsp(1,()->eq);byte[] chunked=new byte[tone.length];
        for(int offset=0;offset<tone.length;offset+=960){byte[] part=stream.process(Arrays.copyOfRange(tone,offset,Math.min(offset+960,tone.length)));System.arraycopy(part,0,chunked,offset,part.length);}
        check(Arrays.equals(chunked,new Pcm16Dsp(1,()->eq).process(tone)),"Filter history lost at boundary");
        b=new DspSettings.Builder();b.enabled=true;b.gateEnabled=true;b.gateDb=-40;DspSettings gate=b.build();
        check(tailRms(new Pcm16Dsp(1,()->gate).process(tone(1000,.0005,48000)))<.00004,"Gate attenuation");
        b=new DspSettings.Builder();b.enabled=true;b.compressorEnabled=true;b.compressorThresholdDb=-18;b.compressorRatio=4;DspSettings comp=b.build();
        check(tailRms(new Pcm16Dsp(1,()->comp).process(tone(1000,.8,48000)))<.25,"Compressor attenuation");
        b=new DspSettings.Builder();b.enabled=true;b.agcEnabled=true;b.agcTargetDb=-18;DspSettings agc=b.build();
        double agcRms=tailRms(new Pcm16Dsp(1,()->agc).process(tone(1000,.02,96000)));
        check(agcRms>.04&&agcRms<.06,"AGC boundedgain");
        TelemetryProbe probe=new TelemetryProbe();check(probe.receivePong(new byte[8])==null,"Unsolicitedpong");byte[] ping=probe.nextPing();check(ping!=null,"Firstping");
        check(probe.receivePong(new byte[8])==null,"Wrongpong");check(probe.receivePong(ping)!=null,"Matchingpong");check(probe.receivePong(ping)==null,"Duplicatepong");
        statisticsTimeBoundaries();
        System.out.println("PASS Java DSP bypass, validation, gain, clipping, EQ/history, filtering, dynamics, stereo and telemetry nonce");
    }
    private static void statisticsTimeBoundaries() {
        long second=1_000_000_000L;
        long[] now={-5*second};
        TelemetryProbe probe=new TelemetryProbe(()->now[0]);
        byte[] first=probe.nextPing();
        check(first!=null,"Negative clock origin suppressed first probe");
        now[0]+=second/8;
        Double measured=probe.receivePong(first);
        check(measured!=null&&Math.abs(measured-125)<.001,"Probe used absolute time instead of elapsed time");
        check(probe.nextPing()==null,"Probe exceeded one request per second");
        now[0]=0;
        byte[] zero=probe.nextPing();
        check(zero!=null,"Zero timestamp suppressed a request");
        now[0]+=second/4;
        measured=probe.receivePong(zero);
        check(measured!=null&&Math.abs(measured-250)<.001,"Zero timestamp confused with no pending request");
        now[0]=second;
        byte[] expired=probe.nextPing();
        now[0]+=3*second;
        check(probe.receivePong(expired)==null,"Late pong revived expired request before writer polling");
        byte[] replacement=probe.nextPing();
        check(replacement!=null,"Timed-out probe could not be replaced");
        check(probe.receivePong(expired)==null,"Stale pong replaced current measurement");
        measured=probe.receivePong(replacement);
        check(measured!=null&&measured==0,"Stale pong consumed pending request");

        now[0]=-2*second;
        SessionStatistics statistics=new SessionStatistics(()->now[0]);
        byte[] microphone=new byte[1920];
        for(int i=0;i<microphone.length;i+=2)microphone[i+1]=64;
        statistics.received(Protocol.MIC,microphone);
        now[0]+=second/50;
        statistics.received(Protocol.MIC,microphone);
        Double jitter=statistics.snapshot(2,0,1).jitterMs;
        check(jitter!=null&&jitter==0,"Negative first arrival origin lost measured interval");
        now[0]+=3*second/100;
        statistics.received(Protocol.MIC,microphone);
        jitter=statistics.snapshot(3,7,1).jitterMs;
        check(jitter!=null&&Math.abs(jitter-.625)<.00001,"Jitter did not compare spacing with PCM duration");
        statistics.sent(Protocol.DESKTOP,pcm(16384,16384));
        now[0]=-2*second+second/2;
        statistics.roundTrip(125);
        SessionStatistics.Snapshot snapshot=statistics.snapshot(3,7,3);
        check(snapshot.rxBytes==5775&&snapshot.txBytes==9&&snapshot.rxFrames==3&&snapshot.txFrames==1&&
                snapshot.rxBytesPerSecond==11550&&snapshot.txBytesPerSecond==18&&snapshot.uptimeSeconds==.5,
                "Transport counters or rates included absolute clock origin");
        check(snapshot.queuedFrames==3&&snapshot.droppedFrames==7&&Math.abs(snapshot.micPeakDbfs+6.0206)<.001,
                "Snapshot changed queue counters or measured PCM peak");
        now[0]+=second;
        snapshot=statistics.snapshot(0,7,3);
        check(snapshot.micPeakDbfs==-96&&snapshot.desktopPeakDbfs==-96&&snapshot.jitterMs==null,
                "Old audio meters or jitter remained live without samples");
        now[0]+=2*second;
        check(statistics.snapshot(0,7,0).rttMs==null,"RTT remained current after three seconds without pong");
        System.out.println("PASS Java transport rates, negative/zero clock origins, probe expiry and stale diagnostic decay");
    }
    private static void check(boolean okay,String message){if(!okay)throw new AssertionError(message);}
    private static byte[] pcm(int...samples){byte[] out=new byte[samples.length*2];for(int i=0;i<samples.length;i++){out[i*2]=(byte)samples[i];out[i*2+1]=(byte)(samples[i]>>8);}return out;}
    private static int value(byte[]pcm,int offset){return(short)((pcm[offset]&255)|(pcm[offset+1]<<8));}
    private static byte[] tone(double hz,double amplitude,int frames){int[]samples=new int[frames];for(int i=0;i<frames;i++)samples[i]=(int)Math.round(32767*amplitude*Math.sin(i*2*Math.PI*hz/48000));return pcm(samples);}
    private static double tailRms(byte[]pcm){double sum=0;int count=0;for(int i=pcm.length/2;i<pcm.length;i+=2){double v=value(pcm,i)/32768.0;sum+=v*v;count++;}return Math.sqrt(sum/count);}
}
