package com.oscuma.audioshare;

import java.io.*;
import java.util.*;

public final class JavaOpusCodecTest {
    public static void main(String[] args) throws Exception {
        if(args.length==3){int channels=Integer.parseInt(args[2]);if(args[0].equals("encode"))exportPackets(args[1],channels);else if(args[0].equals("decode"))importPackets(args[1],channels);else throw new IllegalArgumentException();return;}
        for(int channels=1;channels<=2;channels++)for(int frameMs:new int[]{10,20}){
            AudioQualitySettings quality=new AudioQualitySettings("opus",channels==1?64:128,5,20000,frameMs);
            AudioPacketEncoder encoder=new AudioPacketEncoder(channels,quality,1);AudioPacketDecoder decoder=new AudioPacketDecoder(channels);
            int frames=0,bytes=0;byte[]last=null;
            for(int block=0;block<100;block++)for(byte[]packet:encoder.encode(tone(channels,480,block*480))){last=decoder.decode(packet);frames+=last.length/(channels*2);bytes+=packet.length;}
            check(frames==48000,"Opus duration changed");check(bytes<48000*channels,"Opus did not reduce PCM traffic");checkSignal(last,channels);
            check(encoder.isOpus(),"Codec not selected");
        }
        AudioQualitySettings pcm=AudioQualitySettings.defaults();byte[]raw=tone(1,480,0);
        check(new AudioPacketEncoder(1,pcm,1).encode(raw).get(0)==raw,"PCM codec changed bytes");
        AudioQualitySettings opus=new AudioQualitySettings("opus",64,5,20000,20);
        AudioPacketEncoder old=new AudioPacketEncoder(1,opus,1);
        check(old.encode(raw).isEmpty(),"Incomplete Opus frame sent");
        AudioPacketEncoder next=new AudioPacketEncoder(1,opus,2);AudioPacketDecoder decoder=new AudioPacketDecoder(1);
        byte[]silence=decoder.decode(next.encode(new byte[1920]).get(0));
        for(byte b:silence)check(b==0,"Muted source fragment entered new activation");
        boolean rejected=false;try{new AudioQualitySettings("opus",400,5,20000,20).validate(1);}catch(IllegalArgumentException expected){rejected=true;}
        check(rejected,"Mono bitrate silently clamped");
        rejected=false;try{AudioQualitySettings.fromMap(Collections.singletonMap("complexity",1.5));}catch(IllegalArgumentException expected){rejected=true;}
        check(rejected,"Fractional codec setting accepted");
        rejected=false;try{decoder.decode(new byte[9]);}catch(Exception expected){rejected=true;}
        check(rejected,"Invalid stream id accepted");
        System.out.println("PASS Java real Opus mono/stereo, 10/20 ms, duration/signal/traffic and muted fragment isolation");
    }
    private static void exportPackets(String path,int channels)throws Exception{
        AudioPacketEncoder encoder=new AudioPacketEncoder(channels,new AudioQualitySettings("opus",channels==1?64:128,5,20000,20),7);
        try(DataOutputStream out=new DataOutputStream(new FileOutputStream(path))){for(int block=0;block<100;block++)for(byte[]packet:encoder.encode(tone(channels,480,block*480))){out.writeInt(packet.length);out.write(packet);}}
        System.out.println("ENCODED");
    }
    private static void importPackets(String path,int channels)throws Exception{
        AudioPacketDecoder decoder=new AudioPacketDecoder(channels);int frames=0;byte[]last=null;
        try(DataInputStream in=new DataInputStream(new FileInputStream(path))){while(in.available()>0){int length=in.readInt();check(length>=9&&length<=1283,"Cross-language frame size");byte[]packet=new byte[length];in.readFully(packet);last=decoder.decode(packet);frames+=last.length/(channels*2);}}
        check(frames==48000,"Cross-language duration");checkSignal(last,channels);System.out.println("DECODED");
    }
    static byte[]tone(int channels,int frames,int start){byte[]pcm=new byte[frames*channels*2];for(int i=0;i<frames;i++)for(int ch=0;ch<channels;ch++){int sample=(int)Math.round((ch==0?10000:5000)*Math.sin((start+i)*2*Math.PI*(ch==0?1000:2000)/48000));int at=(i*channels+ch)*2;pcm[at]=(byte)sample;pcm[at+1]=(byte)(sample>>8);}return pcm;}
    private static void checkSignal(byte[]pcm,int channels){check(pcm!=null,"No Opus output");double[]energy=new double[channels];int frames=pcm.length/(channels*2);for(int i=0;i<frames;i++)for(int ch=0;ch<channels;ch++){int at=(i*channels+ch)*2;double v=(short)((pcm[at]&255)|(pcm[at+1]<<8))/32768.0;energy[ch]+=v*v;}double left=Math.sqrt(energy[0]/frames);check(left>.15&&left<.27,"Opus left channel amplitude");if(channels==2){double right=Math.sqrt(energy[1]/frames);check(right>.065&&right<.15&&left>right*1.4,"Opus stereo channels collapsed");}}
    private static void check(boolean condition,String reason){if(!condition)throw new AssertionError(reason);}
}
