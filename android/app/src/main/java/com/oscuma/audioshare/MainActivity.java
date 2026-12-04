package com.oscuma.audioshare;

import android.Manifest;
import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.provider.Settings;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import com.google.zxing.integration.android.IntentIntegrator;
import com.google.zxing.integration.android.IntentResult;

/** Offline HTML interface. Permissions, routes, files and audio remain native operations. */
public final class MainActivity extends Activity implements AudioService.Listener {
    private static final int MIC_PERMISSION = 20, NOTIFICATION_PERMISSION = 21, DIRECT_PERMISSION = 22;
    private static final int EXPORT_RECORDING = 30, EXPORT_SETTINGS = 31, IMPORT_SETTINGS = 32;
    private final Handler main = new Handler(Looper.getMainLooper());
    private WebView web;
    private AudioService service;
    private boolean visible, bound, pageReady, destroyed;
    private final PendingAudioPermission pendingPermission = new PendingAudioPermission();
    private String notice = "";
    private File pendingExport;
    private String pendingSettingsExport, pendingSettingsImport;
    private JSONObject pairingDraft;
    private String scanMode = "lan";
    private boolean resumeAttempted, suppressResumeOnNextStart;
    private final Runnable poll = new Runnable() {
        @Override public void run() { if (!visible || destroyed) return; publishState(); main.postDelayed(this, 500); }
    };
    private final ServiceConnection binding = new ServiceConnection() {
        @Override public void onServiceConnected(ComponentName name, IBinder binder) {
            if (!visible) return;
            service = ((AudioService.LocalBinder) binder).service(); applyPendingImport();
            service.observe(MainActivity.this); resumeRememberedIfEligible(); publishState();
        }
        @Override public void onServiceDisconnected(ComponentName name) { pendingPermission.clear(); service = null; publishState(); }
    };

