package com.oscuma.audioshare;

import java.nio.ByteBuffer;
import org.concentus.OpusDecoder;
import org.concentus.OpusException;

final class AudioPacketDecoder {
    private final int channels;
    private OpusDecoder decoder;
    private long streamId;
    AudioPacketDecoder(int channels){if(channels<1||channels>2)throw new IllegalArgumentException("Canales");this.channels=channels;}
    void reset(){decoder=null;streamId=0;}
    byte[] decode(byte[]payload)throws OpusException{
        if(payload.length<9||payload.length>1283)throw new IllegalArgumentException("Paquete Opus inválido");
        long next=ByteBuffer.wrap(payload).getLong();if(next<=0)throw new IllegalArgumentException("Identificador de flujo Opus inválido");
        if(decoder==null||next!=streamId){decoder=new OpusDecoder(48000,channels);streamId=next;}
        short[]samples=new short[960*channels];int frames=decoder.decode(payload,8,payload.length-8,samples,0,960,false);
        if(frames!=480&&frames!=960)throw new IllegalArgumentException("Duración Opus no admitida (10/20 ms)");
        byte[]pcm=new byte[frames*channels*2];for(int i=0;i<frames*channels;i++){pcm[i*2]=(byte)samples[i];pcm[i*2+1]=(byte)(samples[i]>>8);}return pcm;
    }
}
