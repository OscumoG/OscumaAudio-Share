package com.oscuma.audioshare;

import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import org.concentus.OpusApplication;
import org.concentus.OpusBandwidth;
import org.concentus.OpusEncoder;
import org.concentus.OpusException;

/** Sole-writer encoder. Stream id changes on activation, partial PCM never
 * survives mute. Native audio remains PCM16, 48 kHz, source channel count. */
final class AudioPacketEncoder {
    private final int channels,frameSamples;
    private final long streamId;
    private final OpusEncoder encoder;
    private final short[] pending;
    private int filled;
    AudioPacketEncoder(int channels,AudioQualitySettings settings,long streamId)throws OpusException{
        if(channels<1||channels>2||streamId<=0)throw new IllegalArgumentException("Flujo de audio inválido");
        settings.validate(channels);this.channels=channels;this.streamId=streamId;
        frameSamples=settings.frameMs*48;pending=new short[frameSamples*channels];
        if("opus".equals(settings.codec)){
            encoder=new OpusEncoder(48000,channels,channels==1?OpusApplication.OPUS_APPLICATION_VOIP:OpusApplication.OPUS_APPLICATION_AUDIO);
            encoder.setBitrate(settings.bitrateKbps*1000);encoder.setComplexity(settings.complexity);encoder.setUseVBR(true);
            OpusBandwidth bandwidth;
            switch(settings.bandwidthHz){case 4000:bandwidth=OpusBandwidth.OPUS_BANDWIDTH_NARROWBAND;break;
                case 6000:bandwidth=OpusBandwidth.OPUS_BANDWIDTH_MEDIUMBAND;break;
                case 8000:bandwidth=OpusBandwidth.OPUS_BANDWIDTH_WIDEBAND;break;
                case 12000:bandwidth=OpusBandwidth.OPUS_BANDWIDTH_SUPERWIDEBAND;break;
                default:bandwidth=OpusBandwidth.OPUS_BANDWIDTH_FULLBAND;}
            encoder.setMaxBandwidth(bandwidth);
        }else encoder=null;
    }
    boolean isOpus(){return encoder!=null;}
    List<byte[]> encode(byte[]pcm)throws OpusException{
        if(pcm.length==0||pcm.length%(channels*2)!=0||pcm.length>960*channels*2)throw new IllegalArgumentException("PCM de captura inválido");
        if(encoder==null)return Collections.singletonList(pcm);
        List<byte[]>out=new ArrayList<>(2);
        for(int offset=0;offset<pcm.length;offset+=2){
            pending[filled++]=(short)((pcm[offset]&255)|(pcm[offset+1]<<8));
            if(filled!=pending.length)continue;
            byte[]packet=new byte[1283];ByteBuffer.wrap(packet).putLong(streamId);
            int length=encoder.encode(pending,0,frameSamples,packet,8,1275);
            if(length<1||length>1275)throw new IllegalStateException("Paquete Opus inválido");
            out.add(Arrays.copyOf(packet,length+8));filled=0;
        }
        return out;
    }
}
