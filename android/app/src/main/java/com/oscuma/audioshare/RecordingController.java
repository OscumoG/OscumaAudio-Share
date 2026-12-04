package com.oscuma.audioshare;

import android.content.Context;
import java.io.File;
import java.io.IOException;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/** Recording never enables an audio flag and is stopped when its source is disabled. */
final class RecordingController {
    private final File directory;
    private volatile WavRecording current;
    private final File restored;
    RecordingController(Context context) {
        directory = new File(context.getFilesDir(), "recordings");
        File last = null;
        File[] files = directory.listFiles(file -> file.isFile() && file.getName().matches("OscumaAudio-(mic|desktop)-[0-9-]+\\.wav"));
        if (files != null) {
            java.util.Arrays.sort(files, java.util.Comparator.comparingLong(File::lastModified).reversed());
            for (File file : files) if (WavRecording.isCompleteFile(file)) { last = file; break; }
        }
        restored = last;
    }
    synchronized void start(String direction, int activeFlags) throws IOException {
        int flag = "mic".equals(direction) ? 1 : "desktop".equals(direction) ? 2 : 0;
        if (flag == 0 || (activeFlags & flag) == 0)
            throw new IllegalStateException("Activa esa dirección de audio antes de grabarla");
        if (current != null && !current.isFinished()) throw new IllegalStateException("Detén y espera a que termine la grabación actual");
        if (!directory.isDirectory() && !directory.mkdirs()) throw new IOException("No se pudo crear la carpeta de grabaciones");
        String stamp = new SimpleDateFormat("yyyyMMdd-HHmmss-SSS", Locale.ROOT).format(new Date());
        current = new WavRecording(new File(directory, "OscumaAudio-" + direction + "-" + stamp + ".wav"), direction);
    }
    void offer(String direction, byte[] pcm, int offset, int count) {
        WavRecording record = current;
        if (record != null) record.offer(direction, pcm, offset, count);
    }
    void flagsChanged(int activeFlags) {
        WavRecording record = current;
        if (record != null && (("mic".equals(record.direction) ? 1 : 2) & activeFlags) == 0) record.close();
    }
    void stop() { WavRecording record = current; if (record != null) record.close(); }
    WavRecording current() { return current; }
    File exportableFile() {
        WavRecording record = current;
        return record == null ? restored : record.isComplete() ? record.file : null;
    }
}
