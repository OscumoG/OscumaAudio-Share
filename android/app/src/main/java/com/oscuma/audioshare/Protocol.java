package com.oscuma.audioshare;

import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;

final class Protocol {
    static final int MIC=1, DESKTOP=2, FLAGS=3, AUTH=4, ACK=5;
    static final int AUTH_CAPABILITIES=6, ACK_CAPABILITIES=7, PING=8, PONG=9;
    static final int MIC_OPUS=10, DESKTOP_OPUS=11;
    static final int TELEMETRY_CAPABILITY=1, OPUS_CAPABILITY=2;
    static final int MIC_BYTES=1920, DESKTOP_BYTES=3840, DEFAULT_PORT=49821;
    static final int MIC_FLAG=1, DESKTOP_FLAG=2;

    static final class Frame {
        final int kind;
        final byte[] payload;
        Frame(int kind, byte[] payload) { this.kind=kind; this.payload=payload; }
    }
    private static void validate(int type, int length) throws IOException {
        boolean ok;
        switch (type) {
            case MIC: ok=length>0 && length<=MIC_BYTES && length%2==0; break;
            case DESKTOP: ok=length>0 && length<=DESKTOP_BYTES && length%4==0; break;
            case FLAGS: ok=length==1; break;
            case AUTH: ok=length==32; break;
            case ACK: ok=length==0; break;
            case AUTH_CAPABILITIES: ok=length==36; break;
            case ACK_CAPABILITIES: ok=length==4; break;
            case PING: case PONG: ok=length==8; break;
            case MIC_OPUS: case DESKTOP_OPUS: ok=length>=9&&length<=1283; break;
            default: ok=false;
        }
        if (!ok) throw new IOException("Trama OAS1 inválida");
    }
    static Frame read(DataInputStream in) throws IOException {
        int type=in.readUnsignedByte(), length=in.readInt();
        validate(type,length);
        byte[] payload=new byte[length];
        in.readFully(payload);
        if(type==FLAGS && (payload[0]&~3)!=0) throw new IOException("Máscara inválida");
        return new Frame(type,payload);
    }
    static void write(DataOutputStream out,int type,byte[] payload) throws IOException {
        validate(type,payload.length);
        if(type==FLAGS && (payload[0]&~3)!=0) throw new IOException("Máscara inválida");
        out.writeByte(type);
        out.writeInt(payload.length);
        out.write(payload);
        out.flush();
    }
}
