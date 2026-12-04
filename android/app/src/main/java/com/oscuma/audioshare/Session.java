package com.oscuma.audioshare;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import javax.net.ssl.*;

/** One TLS reader, one TLS writer and independent microphone/playback workers. */
final class Session {
    interface Events {
        void connected(Session session);
        void state(Session session, int flags);
        void ended(Session session, String message);
        default void audioInfo(Session session, String message) { }
    }
    private final String host, secret;
    private final byte[] fingerprint;
    private final int port;
    private final boolean echoRequested;
    private final AudioDevices audio;
    private final Events events;
    private final DuplexState directions = new DuplexState();
    private final LatestAudioQueue playback = new LatestAudioQueue(6);
    private final LatestAudioQueue microphone = new LatestAudioQueue(6);
    private final AtomicReference<String> failure = new AtomicReference<>();
    private final AtomicBoolean started = new AtomicBoolean();
    private volatile boolean running = true;
    private volatile Socket rawSocket, socket;
    private volatile long writeStartedAt;

    Session(String host, int port, String code, boolean echoRequested, AudioDevices audio, Events events) {
        if (host == null || host.trim().isEmpty() || port < 1024 || port > 65535)
            throw new IllegalArgumentException("IP o puerto inválido");
        this.host = host.trim(); this.port = port; this.events = events;
        this.echoRequested = echoRequested; this.audio = audio;
        String[] parts = code.trim().split(":", -1);
        if (parts.length != 2 || !parts[0].matches("[0-9a-fA-F]{32}") || !parts[1].matches("[0-9a-fA-F]{64}"))
            throw new IllegalArgumentException("Código de emparejamiento inválido");
        secret = parts[0].toUpperCase(java.util.Locale.ROOT);
        fingerprint = new byte[32];
        for (int i = 0; i < 32; i++) fingerprint[i] = (byte) Integer.parseInt(parts[1].substring(i * 2, i * 2 + 2), 16);
    }

