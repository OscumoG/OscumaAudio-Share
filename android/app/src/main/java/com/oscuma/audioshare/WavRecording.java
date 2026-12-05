package com.oscuma.audioshare;

import java.io.File;
import java.io.IOException;
import java.io.RandomAccessFile;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.TimeUnit;

/** An explicitly started WAV recording. Disk I/O never runs on an audio callback. */
final class WavRecording implements AutoCloseable {
    static final long MAX_BYTES = 512L * 1024 * 1024;
    private final ArrayBlockingQueue<byte[]> queue = new ArrayBlockingQueue<>(128);
    private final Thread worker;
    final File file;
    final String direction;
    private final int channels;
    private volatile boolean accepting = true, finished, complete;
    private volatile String error = "";
    private volatile long bytes;

    WavRecording(File file, String direction) throws IOException {
        if (!"mic".equals(direction) && !"desktop".equals(direction))
            throw new IllegalArgumentException("Dirección de grabación inválida");
        this.file = file; this.direction = direction; channels = "mic".equals(direction) ? 1 : 2;
        // Creation is checked synchronously so an inaccessible destination cannot appear as recording.
        if (!file.createNewFile()) throw new IOException("El archivo de grabación ya existe");
        worker = new Thread(this::writeLoop, "Oscuma-WAV");
        worker.start();
    }
    synchronized void offer(String route, byte[] data, int offset, int count) {
        if (!accepting || !direction.equals(route) || count == 0) return;
        if (offset < 0 || count < 0 || offset > data.length - count || count % (channels * 2) != 0)
            throw new IllegalArgumentException("Muestras WAV inválidas");
        if (!queue.offer(java.util.Arrays.copyOfRange(data, offset, offset + count))) {
            error = "La grabación se detuvo porque el almacenamiento no pudo seguir el audio";
            accepting = false;
        }
    }
    private void writeLoop() {
        try (RandomAccessFile output = new RandomAccessFile(file, "rw")) {
            output.write(new byte[44]);
            while (accepting || !queue.isEmpty()) {
                byte[] block = queue.poll(100, TimeUnit.MILLISECONDS);
                if (block == null) continue;
                if (bytes + block.length > MAX_BYTES) {
                    accepting = false; queue.clear(); error = "Se alcanzó el límite de 512 MiB de la grabación"; break;
                }
                output.write(block); bytes += block.length;
            }
            output.seek(0); writeHeader(output, bytes, channels); complete = true;
        } catch (IOException | InterruptedException failure) {
            error = "No se pudo completar la grabación: " + failure.getMessage();
            accepting = false;
            if (failure instanceof InterruptedException) Thread.currentThread().interrupt();
        } finally { finished = true; }
    }
    static void writeHeader(RandomAccessFile file, long bytes, int channels) throws IOException {
        file.write("RIFF".getBytes(StandardCharsets.US_ASCII)); little32(file, 36 + bytes);
        file.write("WAVEfmt ".getBytes(StandardCharsets.US_ASCII)); little32(file, 16);
        little16(file, 1); little16(file, channels); little32(file, 48000);
        little32(file, 48000L * channels * 2); little16(file, channels * 2); little16(file, 16);
        file.write("data".getBytes(StandardCharsets.US_ASCII)); little32(file, bytes);
    }
    private static void little16(RandomAccessFile output, int value) throws IOException {
        output.write(value & 255); output.write((value >>> 8) & 255);
    }
    private static void little32(RandomAccessFile output, long value) throws IOException {
        for (int i = 0; i < 4; i++) output.write((int) (value >>> (i * 8)) & 255);
    }
    /** Accept only this writer's complete, bounded PCM WAV format when restoring an export. */
    static boolean isCompleteFile(File source) {
        try (RandomAccessFile input = new RandomAccessFile(source, "r")) {
            long length = input.length();
            if (length < 44 || length > MAX_BYTES + 44) return false;
            if (input.readInt() != 0x52494646 || Integer.toUnsignedLong(Integer.reverseBytes(input.readInt())) != length - 8
                    || input.readInt() != 0x57415645 || input.readInt() != 0x666d7420
                    || Integer.reverseBytes(input.readInt()) != 16 || Short.reverseBytes(input.readShort()) != 1) return false;
            int channels = Short.reverseBytes(input.readShort());
            if (channels != 1 && channels != 2) return false;
            return Integer.reverseBytes(input.readInt()) == 48000 && Integer.reverseBytes(input.readInt()) == 48000 * channels * 2
                    && Short.reverseBytes(input.readShort()) == channels * 2 && Short.reverseBytes(input.readShort()) == 16
                    && input.readInt() == 0x64617461 && Integer.toUnsignedLong(Integer.reverseBytes(input.readInt())) == length - 44
                    && (length - 44) % (channels * 2) == 0;
        } catch (IOException | SecurityException ignored) { return false; }
    }
    /** Restore only an app-owned, completed export after Activity recreation. */
    static File restoreExport(File directory, String name) {
        if (directory == null || name == null || name.length() > 96
                || !name.matches("OscumaAudio-(mic|desktop)-[0-9-]+\\.wav")) return null;
        try {
            File root = directory.getCanonicalFile();
            File source = new File(root, name).getCanonicalFile();
            if (!root.equals(source.getParentFile()) || !isCompleteFile(source)) return null;
            return source;
        } catch (IOException | SecurityException ignored) { return null; }
    }
    boolean isRecording() { return accepting; }
    boolean isFinished() { return finished; }
    boolean isComplete() { return complete; }
    long bytes() { return bytes; }
    String error() { return error; }
    @Override public synchronized void close() { accepting = false; }
    void awaitClose() throws InterruptedException { close(); worker.join(); }
}
