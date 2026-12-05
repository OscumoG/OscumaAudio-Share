package com.oscuma.audioshare;

import android.content.Context;
import android.content.SharedPreferences;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.Map;
import java.util.Set;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Strict, bounded preferences. Audio consent and pairing credentials are never serialized. */
final class AndroidPreferences {
    private static final String STORE = "com.oscuma.audioshare.preferences.v1";
    private static final Set<String> KEYS = new HashSet<>(Arrays.asList(
            "theme", "accent", "density", "fontScale", "reduceMotion", "profile", "microphonePercent",
            "playbackPercent", "bufferScale", "loudnessGainMb", "adaptiveBuffer", "inputDeviceId", "outputDeviceId",
            "microphoneSource", "echoCancellation", "noiseSuppression", "hardwareAgc", "idleTimeoutMinutes",
            "port", "host", "connectionMode", "mic", "desktop", "micQuality"));
    private static final Set<String> DSP_KEYS = new HashSet<>(Arrays.asList("enabled", "gainDb", "eq", "highPassHz",
            "gateEnabled", "gateDb", "compressorEnabled", "compressorThresholdDb", "compressorRatio",
            "limiterEnabled", "agcEnabled", "agcTargetDb", "balance", "width"));
    private final SharedPreferences store;
    private JSONObject current;
    private String loadProblem = "";

    AndroidPreferences(Context context) {
        store = context.getSharedPreferences(STORE, Context.MODE_PRIVATE);
        current = defaults();
        // A damaged or migrated preference entry can have a different Android
        // type. Read its raw value so the recovery path also handles that case
        // instead of throwing ClassCastException before validation begins.
        Object saved = store.getAll().get("json");
        if (saved != null) {
            try {
                if (!(saved instanceof String)) throw new IllegalArgumentException("Formato de ajustes inválido");
                String json = (String) saved;
                if (json.length() > 32768) throw new IllegalArgumentException("Archivo de ajustes demasiado grande");
                current = candidate(new JSONObject(json), false);
            }
            catch (JSONException | IllegalArgumentException error) { loadProblem = "Se restablecieron ajustes inválidos: " + error.getMessage(); }
        } else {
            // Migrate alpha.7/8 preferences without copying permissions or pairing codes.
            AudioLevels.Snapshot levels = AudioService.loadAudioLevels(context).snapshot();
            AudioSharePlaybackOptions.Snapshot playback = AudioService.loadPlaybackOptions(context).snapshot();
            try {
                current.put("microphonePercent", levels.microphonePercent).put("playbackPercent", levels.playbackPercent)
                        .put("bufferScale", playback.bufferScale).put("loudnessGainMb", playback.loudnessGainMb);
                SharedPreferences old = context.getSharedPreferences("MainActivity", Context.MODE_PRIVATE);
                current.put("host", old.getString("host", "")).put("echoCancellation", old.getBoolean("echo", false));
                int oldPort = Integer.parseInt(old.getString("port", String.valueOf(Protocol.DEFAULT_PORT)));
                if (oldPort >= 1024 && oldPort <= 65535) current.put("port", oldPort);
                current = validate(current);
            } catch (JSONException | RuntimeException ignored) { current = defaults(); }
        }
    }
    String loadProblem() { return loadProblem; }
    JSONObject snapshot() { try { return new JSONObject(current.toString()); } catch (JSONException error) { throw new IllegalStateException(error); } }
    int number(String key) { return current.optInt(key); }
    boolean flag(String key) { return current.optBoolean(key); }
    String text(String key) { return current.optString(key); }
    AudioQualitySettings micQuality() { return AudioQualitySettings.fromMap(toMap(current.optJSONObject("micQuality"))).validate(1); }
    DspSettings dsp(String key) { return DspSettings.fromMap(toMap(current.optJSONObject(key))); }

