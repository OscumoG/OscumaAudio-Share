package com.oscuma.audioshare;

import java.io.*;
import java.util.Arrays;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicLong;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.Consumer;

/** Production Session owns TLS and audio threads. Only the audio devices are synthetic. */
public final class JavaDuplexPeer {
    private static final class FakeAudio implements AudioDevices {
        final AtomicInteger micOpened=new AtomicInteger(), micClosed=new AtomicInteger();
        final AtomicInteger playOpened=new AtomicInteger(), playClosed=new AtomicInteger(), invalid=new AtomicInteger();
        final AtomicLong played=new AtomicLong(), captured=new AtomicLong();
        final AtomicLong nonZeroPlayed=new AtomicLong();
        volatile boolean stallMic, stallPlay, lossy;
        public Microphone openMicrophone(boolean echo, Consumer<String> info) {
            micOpened.incrementAndGet();
            return new Microphone() {
                long next;
                boolean closed;
                public int read(short[] samples) throws IOException {
                    if(closed) throw new IOException("Read after microphone disposal");
                    long now=System.nanoTime();
                    if(stallMic || now<next) return 0;
                    next=now+10_000_000L;
                    if(lossy)for(int i=0;i<480;i++)samples[i]=(short)Math.round(10000*Math.sin(i*2*Math.PI*1000/48000));
                    else Arrays.fill(samples,0,480,(short)0x1234);
                    captured.incrementAndGet(); return 480;
                }
                public void close(){if(!closed){closed=true;micClosed.incrementAndGet();}}
            };
        }
        public Speaker openSpeaker() {
            playOpened.incrementAndGet();
            return new Speaker() {
                boolean closed;
                public int write(byte[] pcm,int offset,int count) throws IOException {
                    if(closed)throw new IOException("Write after speaker disposal");
                    if(stallPlay) return 0;
                    int accepted=Math.min(count,384); // Exercise partial native writes.
                    int[] pattern={0x21,0x43,0x65,0x07};
                    if(!lossy)for(int i=0;i<accepted;i++)
                        if((pcm[offset+i]&255)!=pattern[i%4]) { invalid.incrementAndGet(); break; }
                    if(lossy)for(int i=0;i<accepted;i+=2)if(Math.abs((short)((pcm[offset+i]&255)|(pcm[offset+i+1]<<8)))>100)nonZeroPlayed.incrementAndGet();
                    played.addAndGet(accepted); return accepted;
                }
                public void close(){if(!closed){closed=true;playClosed.incrementAndGet();}}
            };
        }
    }

    private static void require(boolean value,String message) { if(!value)throw new AssertionError(message); }
    private static void testState() throws Exception {
        for(int local=0;local<4;local++) for(int remote=0;remote<4;remote++) {
            DuplexState s=new DuplexState();s.setLocal(local);s.setRemote(remote);
            require(s.snapshot().effective==(local&remote),"Permission intersection");
        }
        DuplexState s=new DuplexState();s.setLocal(3);s.setRemote(3);
        DuplexState.Snapshot before=s.snapshot();
        s.setLocal(2);s.setLocal(3);
        require(before.micEpoch!=s.snapshot().micEpoch,"Microphone epoch survived rapid toggle");
        require(before.playEpoch==s.snapshot().playEpoch,"Mic toggle reset playback epoch");
        LatestAudioQueue q=new LatestAudioQueue(6);
        q.offer(new byte[]{1},before.micEpoch);
        require(q.poll(s.snapshot().micEpoch)==null,"Stale PCM replay");
        for(int i=0;i<10;i++)q.offer(new byte[]{(byte)i},s.snapshot().micEpoch);
        require(q.size()==6,"Unbounded queue");
        for(int i=4;i<10;i++) require(q.poll(s.snapshot().micEpoch)[0]==i,"Wrong overflow policy");
        s.close();s.setLocal(3);s.setRemote(3);
        require(s.snapshot().effective==0,"Stopped session reopened");
    }

    public static void main(String[] args) throws Exception {
        testState();
        // The first command includes a temporary pairing secret: never echo commands.
        BufferedReader commands=new BufferedReader(new InputStreamReader(System.in));
        FakeAudio audio=new FakeAudio();
        AtomicInteger connected=new AtomicInteger(), ended=new AtomicInteger(), effective=new AtomicInteger();
        CountDownLatch stopped=new CountDownLatch(1);
        Session session=null;
        AtomicReference<AudioQualitySettings> quality=new AtomicReference<>(AudioQualitySettings.defaults());
        System.out.println("READY");
        try {
            for(String line;(line=commands.readLine())!=null;) {
                String[] p=line.split(" ",3);
                if(p[0].equals("CONNECT")) {
                    session=new Session("127.0.0.1",Integer.parseInt(p[1]),p[2],false,audio,new Session.Events(){
                        public void connected(Session source){connected.set(1);}
                        public void state(Session source,int flags){effective.set(flags);}
                        public void ended(Session source,String reason){ended.set(1);effective.set(0);stopped.countDown();}
                    },quality::get);
                    session.start();System.out.println("STARTED");
                } else if(p[0].equals("FLAGS")) {
                    session.setFlags(Integer.parseInt(p[1]));System.out.println("OK");
                } else if(p[0].equals("TRY_FLAGS")) {
                    try { session.validateFlags(Integer.parseInt(p[1])); System.out.println("ACCEPTED"); }
                    catch(IllegalStateException expected){System.out.println("REJECTED");}
                } else if(p[0].equals("STATS")) {
                    System.out.printf("STATS %d %d %d %d %d %d %d %d %d %d%n",connected.get(),ended.get(),effective.get(),
                        audio.micOpened.get(),audio.micClosed.get(),audio.playOpened.get(),audio.playClosed.get(),
                        audio.played.get(),audio.captured.get(),audio.invalid.get());
                } else if(p[0].equals("QUALITY")) {
                    quality.set(new AudioQualitySettings(p[1],64,5,20000,20));audio.lossy=true;System.out.println("OK");
                } else if(p[0].equals("ACTIVE_QUALITY")) {
                    AudioQualitySettings active=session.activeMicQuality();System.out.println(active==null?"paused":active.codec);
                } else if(p[0].equals("SIGNAL")) {
                    System.out.println(audio.nonZeroPlayed.get()>100?"NONZERO":"SILENT");
                } else if(p[0].equals("QUEUE_OVERFLOW")) {
                    System.out.println(session.statistics().droppedFrames>0?"DROPPED":"NONE");
                } else if(p[0].equals("STALL_MIC")) {audio.stallMic=p[1].equals("1");System.out.println("OK");}
                else if(p[0].equals("STALL_PLAY")) {audio.stallPlay=p[1].equals("1");System.out.println("OK");}
                else if(p[0].equals("STOP")) {
                    session.stop();require(stopped.await(8,TimeUnit.SECONDS),"Session did not stop");System.out.println("STOPPED");
                } else if(p[0].equals("QUIT")) break;
                else throw new AssertionError("Unknown command");
            }
        } finally {if(session!=null)session.stop();}
    }
}