    @SuppressLint("SetJavaScriptEnabled") // Only immutable packaged assets, fixed origin, denied network/file access.
    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        if (saved != null) {
            scanMode = saved.getString("scanMode", "lan");
            suppressResumeOnNextStart = saved.getBoolean("suppressResumeOnNextStart", false);
            pendingExport = WavRecording.restoreExport(new File(getFilesDir(), "recordings"),
                    saved.getString("recordingExport"));
            String settingsExport = saved.getString("settingsExport");
            if (settingsExport != null && settingsExport.length() <= 32768)
                pendingSettingsExport = settingsExport;
        }
        String providerPackage = "";
        try {
            android.content.pm.PackageInfo provider = WebView.getCurrentWebViewPackage();
            if (provider != null) {
                providerPackage = provider.packageName;
                String version = provider.versionName == null ? "" : provider.versionName;
                int separator = version.indexOf('.');
                String major = separator < 0 ? version : version.substring(0, separator);
                if (major.matches("[0-9]+") && Long.parseLong(major) < 92) {
                    showWebViewFallback(providerPackage, "El componente web del teléfono es antiguo (" + version + ").");
                    return;
                }
            }
            web = new WebView(this);
        } catch (RuntimeException unavailable) {
            showWebViewFallback(providerPackage, "Android no pudo iniciar su componente WebView.");
            return;
        }
        web.setBackgroundColor(Color.rgb(16, 16, 25));
        WebSettings settings = web.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(false);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setAllowFileAccessFromFileURLs(false);
        settings.setAllowUniversalAccessFromFileURLs(false);
        settings.setBlockNetworkLoads(true);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        settings.setJavaScriptCanOpenWindowsAutomatically(false);
        settings.setSupportMultipleWindows(false);
        settings.setMediaPlaybackRequiresUserGesture(true);
        web.addJavascriptInterface(new NativeBridge(), "OscumaNative");
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return !request.isForMainFrame() || !WebUiPolicy.isEntry(request.getUrl().toString());
            }
            @Override public boolean shouldOverrideUrlLoading(WebView view, String url) { return !WebUiPolicy.isEntry(url); }
            @Override public void onPageStarted(WebView view, String url, android.graphics.Bitmap icon) { pageReady = false; }
            @Override public void onPageFinished(WebView view, String url) {
                pageReady = WebUiPolicy.isEntry(url) && WebUiPolicy.isEntry(view.getUrl()); publishState();
            }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                String asset = "GET".equals(request.getMethod()) ? WebUiPolicy.assetPath(request.getUrl().toString()) : null;
                if (asset != null) try {
                    Map<String, String> headers = new HashMap<>();
                    headers.put("Cache-Control", "no-store"); headers.put("X-Content-Type-Options", "nosniff");
                    headers.put("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'");
                    return new WebResourceResponse(WebUiPolicy.mime(asset), "UTF-8", 200, "OK", headers, getAssets().open(asset));
                } catch (java.io.IOException ignored) { }
                return new WebResourceResponse("text/plain", "UTF-8", 403, "Forbidden", java.util.Collections.emptyMap(), new ByteArrayInputStream(new byte[0]));
            }
        });
        web.setDownloadListener((url, userAgent, disposition, mime, length) -> {
            // Export is an explicit native document operation, never a URL download.
            notice = "Usa Exportar en la aplicación para guardar archivos"; publishState();
        });
        setContentView(web);
        web.loadUrl(WebUiPolicy.ENTRY);
    }
    private void showWebViewFallback(String providerPackage, String reason) {
        LinearLayout panel = new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);
        int padding = Math.round(24 * getResources().getDisplayMetrics().density);
        panel.setPadding(padding, padding, padding, padding);
        TextView title = new TextView(this); title.setText("OscumaAudio Share"); title.setTextSize(24);
        panel.addView(title);
        TextView explanation = new TextView(this); explanation.setTextSize(16);
        explanation.setPadding(0, padding, 0, padding);
        explanation.setText(reason + "\n\nActualiza o habilita Android System WebView (versión 92 o posterior) para mostrar la interfaz. "
                + "Después, cierra y vuelve a abrir OscumaAudio Share. El motor de audio no se inicia por este aviso.");
        panel.addView(explanation);
        Button settings = new Button(this); settings.setText("Abrir ajustes del componente web");
        settings.setOnClickListener(view -> {
            try {
                Intent intent = providerPackage.isEmpty() ? new Intent(Settings.ACTION_MANAGE_APPLICATIONS_SETTINGS)
                        : new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", providerPackage, null));
                startActivity(intent);
            } catch (RuntimeException error) { Toast.makeText(this, "Abre Ajustes y busca Android System WebView", Toast.LENGTH_LONG).show(); }
        });
        panel.addView(settings);
        Button stop = new Button(this); stop.setText("Desconectar cualquier sesión de audio");
        stop.setOnClickListener(view -> { if (service != null) service.disconnect(); }); panel.addView(stop);
        ScrollView scroll = new ScrollView(this); scroll.addView(panel);
        setContentView(scroll);
    }
    private final class NativeBridge {
        @JavascriptInterface public void postMessage(String json) {
            if (json == null || json.length() > WebUiPolicy.MAX_MESSAGE_CHARS) return;
            main.post(() -> handle(json));
        }
    }
    private void handle(String text) {
        if (destroyed || !visible || !WebUiPolicy.isEntry(web.getUrl())) return;
        // Local JavaScript can request its first state before onPageFinished fires.
        pageReady = true;
        String id = "";
        try {
            JSONObject message = new JSONObject(text);
            Object rawId = message.opt("id"), rawAction = message.opt("action"), rawPayload = message.opt("payload");
            if (!(rawId instanceof String) || ((String) rawId).length() > 80 || ((String) rawId).isEmpty()
                    || !(rawAction instanceof String) || !(rawPayload instanceof JSONObject)) throw new IllegalArgumentException("Mensaje inválido");
            id = (String) rawId;
            String action = (String) rawAction;
            JSONObject payload = (JSONObject) rawPayload;
            if ("getState".equals(action)) { publishState(); reply(id, true, null, null); return; }
            if (service == null) throw new IllegalStateException("El servicio de audio se está preparando");
            JSONObject data = null;
            switch (action) {
                case "scanPairing":
                    if (service.isRunning()) throw new IllegalStateException("Desconecta la sesión antes de escanear otro PC");
                    suppressResumeOnNextStart = true;
                    scanMode = service.preferences().text("connectionMode");
                    new IntentIntegrator(this).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
                            .setPrompt("Escanea el QR de OscumaAudio Share en tu PC")
                            .setBeepEnabled(false).setBarcodeImageEnabled(false).initiateScan();
                    break;
                case "connect": begin(payload); break;
                case "disconnect": pendingPermission.clear(); service.disconnect(); notice = ""; break;
                case "forgetPairing": pendingPermission.clear(); pairingDraft = null; service.forgetPairing(); notice = "PC olvidado"; break;
                case "minimizeToBackground": moveTaskToBack(true); break;
                case "setFlags": requestFlags(exactInt(payload, "flags", 0, 3)); break;
                case "updateSettings": {
                    JSONObject patch = payload.getJSONObject("patch");
                    if (!patch.has("profile") && (patch.has("mic") || patch.has("desktop") || patch.has("bufferScale") || patch.has("adaptiveBuffer") || patch.has("micQuality")
                            || patch.has("microphonePercent") || patch.has("playbackPercent") || patch.has("loudnessGainMb")))
                        patch.put("profile", "custom");
                    service.applySettings(service.preferences().candidate(patch, false)); notice = "Ajustes guardados"; break;
                }
                case "applyProfile": service.applySettings(service.preferences().profile(payload.getString("name"))); notice = "Perfil aplicado; el audio conserva sus interruptores"; break;
                case "exportSettings": data = new JSONObject().put("json", service.preferences().exportJson()); break;
                case "saveSettingsFile": saveSettingsFile(); break;
                case "chooseSettingsFile":
                    suppressResumeOnNextStart = true;
                    startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("application/json")
                        .addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"application/json", "text/plain"}), IMPORT_SETTINGS); break;
                case "importSettings": service.applySettings(service.preferences().importCandidate(payload.getString("json"))); notice = "Configuración importada; los permisos de audio no cambian"; break;
                case "refreshDevices": notice = "Dispositivos actualizados"; break;
                case "discoverDirect": discoverDirect(); break;
                case "connectDirect": connectDirect(payload.getString("address")); break;
                case "disconnectDirect": service.disconnectDirect(); break;
                case "openWifiSettings": startActivity(new Intent(Settings.ACTION_WIFI_SETTINGS)); break;
                case "openLocationSettings": startActivity(new Intent(Settings.ACTION_LOCATION_SOURCE_SETTINGS)); break;
                case "showLicenses": showLicenses(); break;
                case "startRecording": service.recording().start(payload.getString("direction"), service.activeFlags()); notice = "Grabación WAV iniciada"; break;
                case "stopRecording": service.recording().stop(); notice = "Finalizando grabación WAV"; break;
                case "exportRecording": exportRecording(); break;
                default: throw new IllegalArgumentException("Acción no compatible: " + action);
            }
            reply(id, true, null, data); publishState();
        } catch (Exception error) {
            notice = error.getMessage() == null ? "No se pudo completar la acción" : error.getMessage();
            if (!id.isEmpty()) reply(id, false, notice, null);
            publishState();
        }
    }
    private static int exactInt(JSONObject value, String key, int min, int max) throws JSONException {
        Object raw = value.get(key);
        if (!(raw instanceof Number)) throw new IllegalArgumentException("Número inválido: " + key);
        double number = ((Number) raw).doubleValue();
        if (!Double.isFinite(number) || number != Math.rint(number) || number < min || number > max)
            throw new IllegalArgumentException("Número fuera de rango: " + key);
        return (int) number;
    }
    private static ConnectionMode mode(String value) {
        switch (value) {
            case "lan": return ConnectionMode.LAN;
            case "wifiDirect": return ConnectionMode.WIFI_DIRECT;
            case "usb": return ConnectionMode.USB_ADB;
            default: throw new IllegalArgumentException("Modo de conexión inválido");
        }
    }
    private static String modeName(ConnectionMode value) {
        return value == ConnectionMode.LAN ? "lan" : value == ConnectionMode.USB_ADB ? "usb" : "wifiDirect";
    }
    private void begin(JSONObject payload) throws Exception {
        if (!visible || service == null || service.isRunning()) throw new IllegalStateException("La sesión ya está iniciada");
        resumeAttempted = true;
        pendingPermission.clear();
        String requestedMode = payload.optString("mode", service.preferences().text("connectionMode"));
        ConnectionMode selected = mode(requestedMode);
        String manual = payload.optString("host", service.preferences().text("host"));
        String address = selected.serverAddress(manual, service.directLink().serverAddress);
        int port = payload.has("port") ? exactInt(payload, "port", 1024, 65535) : service.preferences().number("port");
        String pair = payload.optString("code", "").trim();
        if (pair.isEmpty()) pair = service.rememberedCode(address, port, selected);
        if (!pair.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}(?::T[12])?")) throw new IllegalArgumentException("Código de emparejamiento inválido");
        if (address.isEmpty() || address.length() > 253) throw new IllegalArgumentException("Dirección inválida");
        JSONObject patch = new JSONObject().put("port", port).put("connectionMode", requestedMode);
        if (selected == ConnectionMode.LAN) patch.put("host", address);
        service.applySettings(service.preferences().candidate(patch, false));
        Intent intent = new Intent(this, AudioService.class).setAction(AudioService.CONNECT)
                .putExtra("host", address).putExtra("port", port).putExtra("code", pair).putExtra("mode", selected.ordinal());
        startForegroundService(intent); pairingDraft = null; notice = "Conectando y verificando identidad…";
        requestNotificationPermission();
    }
    private void resumeRememberedIfEligible() {
        if (!visible || destroyed || service == null || resumeAttempted || pairingDraft != null || pendingSettingsImport != null) return;
        Intent remembered = service.rememberedConnectIntent();
        if (remembered == null) return;
        resumeAttempted = true;
        try {
            startForegroundService(remembered);
            notice = "Volviendo a conectar con el PC recordado…";
            requestNotificationPermission();
        } catch (RuntimeException error) {
            notice = "No se pudo reconectar automáticamente: " + error.getMessage();
        }
    }
    private void requestFlags(int flags) {
        pendingPermission.clear();
        if (service == null || !service.isConnected() || !visible) throw new IllegalStateException("Conecta con el PC antes de activar el audio");
        if ((flags & Protocol.MIC_FLAG) != 0 && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            service.setFlags(flags & ~Protocol.MIC_FLAG);
            pendingPermission.begin(service, service.consentRevision(), flags);
            notice = "Autoriza el micrófono en el aviso de Android";
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, MIC_PERMISSION);
            return;
        }
        service.setFlags(flags); notice = "";
    }
    private void discoverDirect() {
        if (service == null || service.isRunning() || !visible) throw new IllegalStateException("Desconecta el audio antes de buscar Wi-Fi Direct");
        if (checkSelfPermission(WifiDirectLink.runtimePermission()) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(WifiDirectLink.runtimePermissions(), DIRECT_PERMISSION); return;
        }
        service.discoverDirect(); notice = "";
    }
    private void connectDirect(String address) {
        if (service == null || service.isRunning() || !visible) throw new IllegalStateException("Desconecta el audio antes de enlazar el PC");
        if (checkSelfPermission(WifiDirectLink.runtimePermission()) != PackageManager.PERMISSION_GRANTED)
            throw new SecurityException("Busca los dispositivos y autoriza Wi-Fi Direct primero");
        startForegroundService(new Intent(this, AudioService.class).setAction(AudioService.CONNECT_DIRECT).putExtra("peer", address));
        requestNotificationPermission();
    }
    private void requestNotificationPermission() {
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATION_PERMISSION);
    }
    @Override public void changed(AudioService source) {
        if (service == source) { resumeRememberedIfEligible(); publishState(); }
    }

    private JSONObject state() throws JSONException {
        JSONObject state = new JSONObject().put("platform", "android").put("version", "0.1.0-alpha.11")
                .put("status", service == null ? "Preparando servicio de audio…" : service.message()).put("notice", notice)
                .put("running", service != null && service.isRunning()).put("connected", service != null && service.isConnected())
                .put("localFlags", service == null ? 0 : service.localFlags()).put("activeFlags", service == null ? 0 : service.activeFlags());
        if (service == null) return state;
        RememberedPeer remembered = service.rememberedPeer();
        state.put("pairing", new JSONObject().put("remembered", remembered != null)
                .put("host", remembered == null ? "" : remembered.host)
                .put("port", remembered == null ? Protocol.DEFAULT_PORT : remembered.port)
                .put("mode", remembered == null ? "lan" : remembered.mode)
                .put("resumeOnOpen", remembered != null && remembered.resumeOnOpen)
                .put("savedFlags", remembered == null ? 0 : remembered.flags).put("error", service.pairingProblem()));
        state.put("settings", service.preferences().snapshot());
        AudioQualitySettings activeQuality = service.activeMicQuality();
        state.put("activeMicQuality", activeQuality == null ? JSONObject.NULL : AndroidPreferences.qualityJson(activeQuality));
        state.put("opusNegotiated", service.opusNegotiated());
        state.put("activeDesktopCodec", service.activeDesktopCodec() == null ? JSONObject.NULL : service.activeDesktopCodec());
        if (pairingDraft != null) state.put("pairingDraft", pairingDraft);
        state.put("devices", new JSONObject().put("input", AndroidDeviceCatalog.devices(this, true)).put("output", AndroidDeviceCatalog.devices(this, false)));
        state.put("capabilities", new JSONObject().put("micDsp", true).put("desktopDsp", false).put("backgroundService", true)
                .put("echoCancellation", AndroidAudio.hasEchoCanceler()).put("noiseSuppression", AndroidAudio.hasNoiseSuppressor())
                .put("hardwareAgc", AndroidAudio.hasAutomaticGain()).put("unprocessedSource", AndroidAudio.hasUnprocessedSource(this))
                .put("adaptiveBuffer", true).put("qrPairing", getPackageManager().hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY)).put("recording", true).put("recordingFormats", new JSONArray().put("wav"))
                .put("wifiDirect", service.directLink().supported).put("usb", true).put("profiles", true).put("importExport", true)
                .put("codecs", new JSONArray().put("pcm").put("opus")).put("opusMicMaxKbps", 300).put("sampleRate", 48000).put("bitsPerSample", 16)
                .put("dsp", new JSONObject().put("mic", true).put("desktop", false))
                .put("effectNote", "Los efectos del teléfono se confirman al abrir el micrófono; su disponibilidad depende del dispositivo"));
        WifiDirectLink.Snapshot link = service.directLink();
        JSONArray peers = new JSONArray();
        for (WifiDirectLink.Peer peer : link.peers) peers.put(new JSONObject().put("name", peer.name).put("address", peer.address).put("id", peer.address));
        String selectedMode = service.isRunning() ? modeName(service.connectionMode()) : service.preferences().text("connectionMode");
        state.put("connection", new JSONObject().put("mode", selectedMode).put("address", service.address())
                .put("direct", new JSONObject().put("supported", link.supported).put("busy", link.busy).put("ready", link.ready)
                        .put("searching", link.searching).put("status", link.message).put("serverAddress", link.serverAddress).put("peers", peers)));
        JSONObject stats = new JSONObject().put("rttMs", JSONObject.NULL).put("jitterMs", JSONObject.NULL)
                .put("micPeakDbfs", JSONObject.NULL).put("micRmsDbfs", JSONObject.NULL).put("desktopPeakDbfs", JSONObject.NULL)
                .put("desktopRmsDbfs", JSONObject.NULL).put("txBytes", JSONObject.NULL).put("rxBytes", JSONObject.NULL)
                .put("txBytesPerSecond", JSONObject.NULL).put("rxBytesPerSecond", JSONObject.NULL).put("queuedFrames", JSONObject.NULL)
                .put("droppedFrames", JSONObject.NULL).put("uptimeSeconds", JSONObject.NULL);
        SessionStatistics.Snapshot measured = service.statistics();
        if (measured != null) stats.put("rttMs", measured.rttMs == null ? JSONObject.NULL : measured.rttMs)
                .put("jitterMs", measured.jitterMs == null ? JSONObject.NULL : measured.jitterMs)
                .put("micPeakDbfs", measured.micPeakDbfs).put("micRmsDbfs", measured.micRmsDbfs)
                .put("desktopPeakDbfs", measured.desktopPeakDbfs).put("desktopRmsDbfs", measured.desktopRmsDbfs)
                .put("txBytes", measured.txBytes).put("rxBytes", measured.rxBytes)
                .put("txBytesPerSecond", measured.txBytesPerSecond).put("rxBytesPerSecond", measured.rxBytesPerSecond)
                .put("queuedFrames", measured.queuedFrames).put("droppedFrames", measured.droppedFrames).put("uptimeSeconds", measured.uptimeSeconds);
        AndroidAudioTelemetry nativeStats = service.telemetry();
        stats.put("underruns", (service.activeFlags() & Protocol.DESKTOP_FLAG) == 0 ? JSONObject.NULL : nativeStats.underruns)
                .put("bufferFrames", nativeStats.bufferFrames == 0 ? JSONObject.NULL : nativeStats.bufferFrames);
        state.put("stats", stats).put("audioInfo", new JSONObject().put("microphone", service.echoInfo())
                .put("playback", service.playbackInfo()).put("inputRoute", nativeStats.inputRoute).put("outputRoute", nativeStats.outputRoute));
        WavRecording recording = service.recording().current();
        File completed = service.recording().exportableFile();
        String completedDirection = completed != null && completed.getName().contains("-desktop-") ? "desktop" : "mic";
        state.put("recording", new JSONObject().put("active", recording != null && recording.isRecording())
                .put("finished", recording == null || recording.isFinished()).put("canExport", completed != null)
                .put("direction", recording == null ? completed == null ? "" : completedDirection : recording.direction)
                .put("bytes", recording == null ? completed == null ? 0 : completed.length() - 44 : recording.bytes())
                .put("error", recording == null ? "" : recording.error()).put("filename", recording == null ? completed == null ? "" : completed.getName() : recording.file.getName()));
        return state;
    }
    private void publishState() {
        if (!visible || !pageReady || destroyed) return;
        try { send(new JSONObject().put("type", "state").put("state", state())); }
        catch (JSONException | RuntimeException error) { notice = "No se pudo actualizar la interfaz: " + error.getMessage(); }
    }
    private void reply(String id, boolean ok, String error, JSONObject data) {
        try {
            JSONObject response = new JSONObject().put("type", "result").put("id", id).put("ok", ok);
            if (error != null) response.put("error", error);
            if (data != null) response.put("data", data);
            send(response);
        } catch (JSONException ignored) { }
    }
    private void send(JSONObject message) {
        if (destroyed || web == null || !pageReady || !WebUiPolicy.isEntry(web.getUrl())) return;
        // JSONObject serialization is passed as a JSON literal, never interpolated HTML or code from the user.
        web.evaluateJavascript("window.OscumaHost&&window.OscumaHost.receive(" + message.toString() + ");", null);
    }
    private void showLicenses() throws java.io.IOException {
        String text = "OscumaAudio Share · MIT\n\n" + readAsset("licenses/OscumaAudioShare-MIT.txt")
                + "\n\n" + readAsset("licenses/AudioShare-NOTICE.txt") + "\n\n" + readAsset("licenses/AudioShare-Apache-2.0.txt")
                + "\n\n" + readAsset("licenses/ZXing-NOTICE.txt") + "\n\n" + readAsset("licenses/ZXing-Android-Apache-2.0.txt")
                + "\n\n" + readAsset("licenses/ZXing-Core-LICENSE.txt") + "\n\n" + readAsset("licenses/Concentus-LICENSE.txt")
                + "\n\n" + readAsset("licenses/QRCode-LICENSE.txt") + "\n\n" + readAsset("licenses/AndroidX-NOTICE.txt");
        TextView content = new TextView(this); content.setText(text); content.setTextSize(12); content.setTextIsSelectable(true);
        int padding = Math.round(16 * getResources().getDisplayMetrics().density); content.setPadding(padding, padding, padding, padding);
        ScrollView scroll = new ScrollView(this); scroll.addView(content);
        new AlertDialog.Builder(this).setTitle("Licencias y atribuciones").setView(scroll).setPositiveButton("Cerrar", null).show();
    }
    private String readAsset(String path) throws java.io.IOException {
        try (InputStream input = getAssets().open(path); ByteArrayOutputStream output = new ByteArrayOutputStream()) {
            byte[] buffer = new byte[4096]; for (int count; (count = input.read(buffer)) >= 0;) output.write(buffer, 0, count);
            return new String(output.toByteArray(), StandardCharsets.UTF_8);
        }
    }
    private void exportRecording() {
        File completed = service.recording().exportableFile();
        if (completed == null || !WavRecording.isCompleteFile(completed))
            throw new IllegalStateException("Detén la grabación y espera a que se complete antes de guardarla");
        if (pendingExport != null) throw new IllegalStateException("Ya hay un diálogo para guardar la grabación");
        pendingExport = completed;
        try { startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("audio/wav")
                .addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_TITLE, completed.getName()), EXPORT_RECORDING); }
        catch (RuntimeException error) { pendingExport = null; throw error; }
    }
    private void applyPendingImport() {
        if (pendingSettingsImport == null || destroyed || !visible || service == null) return;
        String json = pendingSettingsImport; pendingSettingsImport = null;
        try { service.applySettings(service.preferences().importCandidate(json)); notice = "Ajustes importados; no se activó ninguna dirección"; }
        catch (Exception error) { notice = "No se pudieron importar los ajustes: " + error.getMessage(); }
    }
    private void saveSettingsFile() throws JSONException {
        if (pendingSettingsExport != null) throw new IllegalStateException("Ya hay un diálogo para guardar ajustes");
        pendingSettingsExport = service.preferences().exportJson();
        try { startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("application/json")
                .addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_TITLE, "OscumaAudio-configuracion.json"), EXPORT_SETTINGS); }
        catch (RuntimeException error) { pendingSettingsExport = null; throw error; }
    }
    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        IntentResult scan = IntentIntegrator.parseActivityResult(request, result, data);
        if (scan != null) {
            if (scan.getContents() != null) try {
                PairingRequest pairing = PairingRequest.parse(scan.getContents());
                pairingDraft = new JSONObject().put("id", String.valueOf(android.os.SystemClock.elapsedRealtime()))
                        .put("host", pairing.host).put("port", pairing.port).put("code", pairing.code).put("mode", pairing.mode == null ? scanMode : pairing.mode);
                notice = "QR leído; revisa los datos y pulsa Conectar. El audio sigue apagado";
                send(new JSONObject().put("type", "pairing").put("data", pairingDraft));
            } catch (IllegalArgumentException | JSONException error) { notice = error.getMessage(); }
            publishState(); return;
        }
        Uri document = data == null ? null : data.getData();
        if (request == EXPORT_SETTINGS) {
            String json = pendingSettingsExport; pendingSettingsExport = null;
            if (result != RESULT_OK || document == null || json == null) return;
            new Thread(() -> {
                String outcome;
                try (OutputStream output = getContentResolver().openOutputStream(document, "w")) {
                    if (output == null) { throw new java.io.IOException("No se pudo abrir el destino"); }
                    output.write(json.getBytes(StandardCharsets.UTF_8)); outcome = "Ajustes guardados en el archivo elegido";
                } catch (java.io.IOException | RuntimeException error) { outcome = "No se pudieron guardar los ajustes: " + error.getMessage(); }
                final String message = outcome;
                main.post(() -> { notice = message; publishState(); });
            }, "Oscuma-settings-export").start();
            return;
        }
        if (request == IMPORT_SETTINGS) {
            if (result != RESULT_OK || document == null) return;
            new Thread(() -> {
                try (InputStream input = getContentResolver().openInputStream(document); ByteArrayOutputStream output = new ByteArrayOutputStream()) {
                    if (input == null) { throw new java.io.IOException("No se pudo abrir el archivo"); }
                    byte[] buffer = new byte[4096];
                    for (int count; (count = input.read(buffer)) >= 0;) {
                        if (output.size() + count > 32768) throw new java.io.IOException("El archivo supera el límite de 32 KiB");
                        output.write(buffer, 0, count);
                    }
                    final String json = new String(output.toByteArray(), StandardCharsets.UTF_8);
                    main.post(() -> {
                        if (destroyed) return;
                        pendingSettingsImport = json;
                        applyPendingImport();
                        publishState();
                    });
                } catch (java.io.IOException | RuntimeException error) {
                    main.post(() -> { notice = "No se pudo leer el archivo de ajustes: " + error.getMessage(); publishState(); });
                }
            }, "Oscuma-settings-import").start();
            return;
        }
        if (request != EXPORT_RECORDING) return;
        File source = pendingExport; pendingExport = null;
        Uri target = data == null ? null : data.getData();
        if (result != RESULT_OK || target == null || source == null) return;
        new Thread(() -> {
            String outcome;
            try (InputStream input = new FileInputStream(source); OutputStream output = getContentResolver().openOutputStream(target, "w")) {
                if (output == null) { throw new java.io.IOException("No se pudo abrir el destino"); }
                byte[] buffer = new byte[65536]; for (int count; (count = input.read(buffer)) >= 0;) output.write(buffer, 0, count);
                outcome = "Grabación guardada";
            } catch (java.io.IOException | RuntimeException error) { outcome = "No se pudo guardar la grabación: " + error.getMessage(); }
            final String message = outcome;
            main.post(() -> { notice = message; if (!destroyed) Toast.makeText(this, message, Toast.LENGTH_LONG).show(); publishState(); });
        }, "Oscuma-WAV-export").start();
    }
    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (!visible || service == null) return;
        if (request == DIRECT_PERMISSION) {
            if (checkSelfPermission(WifiDirectLink.runtimePermission()) == PackageManager.PERMISSION_GRANTED) discoverDirect();
            else notice = "Sin permiso para Wi-Fi Direct; puedes usar red local o USB";
        } else if (request == MIC_PERMISSION) {
            int requested = pendingPermission.consume(service, service.consentRevision(), service.isConnected());
            if (requested >= 0) {
                if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
                    try { requestFlags(requested); } catch (RuntimeException error) { notice = error.getMessage(); }
                } else notice = "Micrófono sin permiso; puedes seguir escuchando el audio del PC";
            }
        }
        publishState();
    }
    @Override protected void onStart() {
        super.onStart(); visible = true;
        resumeAttempted = suppressResumeOnNextStart; suppressResumeOnNextStart = false;
        bound = bindService(new Intent(this, AudioService.class), binding, BIND_AUTO_CREATE);
        main.post(poll);
    }
    @Override protected void onStop() {
        visible = false; pendingPermission.clear(); main.removeCallbacks(poll);
        if (service != null) { service.observe(null); service.pauseDirectDiscovery(); }
        service = null;
        if (bound) { unbindService(binding); bound = false; }
        super.onStop();
    }
    @Override protected void onSaveInstanceState(Bundle saved) {
        saved.putString("scanMode", scanMode); // Pairing codes deliberately are not saved.
        saved.putBoolean("suppressResumeOnNextStart", suppressResumeOnNextStart);
        // Android can recreate the Activity while its system document picker is
        // open. Retain only the already-authorized export, never an arbitrary path
        // or a pairing secret, so the returned destination is still honored.
        if (pendingExport != null) saved.putString("recordingExport", pendingExport.getName());
        if (pendingSettingsExport != null) saved.putString("settingsExport", pendingSettingsExport);
        super.onSaveInstanceState(saved);
    }
    @Override protected void onDestroy() {
        destroyed = true; main.removeCallbacks(poll);
        if (web != null) { web.removeJavascriptInterface("OscumaNative"); web.stopLoading(); web.destroy(); web = null; }
        super.onDestroy();
    }
}
