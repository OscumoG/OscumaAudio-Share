package com.oscuma.audioshare;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.AudioTrack;
import android.media.MediaRecorder;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;
import javax.net.ssl.*;

final class Session {
    interface Events {
        void connected(Session session);
        void state(Session session,int flags);
        void ended(Session session,String message);
    }

    private final String host,secret;
    private final byte[] fingerprint;
    private final int port;
    private final Events events;
    private final ArrayBlockingQueue<byte[]> playback=new ArrayBlockingQueue<>(6);
    private final AtomicReference<String> failure=new AtomicReference<>();
    private volatile boolean running=true;
    private volatile int local=0, remote=0;
    private volatile Socket socket;

    Session(String host,int port,String code,Events events) {
        this.host=host; this.port=port; this.events=events;
        String[] parts=code.trim().split(":",-1);
        if(parts.length!=2 || !parts[0].matches("[0-9a-fA-F]{32}") || !parts[1].matches("[0-9a-fA-F]{64}"))
            throw new IllegalArgumentException("Código de emparejamiento inválido");
        secret=parts[0].toUpperCase(java.util.Locale.ROOT);
        fingerprint=new byte[32];
        for(int i=0;i<32;i++) fingerprint[i]=(byte)Integer.parseInt(parts[1].substring(i*2,i*2+2),16);
    }
    void setFlags(int flags) { local=flags&3; }
    private int effective() { return local&remote; }
    void start() { new Thread(this::run,"OAS-session").start(); }
    void stop() {
        running=false; local=0; remote=0; playback.clear();
        Socket s=socket;
        if(s!=null) try { s.close(); } catch(IOException ignored) {}
    }
    private void fail(Exception e) {
        if(running) failure.compareAndSet(null,e.getMessage()==null?e.toString():e.getMessage());
        stop();
    }
    private SSLContext context() throws Exception {
        X509TrustManager pinned=new X509TrustManager() {
            public X509Certificate[] getAcceptedIssuers(){return new X509Certificate[0];}
            public void checkClientTrusted(X509Certificate[] c,String a)throws CertificateException{throw new CertificateException("No es servidor");}
            public void checkServerTrusted(X509Certificate[] chain,String auth)throws CertificateException{
                if(chain==null||chain.length==0) throw new CertificateException("Certificado ausente");
                chain[0].checkValidity();
                try {
                    byte[] actual=MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded());
                    if(!MessageDigest.isEqual(actual,fingerprint)) throw new CertificateException("Huella incorrecta");
                } catch(CertificateException e){throw e;} catch(Exception e){throw new CertificateException(e);}
            }
        };
        SSLContext ctx=SSLContext.getInstance("TLS");
        ctx.init(null,new TrustManager[]{pinned},null);
        return ctx;
    }

    private void run() {
        Thread sender=null,player=null;
        try {
            Socket raw=new Socket();
            socket=raw;
            if(!running){raw.close();return;}
            raw.connect(new InetSocketAddress(host,port),8000);
            raw.setTcpNoDelay(true);
            raw.setSoTimeout(15000);
            SSLSocket tls=(SSLSocket)context().getSocketFactory().createSocket(raw,host,port,true);
            socket=tls;
            if(!running){tls.close();return;}
            tls.setSoTimeout(15000);
            tls.startHandshake();
            DataInputStream in=new DataInputStream(new BufferedInputStream(tls.getInputStream()));
            DataOutputStream out=new DataOutputStream(new BufferedOutputStream(tls.getOutputStream()));
            Protocol.write(out,Protocol.AUTH,secret.getBytes(StandardCharsets.US_ASCII));
            if(Protocol.read(in).kind!=Protocol.ACK) throw new IOException("Emparejamiento rechazado");
            tls.setSoTimeout(0);
            if(!running)return;
            events.connected(this);
            sender=new Thread(()->sendLoop(out),"OAS-mic");
            player=new Thread(this::playLoop,"OAS-playback");
            sender.start(); player.start();
            while(running){
                Protocol.Frame frame=Protocol.read(in);
                if(frame.kind==Protocol.FLAGS) {
                    remote=frame.payload[0];
                    events.state(this,effective());
                } else if(frame.kind==Protocol.DESKTOP) {
                    if((effective()&Protocol.DESKTOP_FLAG)!=0 && !playback.offer(frame.payload)){
                        playback.poll(); playback.offer(frame.payload);
                    }
                } else throw new IOException("Dirección de trama no permitida");
            }
        } catch(Exception e) { fail(e); }
        finally {
            stop();
            join(sender); join(player);
            String error=failure.get();
            events.ended(this,error==null?"Desconectado":"Sesión finalizada: "+error);
        }
    }

    private static void join(Thread thread) {
        if(thread==null)return;
        try{thread.join(2000);}catch(InterruptedException e){Thread.currentThread().interrupt();}
    }
    private AudioRecord openMic() {
        int min=AudioRecord.getMinBufferSize(48000,AudioFormat.CHANNEL_IN_MONO,AudioFormat.ENCODING_PCM_16BIT);
        if(min<=0)throw new IllegalStateException("Micrófono PCM no compatible");
        AudioRecord record=new AudioRecord.Builder().setAudioSource(MediaRecorder.AudioSource.MIC)
            .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000).setChannelMask(AudioFormat.CHANNEL_IN_MONO)
                .setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
            .setBufferSizeInBytes(Math.max(min,Protocol.MIC_BYTES*2)).build();
        try {
            if(record.getState()!=AudioRecord.STATE_INITIALIZED)throw new IllegalStateException("No se pudo abrir micrófono");
            record.startRecording();
            if(record.getRecordingState()!=AudioRecord.RECORDSTATE_RECORDING)throw new IllegalStateException("Captura no iniciada");
            return record;
        } catch(RuntimeException e){record.release();throw e;}
    }
    private static void releaseMic(AudioRecord record){
        if(record!=null){try{record.stop();}catch(IllegalStateException ignored){}record.release();}
    }
    private void sendLoop(DataOutputStream out) {
        AudioRecord record=null;
        int sent=-1,prior=-1;
        byte[] samples=new byte[Protocol.MIC_BYTES];
        try {
            while(running){
                int flags=local;
                if(flags!=sent){Protocol.write(out,Protocol.FLAGS,new byte[]{(byte)flags});sent=flags;}
                int active=effective();
                if(active!=prior){events.state(this,active);prior=active;}
                if((active&Protocol.MIC_FLAG)!=0){
                    if(record==null)record=openMic();
                    int count=record.read(samples,0,samples.length,AudioRecord.READ_BLOCKING);
                    if(count<0)throw new IOException("AudioRecord: "+count);
                    if(count>0&&(effective()&Protocol.MIC_FLAG)!=0&&running)
                        Protocol.write(out,Protocol.MIC,Arrays.copyOf(samples,count));
                } else {
                    releaseMic(record);record=null;
                    Thread.sleep(15);
                }
            }
        }catch(Exception e){fail(e);}
        finally{releaseMic(record);}
    }
    private AudioTrack openPlayback(){
        int min=AudioTrack.getMinBufferSize(48000,AudioFormat.CHANNEL_OUT_STEREO,AudioFormat.ENCODING_PCM_16BIT);
        if(min<=0)throw new IllegalStateException("Salida PCM no compatible");
        AudioTrack track=new AudioTrack.Builder()
            .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
            .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000).setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
                .setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
            .setBufferSizeInBytes(Math.max(min,Protocol.DESKTOP_BYTES*2))
            .setTransferMode(AudioTrack.MODE_STREAM).setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY).build();
        try {
            if(track.getState()!=AudioTrack.STATE_INITIALIZED)throw new IllegalStateException("No se pudo abrir salida");
            track.play();return track;
        } catch(RuntimeException e){track.release();throw e;}
    }
    private static void releasePlayback(AudioTrack track){
        if(track!=null){try{track.pause();track.flush();}catch(IllegalStateException ignored){}track.release();}
    }
    private void playLoop(){
        AudioTrack track=null;
        try{
            while(running){
                if((effective()&Protocol.DESKTOP_FLAG)==0){
                    releasePlayback(track);track=null;playback.clear();Thread.sleep(15);continue;
                }
                if(track==null)track=openPlayback();
                byte[] data=playback.poll(20,TimeUnit.MILLISECONDS);
                if(data==null)continue;
                for(int offset=0;offset<data.length&&running&&(effective()&Protocol.DESKTOP_FLAG)!=0;){
                    int written=track.write(data,offset,data.length-offset,AudioTrack.WRITE_BLOCKING);
                    if(written<0)throw new IOException("AudioTrack: "+written);
                    if(written==0)break;
                    offset+=written;
                }
            }
        }catch(Exception e){fail(e);}
        finally{releasePlayback(track);}
    }
}
