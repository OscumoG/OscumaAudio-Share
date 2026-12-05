package com.oscuma.audioshare;

import java.io.File;
import java.io.RandomAccessFile;
import java.nio.file.Files;
import java.util.Arrays;

/** Regression gates for the native WebView boundary and actual WAV output. */
public final class JavaWebUiPolicyTest {
    private static void require(boolean value, String message) { if (!value) throw new AssertionError(message); }
    public static void main(String[] args) throws Exception {
        Object service = new Object();
        PendingAudioPermission permission = new PendingAudioPermission();
        permission.begin(service, 5, 3);
        require(permission.consume(service, 5, true) == 3, "grant completes only the current microphone request");
        require(permission.consume(service, 5, true) == -1, "permission result cannot be replayed");
        for (String interveningAction : new String[]{"pause while already paused", "change direction", "disconnect and reconnect"}) {
            permission.begin(service, 5, 1);
            require(permission.consume(service, 6, true) == -1, "stale grant cannot override " + interveningAction);
        }
        permission.begin(service, 5, 1);
        require(permission.consume(new Object(), 5, true) == -1, "recreated service cannot inherit an old microphone request");
        permission.begin(service, 5, 1);
        require(permission.consume(service, 5, false) == -1, "disconnected service cannot activate a microphone");
        permission.begin(service, 5, 1); permission.clear();
        require(permission.consume(service, 5, true) == -1, "hidden Activity cancels its permission intent");
        require("ui/index.html".equals(WebUiPolicy.assetPath(WebUiPolicy.ENTRY)), "entry asset");
        require("ui/assets/app-main.js".equals(WebUiPolicy.assetPath("https://oscuma.local/assets/app-main.js")), "nested bundled asset");
        require(WebUiPolicy.isEntry(WebUiPolicy.ENTRY + "#audio"), "navigation fragments");
        for (String url : new String[] {"http://oscuma.local/index.html", "https://oscuma.local.evil/index.html",
                "https://evil/oscuma.local/index.html", "https://user@oscuma.local/index.html", "https://oscuma.local:443/index.html",
                "https://oscuma.local/../secret.js", "https://oscuma.local/%2e%2e/secret.js", "https://oscuma.local/%2findex.html",
                "https://oscuma.local//index.html", "https://oscuma.local/index.html?file=secret", "file:///ui/index.html",
                "content://provider/index.html", "javascript:alert(1)", "https://oscuma.local/secret.txt", "https://oscuma.local/.git/config"})
            require(WebUiPolicy.assetPath(url) == null, "blocked URL " + url);
        require(!WebUiPolicy.isEntry("https://oscuma.local/index.html?script=1"), "entry query blocked");
        require(!WebUiPolicy.isEntry("https://oscuma.local/other.html"), "other page has no bridge");
        String pairCode = "A".repeat(32) + ":" + "B".repeat(64) + ":T2";
        String qr = "oscumaaudio://pair?v=1&host=192.168.1.25&port=49821&code=" + pairCode.replace(":", "%3A");
        PairingRequest parsed = PairingRequest.parse(qr);
        require(parsed.host.equals("192.168.1.25") && parsed.port == 49821 && parsed.code.equals(pairCode), "QR fills exact pairing data");
        require("usb".equals(PairingRequest.parse(qr + "&mode=usb").mode), "QR optional mode");
        for (String bad : new String[]{qr + "&mode=invalid", qr + "&host=evil", qr + "&command=connect", qr.replace("v=1", "v=2"),
                qr.replace("oscumaaudio:", "https:"), qr.replace("pair?", "attacker?"), qr + "#fragment", qr.replace("49821", "65536"),
                qr.replace("192.168.1.25", "127.0.0.1%0Aevil"), qr.replace("%3AT2", "%3AT9")}) {
            boolean rejected = false;
            try { PairingRequest.parse(bad); } catch (IllegalArgumentException expected) { rejected = true; }
            require(rejected, "reject malformed QR");
        }
        boolean invalid = false;
        try { new DeviceAudioOptions.Snapshot(-1, 0, "mic", false, false, false, false); }
        catch (IllegalArgumentException expected) { invalid = true; }
        require(invalid, "reject negative device ID");
        invalid = false;
        try { new DeviceAudioOptions.Snapshot(0, 0, "arbitrary", false, false, false, false); }
        catch (IllegalArgumentException expected) { invalid = true; }
        require(invalid, "reject unknown native source");
        File directory = Files.createTempDirectory("oscuma-wav-").toFile();
        File target = new File(directory, "recording.wav");
        File savedExport = new File(directory, "OscumaAudio-mic-20261203-122000-000.wav");
        try {
            WavRecording recording = new WavRecording(target, "mic");
            byte[] first = {0, 0, 1, 0, -1, 127, 0, -128};
            byte[] expected = first.clone();
            recording.offer("desktop", new byte[]{99, 99, 99, 99}, 0, 4); // opposite direction cannot enter the file.
            recording.offer("mic", first, 0, first.length);
            Arrays.fill(first, (byte) 42); // producer mutation cannot change queued samples.
            recording.awaitClose();
            recording.offer("mic", new byte[]{1, 1}, 0, 2); // stopped recording cannot append.
            require(recording.isFinished() && recording.isComplete(), "recording finalized");
            require(recording.bytes() == expected.length, "exact PCM byte count");
            require(WavRecording.isCompleteFile(target), "complete recording can be restored for export");
            Files.copy(target.toPath(), savedExport.toPath());
            require(savedExport.getCanonicalFile().equals(WavRecording.restoreExport(directory, savedExport.getName())),
                    "document export survives Activity recreation with an app-owned filename");
            for (String name : new String[]{"../" + savedExport.getName(), savedExport.getAbsolutePath(),
                    "recording.wav", "OscumaAudio-mic-missing.wav", "OscumaAudio-mic-0000.wav"})
                require(WavRecording.restoreExport(directory, name) == null, "export restoration rejects foreign or missing files");
            try (RandomAccessFile wav = new RandomAccessFile(target, "r")) {
                require(wav.length() == 44 + expected.length, "WAV length");
                byte[] riff = new byte[4]; wav.readFully(riff);
                require(Arrays.equals(riff, new byte[]{'R','I','F','F'}), "RIFF header");
                require(Integer.reverseBytes(wav.readInt()) == 36 + expected.length, "RIFF size");
                wav.seek(22); require(Short.reverseBytes(wav.readShort()) == 1, "mono channel count");
                require(Integer.reverseBytes(wav.readInt()) == 48000, "sample rate");
                wav.seek(40); require(Integer.reverseBytes(wav.readInt()) == expected.length, "data size");
                byte[] pcm = new byte[expected.length]; wav.readFully(pcm); require(Arrays.equals(pcm, expected), "exact PCM samples");
            }
            invalid = false;
            try { new WavRecording(target, "mic"); } catch (java.io.IOException expectedFailure) { invalid = true; }
            require(invalid, "existing recording never overwritten");
            try (RandomAccessFile damaged = new RandomAccessFile(target, "rw")) { damaged.seek(40); damaged.writeInt(0); }
            require(!WavRecording.isCompleteFile(target), "partial or malformed recording cannot be restored");
            try (RandomAccessFile damaged = new RandomAccessFile(savedExport, "rw")) { damaged.seek(40); damaged.writeInt(0); }
            require(WavRecording.restoreExport(directory, savedExport.getName()) == null, "unfinished export is not restored");
        } finally { target.delete(); savedExport.delete(); directory.delete(); }
        System.out.println("PASS Android local WebView policy, device preferences and actual WAV recording");
    }
}