    JSONObject candidate(JSONObject patch, boolean importing) throws JSONException {
        if (patch == null || patch.toString().length() > 32768) throw new IllegalArgumentException("Ajustes vacíos o demasiado grandes");
        JSONObject result = snapshot();
        Iterator<String> keys = patch.keys();
        while (keys.hasNext()) {
            String key = keys.next();
            if (!KEYS.contains(key)) {
                if (importing && WINDOWS_KEYS.contains(key)) continue;
                throw new IllegalArgumentException("Ajuste desconocido: " + key);
            }
            Object value = patch.get(key);
            if ("micQuality".equals(key)) {
                if (!(value instanceof JSONObject)) throw new IllegalArgumentException("Calidad inválida");
                JSONObject target = result.getJSONObject(key);
                Iterator<String> qualityKeys = ((JSONObject) value).keys();
                while (qualityKeys.hasNext()) { String field = qualityKeys.next(); target.put(field, ((JSONObject) value).get(field)); }
            } else if ("mic".equals(key) || "desktop".equals(key)) {
                if (!(value instanceof JSONObject)) throw new IllegalArgumentException("DSP inválido");
                JSONObject target = result.getJSONObject(key);
                Iterator<String> dspKeys = ((JSONObject) value).keys();
                while (dspKeys.hasNext()) {
                    String field = dspKeys.next();
                    if (!DSP_KEYS.contains(field)) throw new IllegalArgumentException("Ajuste DSP desconocido: " + field);
                    target.put(field, ((JSONObject) value).get(field));
                }
            } else result.put(key, value);
        }
        return validate(result);
    }
    void apply(JSONObject validated) throws JSONException {
        JSONObject next = validate(validated);
        current = next;
        store.edit().putString("json", next.toString()).apply();
        loadProblem = "";
    }
    JSONObject profile(String name) throws JSONException {
        if (!Arrays.asList("balanced", "voice", "gaming", "music").contains(name)) throw new IllegalArgumentException("Perfil desconocido");
        JSONObject patch = new JSONObject().put("profile", name).put("bufferScale", "gaming".equals(name) ? 1 : "music".equals(name) ? 3 : 2)
                .put("adaptiveBuffer", !"gaming".equals(name)).put("microphonePercent", 100).put("playbackPercent", 100)
                .put("loudnessGainMb", 0).put("mic", dspJson(DspSettings.defaults()))
                .put("micQuality", qualityJson("voice".equals(name)
                        ? new AudioQualitySettings("opus", 64, 5, 12000, 20)
                        : "gaming".equals(name) ? new AudioQualitySettings("opus", 96, 5, 20000, 10)
                        : AudioQualitySettings.defaults()));
        if ("voice".equals(name)) patch.getJSONObject("mic").put("enabled", true).put("highPassHz", 80)
                .put("gateEnabled", true).put("gateDb", -50).put("compressorEnabled", true)
                .put("compressorThresholdDb", -18).put("compressorRatio", 3).put("limiterEnabled", true);
        return candidate(patch, false);
    }
    String exportJson() throws JSONException {
        return new JSONObject().put("application", "OscumaAudioShare").put("schemaVersion", 1).put("settings", snapshot()).toString(2);
    }
    JSONObject importCandidate(String json) throws JSONException {
        if (json == null || json.length() > 32768) throw new IllegalArgumentException("El archivo de ajustes es demasiado grande");
        JSONObject document = new JSONObject(json);
        Iterator<String> envelopeKeys = document.keys();
        while (envelopeKeys.hasNext()) {
            String key = envelopeKeys.next();
            if (!("application".equals(key) || "schemaVersion".equals(key) || "settings".equals(key)))
                throw new IllegalArgumentException("Campo del archivo de ajustes desconocido: " + key);
        }
        Object app = document.opt("application"), version = document.opt("schemaVersion");
        if (!(app instanceof String) || !"OscumaAudioShare".equals(app)
                || !(version instanceof Number) || ((Number) version).doubleValue() != 1)
            throw new IllegalArgumentException("Formato o versión de ajustes no compatible");
        return candidate(document.getJSONObject("settings"), true);
    }
    DeviceAudioOptions.Snapshot deviceOptions() {
        return new DeviceAudioOptions.Snapshot(Integer.parseInt(text("inputDeviceId")), Integer.parseInt(text("outputDeviceId")),
                text("microphoneSource"), flag("echoCancellation"), flag("noiseSuppression"), flag("hardwareAgc"), flag("adaptiveBuffer"));
    }
    static boolean routeChanged(JSONObject before, JSONObject after) {
        for (String key : Arrays.asList("inputDeviceId", "microphoneSource", "echoCancellation", "noiseSuppression", "hardwareAgc"))
            if (!before.opt(key).equals(after.opt(key))) return true;
        return false;
    }
    static boolean playbackRouteChanged(JSONObject before, JSONObject after) {
        for (String key : Arrays.asList("outputDeviceId", "adaptiveBuffer", "bufferScale"))
            if (!before.opt(key).equals(after.opt(key))) return true;
        return false;
    }
    private static final Set<String> WINDOWS_KEYS = new HashSet<>(Arrays.asList("desktopPercent", "monitorPercent", "captureDeviceId",
            "monitorDeviceId", "microphoneMode", "existingDeviceId", "existingMicrophoneId", "excludeOwnAudio", "minimizeToTray", "closeToTray", "startWithWindows", "shortcutsEnabled", "pushToTalk", "desktopQuality", "captureScope"));