    void setFlags(int flags) {
        DuplexState.Snapshot old = directions.snapshot();
        directions.setLocal(flags);
        directionsChanged(old);
    }
    DuplexState.Snapshot snapshot() { return directions.snapshot(); }
    void start() {
        if (!started.compareAndSet(false, true)) throw new IllegalStateException("Sesión ya iniciada");
        new Thread(this::run, "OAS-session").start();
    }
    void stop() {
        running = false;
        directions.close();
        microphone.clear(); playback.clear();
        // Close the underlying socket first so an SSL write cannot hold up shutdown.
        closeSocket(rawSocket);
        closeSocket(socket);
    }
    private static void closeSocket(Socket socket) {
        if (socket != null) try { socket.close(); } catch (IOException ignored) { }
    }
    private void fail(Exception e) {
        if (running) failure.compareAndSet(null, e.getMessage() == null ? e.toString() : e.getMessage());
        stop();
    }
    private void directionsChanged(DuplexState.Snapshot old) {
        DuplexState.Snapshot now = directions.snapshot();
        if (old.micEpoch != now.micEpoch) microphone.clear();
        if (old.playEpoch != now.playEpoch) playback.clear();
        if (old.effective != now.effective) events.state(this, now.effective);
    }
    private SSLContext context() throws Exception {
        X509TrustManager pinned = new X509TrustManager() {
            public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
            public void checkClientTrusted(X509Certificate[] c, String a) throws CertificateException {
                throw new CertificateException("No es servidor");
            }
            public void checkServerTrusted(X509Certificate[] chain, String auth) throws CertificateException {
                if (chain == null || chain.length == 0) throw new CertificateException("Certificado ausente");
                chain[0].checkValidity();
                try {
                    byte[] actual = MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded());
                    if (!MessageDigest.isEqual(actual, fingerprint)) throw new CertificateException("Huella incorrecta");
                } catch (CertificateException e) { throw e; }
                catch (Exception e) { throw new CertificateException(e); }
            }
        };
        SSLContext context = SSLContext.getInstance("TLS");
        context.init(null, new TrustManager[]{pinned}, null);
        return context;
    }

    private void run() {
        Thread sender = null, capture = null, player = null, watchdog = null;
        try {
            Socket raw = new Socket(); rawSocket = raw;
            if (!running) { raw.close(); return; }
            raw.connect(new InetSocketAddress(host, port), 8000);
            raw.setTcpNoDelay(true); raw.setSoTimeout(15000);
            SSLSocket tls = (SSLSocket) context().getSocketFactory().createSocket(raw, host, port, true);
            socket = tls;
            if (!running) { tls.close(); return; }
            tls.setEnabledProtocols(new String[]{"TLSv1.2"});
            tls.setSoTimeout(15000); tls.startHandshake();
            DataInputStream in = new DataInputStream(new BufferedInputStream(tls.getInputStream()));
            DataOutputStream out = new DataOutputStream(new BufferedOutputStream(tls.getOutputStream()));
            watchdog = new Thread(this::watchWrites, "OAS-watchdog"); watchdog.start();
            write(out, Protocol.AUTH, secret.getBytes(StandardCharsets.US_ASCII));
            if (Protocol.read(in).kind != Protocol.ACK) throw new IOException("Emparejamiento rechazado");
            tls.setSoTimeout(10000);
            if (!running) return;
            events.connected(this);
            sender = new Thread(() -> sendLoop(out), "OAS-writer");
            capture = new Thread(this::captureLoop, "OAS-microphone");
            player = new Thread(this::playLoop, "OAS-playback");
            sender.start(); capture.start(); player.start();
            while (running) {
                // Capture the epoch before reading: muting during a partial packet invalidates it.
                long epoch = directions.snapshot().playEpoch;
                Protocol.Frame frame = Protocol.read(in);
                if (frame.kind == Protocol.FLAGS) {
                    DuplexState.Snapshot old = directions.snapshot();
                    directions.setRemote(frame.payload[0]); directionsChanged(old);
                } else if (frame.kind == Protocol.DESKTOP) {
                    DuplexState.Snapshot state = directions.snapshot();
                    if (epoch == state.playEpoch && (state.effective & Protocol.DESKTOP_FLAG) != 0)
                        playback.offer(frame.payload, epoch);
                } else throw new IOException("Dirección de trama no permitida");
            }
        } catch (Exception e) { fail(e); }
        finally {
            stop(); join(sender); join(capture); join(player); join(watchdog);
            String error = failure.get();
            events.ended(this, error == null ? "Desconectado" : "Sesión finalizada: " + error);
        }
    }
    private static void join(Thread thread) {
        if (thread == null) return;
        try { thread.join(2000); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
    }
    private static void closeQuietly(AutoCloseable device) {
        if (device != null) try { device.close(); } catch (Exception ignored) { }
    }
    private void write(DataOutputStream out, int type, byte[] payload) throws IOException {
        writeStartedAt = System.nanoTime();
        try { Protocol.write(out, type, payload); }
        finally { writeStartedAt = 0; }
    }
    private void watchWrites() {
        try {
            while (running) {
                long since = writeStartedAt;
                if (since != 0 && System.nanoTime() - since > 3_000_000_000L && writeStartedAt == since)
                    throw new SocketTimeoutException("La conexión no permite enviar audio; vuelve a conectar");
                Thread.sleep(50);
            }
        } catch (Exception e) { fail(e); }
    }
    private void sendLoop(DataOutputStream out) {
        int sent = -1;
        long heartbeat = 0;
        try {
            while (running) {
                DuplexState.Snapshot state = directions.snapshot();
                long now = System.nanoTime();
                if (state.local != sent || now - heartbeat >= 1_000_000_000L) {
                    write(out, Protocol.FLAGS, new byte[]{(byte) state.local});
                    sent = state.local; heartbeat = now;
                }
                byte[] packet = microphone.poll(state.micEpoch);
                DuplexState.Snapshot current = directions.snapshot();
                if (packet != null && current.micEpoch == state.micEpoch &&
                        (current.effective & Protocol.MIC_FLAG) != 0 && running)
                    write(out, Protocol.MIC, packet);
                else Thread.sleep(5);
            }
        } catch (Exception e) { fail(e); }
    }

    private void captureLoop() {
        AudioDevices.Microphone input = null;
        long openedEpoch = -1;
        short[] samples = new short[Protocol.MIC_BYTES / 2];
        try {
            while (running) {
                DuplexState.Snapshot state = directions.snapshot();
                if (input != null && ((state.effective & Protocol.MIC_FLAG) == 0 || state.micEpoch != openedEpoch)) {
                    closeQuietly(input); input = null;
                }
                if ((state.effective & Protocol.MIC_FLAG) == 0) { Thread.sleep(5); continue; }
                if (input == null) {
                    input = audio.openMicrophone(echoRequested, message -> events.audioInfo(this, message));
                    openedEpoch = state.micEpoch;
                }
                if (!running || directions.snapshot().micEpoch != openedEpoch) continue;
                int count;
                try { count = input.read(samples); }
                catch (Exception e) {
                    // Disabling a foreground microphone type can invalidate a pending native read.
                    // The requested mute must not terminate the other direction.
                    if (!running || directions.snapshot().micEpoch != openedEpoch) continue;
                    throw e;
                }
                if (count < 0 || count > samples.length) throw new IOException("Lectura de micrófono inválida");
                if (count == 0) { Thread.sleep(2); continue; }
                DuplexState.Snapshot current = directions.snapshot();
                if (current.micEpoch != openedEpoch || (current.effective & Protocol.MIC_FLAG) == 0) continue;
                byte[] pcm = new byte[count * 2];
                for (int i = 0; i < count; i++) { pcm[2 * i] = (byte) samples[i]; pcm[2 * i + 1] = (byte) (samples[i] >> 8); }
                microphone.offer(pcm, openedEpoch);
            }
        } catch (Exception e) { fail(e); }
        finally { closeQuietly(input); }
    }

    private void playLoop() {
        AudioDevices.Speaker output = null;
        long openedEpoch = -1;
        byte[] pending = null;
        int offset = 0;
        try {
            while (running) {
                DuplexState.Snapshot state = directions.snapshot();
                if (output != null && ((state.effective & Protocol.DESKTOP_FLAG) == 0 || state.playEpoch != openedEpoch)) {
                    closeQuietly(output); output = null; pending = null;
                }
                if ((state.effective & Protocol.DESKTOP_FLAG) == 0) { Thread.sleep(5); continue; }
                if (output == null) { output = audio.openSpeaker(); openedEpoch = state.playEpoch; }
                if (pending == null) { pending = playback.poll(openedEpoch); offset = 0; }
                if (pending == null) { Thread.sleep(2); continue; }
                DuplexState.Snapshot current = directions.snapshot();
                if (current.playEpoch != openedEpoch || (current.effective & Protocol.DESKTOP_FLAG) == 0) continue;
                int written = output.write(pending, offset, pending.length - offset);
                if (written < 0 || written > pending.length - offset || written % 4 != 0)
                    throw new IOException("Escritura de audio inválida");
                offset += written;
                if (offset == pending.length) pending = null;
                if (written == 0) Thread.sleep(2);
            }
        } catch (Exception e) { fail(e); }
        finally { closeQuietly(output); }
    }
}
