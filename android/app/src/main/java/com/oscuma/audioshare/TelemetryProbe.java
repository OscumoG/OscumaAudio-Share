package com.oscuma.audioshare;

import java.nio.ByteBuffer;
import java.util.function.LongSupplier;

/** One bounded reply and one outstanding request, written by the sole writer. */
final class TelemetryProbe {
    private final LongSupplier clock;
    private byte[] pong;
    private long token,sentAt,lastAt;
    private boolean outstanding,hasSent;
    TelemetryProbe(){this(System::nanoTime);}
    TelemetryProbe(LongSupplier clock){this.clock=clock;}
    synchronized void receivePing(byte[] payload){pong=payload.clone();}
    synchronized byte[] takePong(){byte[] result=pong;pong=null;return result;}
    synchronized byte[] nextPing(){
        long now=clock.getAsLong();
        if((hasSent && now-lastAt<1_000_000_000L) || (outstanding && now-sentAt<3_000_000_000L))return null;
        token++;sentAt=lastAt=now;outstanding=hasSent=true;return ByteBuffer.allocate(8).putLong(token).array();
    }
    synchronized Double receivePong(byte[] payload){
        if(!outstanding || payload.length!=8 || ByteBuffer.wrap(payload).getLong()!=token)return null;
        long elapsed=clock.getAsLong()-sentAt;outstanding=false;
        // Audio backpressure may delay the writer's NextPing. Reject a late
        // echo even when that writer has not yet replaced the expired request.
        return elapsed>=0 && elapsed<3_000_000_000L?elapsed/1_000_000.0:null;
    }
}