    private static JSONObject validate(JSONObject object) throws JSONException {
        for (String key : KEYS) if (!object.has(key)) throw new IllegalArgumentException("Falta el ajuste " + key);
        Iterator<String> names = object.keys();
        while (names.hasNext()) { String key = names.next(); if (!KEYS.contains(key)) throw new IllegalArgumentException("Ajuste desconocido: " + key); }
        choice(object, "theme", "dark", "light", "system"); choice(object, "accent", "purple", "blue", "teal", "rose");
        choice(object, "density", "comfortable", "compact"); choice(object, "profile", "balanced", "voice", "gaming", "music", "custom");
        choice(object, "microphoneSource", "mic", "voiceCommunication", "voiceRecognition", "unprocessed", "camcorder");
        choice(object, "connectionMode", "lan", "wifiDirect", "usb");
        integer(object, "fontScale", 85, 125); integer(object, "microphonePercent", 0, 200); integer(object, "playbackPercent", 0, 100);
        integer(object, "bufferScale", 1, 10); integer(object, "loudnessGainMb", 0, 3000);
        if (object.getInt("loudnessGainMb") % 100 != 0) throw new IllegalArgumentException("El realce usa pasos de 1 dB");
        integer(object, "idleTimeoutMinutes", 0, 120); integer(object, "port", 1024, 65535);
        for (String key : Arrays.asList("reduceMotion", "adaptiveBuffer", "echoCancellation", "noiseSuppression", "hardwareAgc"))
            if (!(object.get(key) instanceof Boolean)) throw new IllegalArgumentException("Ajuste booleano inválido: " + key);
        for (String key : Arrays.asList("inputDeviceId", "outputDeviceId")) {
            Object value = object.get(key);
            if (!(value instanceof String) || !((String) value).matches("[0-9]{1,10}")) throw new IllegalArgumentException("ID de dispositivo inválido");
            try { if (Integer.parseInt((String) value) < 0) throw new IllegalArgumentException("ID de dispositivo inválido"); }
            catch (NumberFormatException error) { throw new IllegalArgumentException("ID de dispositivo inválido"); }
        }
        Object host = object.get("host");
        if (!(host instanceof String) || ((String) host).length() > 253 || ((String) host).contains("\n") || ((String) host).contains("\r"))
            throw new IllegalArgumentException("Dirección inválida");
        for (String key : Arrays.asList("mic", "desktop")) {
            if (!(object.get(key) instanceof JSONObject)) throw new IllegalArgumentException("DSP inválido");
            JSONObject dsp = object.getJSONObject(key);
            Iterator<String> fields = dsp.keys();
            while (fields.hasNext()) if (!DSP_KEYS.contains(fields.next())) throw new IllegalArgumentException("Campo DSP desconocido");
            object.put(key, dspJson(DspSettings.fromMap(toMap(dsp))));
        }
        object.put("micQuality", qualityJson(AudioQualitySettings.fromMap(toMap(object.getJSONObject("micQuality"))).validate(1)));
        return new JSONObject(object.toString());
    }
    private static void choice(JSONObject object, String key, String... values) throws JSONException {
        Object value = object.get(key);
        if (!(value instanceof String) || !Arrays.asList(values).contains(value)) throw new IllegalArgumentException("Valor inválido: " + key);
    }
    private static void integer(JSONObject object, String key, int min, int max) throws JSONException {
        Object value = object.get(key);
        if (!(value instanceof Number)) throw new IllegalArgumentException("Número inválido: " + key);
        double number = ((Number) value).doubleValue();
        if (!Double.isFinite(number) || number != Math.rint(number) || number < min || number > max)
            throw new IllegalArgumentException("Valor fuera de rango: " + key);
    }
    static Map<String, Object> toMap(JSONObject object) {
        Map<String, Object> result = new HashMap<>();
        if (object == null) return result;
        Iterator<String> keys = object.keys();
        while (keys.hasNext()) {
            String key = keys.next(); Object value = object.opt(key);
            if (value instanceof JSONArray) {
                JSONArray array = (JSONArray) value;
                java.util.List<Object> values = new java.util.ArrayList<>();
                for (int i = 0; i < array.length(); i++) values.add(array.opt(i));
                value = values;
            }
            result.put(key, value);
        }
        return result;
    }
    static JSONObject qualityJson(AudioQualitySettings value) {
        try { return new JSONObject().put("codec", value.codec).put("bitrateKbps", value.bitrateKbps)
                .put("complexity", value.complexity).put("bandwidthHz", value.bandwidthHz).put("frameMs", value.frameMs); }
        catch (JSONException error) { throw new IllegalStateException(error); }
    }
    static JSONObject dspJson(DspSettings value) {
        try {
            JSONArray eq = new JSONArray(); for (double band : value.eq()) eq.put(band);
            return new JSONObject().put("enabled", value.enabled).put("gainDb", value.gainDb).put("eq", eq)
                    .put("highPassHz", value.highPassHz).put("gateEnabled", value.gateEnabled).put("gateDb", value.gateDb)
                    .put("compressorEnabled", value.compressorEnabled).put("compressorThresholdDb", value.compressorThresholdDb)
                    .put("compressorRatio", value.compressorRatio).put("limiterEnabled", value.limiterEnabled)
                    .put("agcEnabled", value.agcEnabled).put("agcTargetDb", value.agcTargetDb)
                    .put("balance", value.balance).put("width", value.width);
        } catch (JSONException error) { throw new IllegalStateException(error); }
    }
    private static JSONObject defaults() {
        try { return new JSONObject().put("theme", "dark").put("accent", "purple").put("density", "comfortable")
                .put("fontScale", 100).put("reduceMotion", false).put("profile", "balanced")
                .put("microphonePercent", 100).put("playbackPercent", 100).put("bufferScale", 2).put("loudnessGainMb", 0)
                .put("adaptiveBuffer", false).put("inputDeviceId", "0").put("outputDeviceId", "0").put("microphoneSource", "mic")
                .put("echoCancellation", false).put("noiseSuppression", false).put("hardwareAgc", false).put("idleTimeoutMinutes", 0)
                .put("port", Protocol.DEFAULT_PORT).put("host", "").put("connectionMode", "lan")
                .put("mic", dspJson(DspSettings.defaults())).put("desktop", dspJson(DspSettings.defaults()))
                .put("micQuality", qualityJson(AudioQualitySettings.defaults()));
        } catch (JSONException error) { throw new IllegalStateException(error); }
    }
}
