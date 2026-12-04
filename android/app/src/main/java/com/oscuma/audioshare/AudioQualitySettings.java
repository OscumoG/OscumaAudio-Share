package com.oscuma.audioshare;

import java.util.Arrays;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;

/** Per-source quality latched on activation. Internal device PCM is 48 kHz. */
final class AudioQualitySettings {
    final String codec;
    final int bitrateKbps, complexity, bandwidthHz, frameMs;
    AudioQualitySettings(String codec,int bitrateKbps,int complexity,int bandwidthHz,int frameMs) {
        this.codec=codec;this.bitrateKbps=bitrateKbps;this.complexity=complexity;this.bandwidthHz=bandwidthHz;this.frameMs=frameMs;
        validate(0);
    }
    static AudioQualitySettings defaults(){return new AudioQualitySettings("pcm",128,5,20000,20);}
    AudioQualitySettings validate(int channels){
        if(!"pcm".equals(codec)&&!"opus".equals(codec))throw new IllegalArgumentException("Códec desconocido");
        if(bitrateKbps<16||bitrateKbps>510||(channels==1&&bitrateKbps>300))throw new IllegalArgumentException(channels==1?"Opus mono admite 16–300 kb/s":"Opus admite 16–510 kb/s");
        if(complexity<0||complexity>10)throw new IllegalArgumentException("Complejidad fuera de intervalo");
        if(bandwidthHz!=4000&&bandwidthHz!=6000&&bandwidthHz!=8000&&bandwidthHz!=12000&&bandwidthHz!=20000)throw new IllegalArgumentException("Ancho de banda inválido");
        if(frameMs!=10&&frameMs!=20)throw new IllegalArgumentException("Trama Opus debe ser de 10 o 20 ms");
        return this;
    }
    static AudioQualitySettings fromMap(Map<String,?> map){
        Set<String> allowed=new HashSet<>(Arrays.asList("codec","bitrateKbps","complexity","bandwidthHz","frameMs"));
        for(String key:map.keySet())if(!allowed.contains(key))throw new IllegalArgumentException("Ajuste de calidad desconocido: "+key);
        Object codec=map.containsKey("codec")?map.get("codec"):"pcm";
        if(!(codec instanceof String))throw new IllegalArgumentException("Códec inválido");
        return new AudioQualitySettings((String)codec,number(map,"bitrateKbps",128),number(map,"complexity",5),number(map,"bandwidthHz",20000),number(map,"frameMs",20));
    }
    private static int number(Map<String,?> map,String key,int fallback){
        if(!map.containsKey(key))return fallback;Object value=map.get(key);
        if(!(value instanceof Number))throw new IllegalArgumentException(key+" debe ser entero");
        double number=((Number)value).doubleValue();
        if(Double.isNaN(number)||Double.isInfinite(number)||number!=Math.rint(number)||number<Integer.MIN_VALUE||number>Integer.MAX_VALUE)throw new IllegalArgumentException(key+" debe ser entero");
        return(int)number;
    }
}
