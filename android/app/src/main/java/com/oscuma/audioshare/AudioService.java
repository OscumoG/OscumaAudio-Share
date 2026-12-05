package com.oscuma.audioshare;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Intent;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.os.Binder;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;

/** Keeps the user's chosen session alive without keeping the Activity on screen. */
public final class AudioService extends Service implements Session.Events {
    static final String CONNECT = "com.oscuma.audioshare.CONNECT";
    static final String CONNECT_DIRECT = "com.oscuma.audioshare.CONNECT_DIRECT";
    private static final String PAUSE = "com.oscuma.audioshare.PAUSE";
    private static final String STOP = "com.oscuma.audioshare.STOP";
    private static final String CHANNEL = "audio_session";
    private static final int NOTIFICATION = 1;
    private static final String LEVEL_PREFERENCES = "com.oscuma.audioshare.audio_levels";
    private static final String MICROPHONE_PERCENT = "microphone_percent", PLAYBACK_PERCENT = "playback_percent";
    private static final String PLAYBACK_BUFFER_SCALE = "playback_buffer_scale", PLAYBACK_LOUDNESS_MB = "playback_loudness_mb";
    interface Listener { void changed(AudioService service); }
    final class LocalBinder extends Binder { AudioService service() { return AudioService.this; } }

    private final IBinder binder = new LocalBinder();
    private final Handler main = new Handler(Looper.getMainLooper());
    private Session session;
    private Listener listener;
    private PowerManager.WakeLock wakeLock;
    private boolean connected;
    private int localFlags, activeFlags;
    private long consentRevision;
    private String message = "Desconectado", echoInfo = "", address = "";
    private boolean echoRequested;
    private AudioLevels levels = new AudioLevels();
    private AudioSharePlaybackOptions playbackOptions = new AudioSharePlaybackOptions();
    private String playbackInfo = "";
    private Object playbackSessionToken;
    private WifiDirectLink directLink;
    private ConnectionMode connectionMode = ConnectionMode.LAN;
    private boolean directForeground;
    private AndroidPreferences preferences;
    private PeerStore peerStore;
    private RememberedPeer rememberedPeer, connectingPeer, authenticatedPeer;
    private int pendingRestoreFlags = -1;
    private String pairingProblem = "";
    private final DeviceAudioOptions deviceOptions = new DeviceAudioOptions();
    private volatile AudioQualitySettings microphoneQuality = AudioQualitySettings.defaults();
    private final AudioProcessingOptions processing = new AudioProcessingOptions();
    private AndroidAudioTelemetry telemetry = new AndroidAudioTelemetry();
    private RecordingController recording;
    private long idleSince;
    private final Runnable idleCheck = new Runnable() {
        @Override public void run() {
            if (session != null && localFlags == 0) {
                if (idleSince == 0) idleSince = android.os.SystemClock.elapsedRealtime();
                int minutes = preferences.number("idleTimeoutMinutes");
                if (minutes > 0 && android.os.SystemClock.elapsedRealtime() - idleSince >= minutes * 60000L)
                    finish("Desconectado por inactividad del audio");
            } else idleSince = 0;
            main.postDelayed(this, 1000);
        }
    };

    @Override public void onCreate() {
        super.onCreate();
        levels = loadAudioLevels(this);
        playbackOptions = loadPlaybackOptions(this);
        preferences = new AndroidPreferences(this);
        peerStore = new AndroidPeerStore(this);
        rememberedPeer = peerStore.load();
        pairingProblem = peerStore.problem();
        recording = new RecordingController(this);
        applyPreferenceValues(null);
        if (!preferences.loadProblem().isEmpty()) message = preferences.loadProblem();
        main.postDelayed(idleCheck, 1000);
        directLink = new WifiDirectLink(this, this::directChanged);
        NotificationChannel channel = new NotificationChannel(CHANNEL, "Sesión de audio", NotificationManager.IMPORTANCE_LOW);
        channel.setDescription("Conexión de audio con el PC y botón para detenerla");
        getSystemService(NotificationManager.class).createNotificationChannel(channel);
        wakeLock = getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "OscumaAudio:stream");
        wakeLock.setReferenceCounted(false);
    }

    @Override public IBinder onBind(Intent intent) { return binder; }
    void observe(Listener listener) {
        this.listener = listener;
        if (listener != null) { restoreChannelsWhenVisible(); listener.changed(this); }
    }
    boolean isRunning() { return session != null; }
    boolean isConnected() { return connected; }
    int localFlags() { return localFlags; }
    int activeFlags() { return activeFlags; }
    long consentRevision() { return consentRevision; }
    String message() { return message; }
    String echoInfo() { return echoInfo; }
    String playbackInfo() { return playbackInfo; }
    String address() { return address; }
    boolean echoRequested() { return preferences.flag("echoCancellation"); }
    AndroidPreferences preferences() { return preferences; }
    RememberedPeer rememberedPeer() { return rememberedPeer; }
    String pairingProblem() { return pairingProblem; }
    private static String modeName(ConnectionMode value) {
        return value == ConnectionMode.LAN ? "lan" : value == ConnectionMode.USB_ADB ? "usb" : "wifiDirect";
    }
    String rememberedCode(String host, int port, ConnectionMode mode) {
        if (rememberedPeer == null || !rememberedPeer.matchesEndpoint(host, port, modeName(mode)))
            throw new IllegalArgumentException("Escanea o introduce el código para emparejar este PC");
        return rememberedPeer.code;
    }
    /** Called only by a visible Activity; nothing starts on boot or a service restart. */
    Intent rememberedConnectIntent() {
        if (listener == null || session != null || rememberedPeer == null || !rememberedPeer.resumeOnOpen) return null;
        ConnectionMode mode = "usb".equals(rememberedPeer.mode) ? ConnectionMode.USB_ADB
                : "wifiDirect".equals(rememberedPeer.mode) ? ConnectionMode.WIFI_DIRECT : ConnectionMode.LAN;
        if (mode == ConnectionMode.WIFI_DIRECT && !directLink.snapshot().ready) return null;
        return new Intent(this, AudioService.class).setAction(CONNECT).putExtra("host", rememberedPeer.host)
                .putExtra("port", rememberedPeer.port).putExtra("code", rememberedPeer.code).putExtra("mode", mode.ordinal());
    }
    private void saveRemembered(RememberedPeer peer) {
        if (peerStore.save(peer)) { rememberedPeer = peer; pairingProblem = ""; return; }
        pairingProblem = peerStore.problem();
        // A failed save must not leave older, enabled channels waiting to resume.
        peerStore.clear(); rememberedPeer = null;
    }
    private void rememberChannels(int flags) {
        if (authenticatedPeer == null) return;
        authenticatedPeer = authenticatedPeer.withChannels(flags);
        saveRemembered(authenticatedPeer);
    }
    private void disableRememberedResume() {
        pendingRestoreFlags = -1;
        if (rememberedPeer != null) saveRemembered(rememberedPeer.disconnected());
    }
    void forgetPairing() {
        disconnect();
        boolean removed = peerStore.clear(); rememberedPeer = null;
        pairingProblem = removed ? "" : peerStore.problem();
        message = "PC olvidado. Escanea su código para volver a emparejarlo.";
        publish();
    }
    AudioQualitySettings activeMicQuality() { return session == null || (session.snapshot().effective & Protocol.MIC_FLAG) == 0 ? null : session.activeMicQuality(); }
    boolean opusNegotiated() { return session != null && session.opusNegotiated(); }
    String activeDesktopCodec() { return session == null ? null : session.activeDesktopCodec(); }
    SessionStatistics.Snapshot statistics() { return session == null ? null : session.statistics(); }
    AndroidAudioTelemetry telemetry() { return telemetry; }
    RecordingController recording() { return recording; }
    void applySettings(org.json.JSONObject candidate) throws org.json.JSONException, java.io.IOException {
        org.json.JSONObject previous = preferences.snapshot();
        if (!previous.getJSONObject("micQuality").toString().equals(candidate.getJSONObject("micQuality").toString())
                && (localFlags & Protocol.MIC_FLAG) != 0)
            throw new IllegalStateException("Apaga Compartir micrófono antes de cambiar su códec o calidad");
        if (AndroidPreferences.routeChanged(previous, candidate) && (localFlags & Protocol.MIC_FLAG) != 0)
            throw new IllegalStateException("Apaga Compartir micrófono antes de cambiar su dispositivo, fuente o efectos del teléfono");
        if (AndroidPreferences.playbackRouteChanged(previous, candidate) && (localFlags & Protocol.DESKTOP_FLAG) != 0)
            throw new IllegalStateException("Apaga Recibir audio antes de cambiar la salida o el búfer; el micrófono puede seguir activo");
        if (session != null && (!previous.get("port").equals(candidate.get("port"))
                || !previous.get("host").equals(candidate.get("host"))
                || !previous.get("connectionMode").equals(candidate.get("connectionMode"))))
            throw new IllegalStateException("Desconecta la sesión antes de cambiar sus datos de conexión");
        if (!previous.get("inputDeviceId").equals(candidate.get("inputDeviceId")))
            AndroidDeviceCatalog.find(this, Integer.parseInt(candidate.getString("inputDeviceId")), true);
        if (!previous.get("outputDeviceId").equals(candidate.get("outputDeviceId")))
            AndroidDeviceCatalog.find(this, Integer.parseInt(candidate.getString("outputDeviceId")), false);
        if (!previous.get("microphoneSource").equals(candidate.get("microphoneSource"))
                && "unprocessed".equals(candidate.getString("microphoneSource")) && !AndroidAudio.hasUnprocessedSource(this))
            throw new IllegalArgumentException("Este teléfono no anuncia una fuente de micrófono sin procesar");
        boolean leavingDirect = "wifiDirect".equals(previous.getString("connectionMode"))
                && !"wifiDirect".equals(candidate.getString("connectionMode"));
        boolean connectionChanged = !previous.get("host").equals(candidate.get("host"))
                || !previous.get("port").equals(candidate.get("port"))
                || !previous.get("connectionMode").equals(candidate.get("connectionMode"));
        preferences.apply(candidate);
        applyPreferenceValues(previous);
        if (connectionChanged) disableRememberedResume();
        // Switching the visible transport also closes our prepared P2P group
        // and foreground notification; it must not become an invisible link.
        if (leavingDirect) disconnectDirect();
        else publish();
    }
    private void applyPreferenceValues(org.json.JSONObject previous) {
        levels.set(preferences.number("microphonePercent"), preferences.number("playbackPercent"));
        playbackOptions.set(preferences.number("bufferScale"), preferences.number("loudnessGainMb"));
        deviceOptions.set(preferences.deviceOptions());
        org.json.JSONObject current = preferences.snapshot();
        if (previous == null || !String.valueOf(previous.opt("micQuality")).equals(String.valueOf(current.opt("micQuality"))))
            microphoneQuality = preferences.micQuality();
        // Equal settings retain DSP objects and filter history across theme/level/device edits.
        if (previous == null || !String.valueOf(previous.opt("mic")).equals(String.valueOf(current.opt("mic"))))
            processing.setMic(preferences.dsp("mic"));
        if (previous == null || !String.valueOf(previous.opt("desktop")).equals(String.valueOf(current.opt("desktop"))))
            processing.setDesktop(preferences.dsp("desktop"));
    }
    ConnectionMode connectionMode() { return connectionMode; }
    boolean keepsDirectLink() { return directForeground; }
    WifiDirectLink.Snapshot directLink() { return directLink.snapshot(); }
    void discoverDirect() { if (session == null) directLink.discover(); }
    void disconnectDirect() {
        if (rememberedPeer != null && "wifiDirect".equals(rememberedPeer.mode)) disableRememberedResume();
        if (session != null && connectionMode == ConnectionMode.WIFI_DIRECT) finish("Enlace Wi-Fi Direct cerrado");
        directForeground = false;
        directLink.disconnect();
        if (session == null) { stopForeground(STOP_FOREGROUND_REMOVE); stopSelf(); }
        publish();
    }
    void pauseDirectDiscovery() { directLink.pauseDiscovery(); }
    private void directChanged(WifiDirectLink.Snapshot link) {
        if (session != null && connectionMode == ConnectionMode.WIFI_DIRECT && !link.ready)
            finish("Se perdió el enlace Wi-Fi Direct: " + link.message);
        else if (session == null && directForeground && !link.busy && !link.ready)
            finish(link.message);
        else publish();
    }
    AudioLevels.Snapshot audioLevels() { return levels.snapshot(); }
    AudioSharePlaybackOptions.Snapshot playbackOptions() { return playbackOptions.snapshot(); }

    static AudioLevels loadAudioLevels(Context context) {
        java.util.Map<String, ?> saved = context.getSharedPreferences(LEVEL_PREFERENCES, MODE_PRIVATE).getAll();
        return AudioLevels.fromSaved(saved.get(MICROPHONE_PERCENT), saved.get(PLAYBACK_PERCENT));
    }

    static AudioSharePlaybackOptions loadPlaybackOptions(Context context) {
        java.util.Map<String, ?> saved = context.getSharedPreferences(LEVEL_PREFERENCES, MODE_PRIVATE).getAll();
        return AudioSharePlaybackOptions.fromSaved(saved.get(PLAYBACK_BUFFER_SCALE), saved.get(PLAYBACK_LOUDNESS_MB));
    }

    /** Preferences only. Buffer changes take effect at the next speaker open. */
    void setPlaybackOptions(int bufferScale, int loudnessGainMb) {
        playbackOptions.set(bufferScale, loudnessGainMb);
        getSharedPreferences(LEVEL_PREFERENCES, MODE_PRIVATE).edit()
                .putInt(PLAYBACK_BUFFER_SCALE, bufferScale).putInt(PLAYBACK_LOUDNESS_MB, loudnessGainMb).apply();
        if (listener != null) listener.changed(this);
    }

    private void playbackChanged(Object token, String info) {
        main.post(() -> {
            // A closing worker from an old connection must not overwrite a new session.
            if (session == null || playbackSessionToken != token) return;
            playbackInfo = info;
            if (listener != null) listener.changed(this);
        });
    }

    /** Called on the UI thread. Audio workers apply the snapshot on their next block. */
    void setAudioLevels(int microphonePercent, int playbackPercent) {
        levels.set(microphonePercent, playbackPercent);
        SharedPreferences.Editor editor = getSharedPreferences(LEVEL_PREFERENCES, MODE_PRIVATE).edit();
        editor.putInt(MICROPHONE_PERCENT, microphonePercent).putInt(PLAYBACK_PERCENT, playbackPercent).apply();
        // Level edits neither restart/promote the session nor spam its foreground notification.
        if (listener != null) listener.changed(this);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null) { finish("Sesión detenida por Android"); return START_NOT_STICKY; }
        if (STOP.equals(intent.getAction())) { disconnect(); return START_NOT_STICKY; }
        if (PAUSE.equals(intent.getAction())) {
            setFlags(0);
            if (session == null && !directForeground) stopSelf(startId);
            return START_NOT_STICKY;
        }
        if (CONNECT_DIRECT.equals(intent.getAction())) {
            prepareDirect(intent.getStringExtra("peer"));
            return START_NOT_STICKY;
        }
        if (!CONNECT.equals(intent.getAction())) return START_NOT_STICKY;
        if (session != null) { promote(localFlags); return START_NOT_STICKY; }
        try {
            // The connecting/idle peer is a network-connected external device, not a microphone.
            // A microphone foreground type is added only by setFlags from the visible Activity.
            promote(0);
            connectionMode = ConnectionMode.fromId(intent.getIntExtra("mode", ConnectionMode.LAN.ordinal()));
            // Resolve again in the service: a stale Activity/IP cannot route a
            // P2P session through LAN after its selected link has disappeared.
            address = connectionMode.serverAddress(intent.getStringExtra("host"), directLink.snapshot().serverAddress);
            connectingPeer = new RememberedPeer(address, intent.getIntExtra("port", Protocol.DEFAULT_PORT),
                    modeName(connectionMode), intent.getStringExtra("code"), 0, true);
            authenticatedPeer = null; pendingRestoreFlags = -1;
            echoRequested = preferences.flag("echoCancellation");
            // Retiring audio workers may close after the user starts another
            // session. Keep their native route/effect reports in their own object.
            telemetry = new AndroidAudioTelemetry(); idleSince = android.os.SystemClock.elapsedRealtime();
            Object token = new Object();
            playbackSessionToken = token;
            playbackInfo = "";
            Session next = new Session(address, intent.getIntExtra("port", Protocol.DEFAULT_PORT),
                    connectingPeer.code, echoRequested,
                    new AndroidAudio(this, levels, playbackOptions, deviceOptions, processing, telemetry, recording,
                            info -> playbackChanged(token, info)), this, () -> microphoneQuality);
            consentRevision++;
            session = next; connected = false; localFlags = activeFlags = 0;
            message = "Conectando y verificando identidad…";
            echoInfo = echoRequested ? "Reducción de eco solicitada; pendiente de abrir el micrófono" : "Reducción de eco desactivada";
            publish(); next.start();
        } catch (Exception e) { finish("No se pudo conectar: " + e.getMessage()); }
        return START_NOT_STICKY; // Restoring a remembered session requires reopening the visible app.
    }

    private void prepareDirect(String address) {
        // CONNECT_DIRECT is explicitly started from the visible Enlazar PC
        // button. Its foreground type is connectedDevice only: no Session,
        // microphone permission, capture device or audio flag is opened here.
        if (session != null) { promote(localFlags); return; }
        try {
            WifiDirectLink.Snapshot link = directLink.snapshot();
            boolean alreadyPreparing = directForeground && (link.ready || (link.busy && !link.searching));
            directForeground = true;
            promote(0);
            if (alreadyPreparing) return;
            if (link.ready || (link.busy && !link.searching))
                throw new IllegalStateException("Espera a que termine la operación Wi-Fi Direct anterior");
            WifiDirectLink.Peer selected = null;
            for (WifiDirectLink.Peer peer : link.peers)
                if (peer.address.equalsIgnoreCase(address)) { selected = peer; break; }
            if (selected == null) throw new IllegalArgumentException("El PC seleccionado ya no está disponible; vuelve a buscarlo");
            connectionMode = ConnectionMode.WIFI_DIRECT;
            message = "Wi-Fi Direct · audio apagado";
            directLink.connect(selected);
        } catch (RuntimeException e) { finish("No se pudo preparar Wi-Fi Direct: " + e.getMessage()); }
    }

    /** Called on the main thread only, from an on-screen control after runtime permission. */
    void setFlags(int flags) {
        pendingRestoreFlags = -1;
        // A queued notification Pause can arrive while a remembered connection
        // is still authenticating, or after Android recreated an idle service.
        if (flags == 0 && !connected && rememberedPeer != null)
            saveRemembered(rememberedPeer.withChannels(0));
        applyFlags(flags, true);
    }
    private void applyFlags(int flags, boolean rememberChoice) {
        // Even a repeat pause(0) is a new user decision. It invalidates an older
        // microphone permission dialog before that dialog can enable capture.
        consentRevision++;
        flags &= 3;
        if (!connected || session == null) return;
        if ((flags & Protocol.MIC_FLAG) != 0 && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
            throw new SecurityException("Autoriza el micrófono antes de activarlo");
        // Apply reductions even if Android rejects a subsequent foreground-type promotion.
        int retained = localFlags & flags;
        if (retained != localFlags) {
            session.setFlags(retained);
            localFlags = retained;
            activeFlags &= retained;
            recording.flagsChanged(retained);
            if (rememberChoice) rememberChannels(retained);
        }
        // Validate capabilities before promoting Android's foreground types or publishing new consent.
        session.validateFlags(flags);
        promote(flags);
        session.setFlags(flags);
        localFlags = flags;
        if (rememberChoice) rememberChannels(flags);
        if ((flags & Protocol.MIC_FLAG) == 0) echoInfo = "";
        if ((flags & Protocol.DESKTOP_FLAG) == 0) playbackInfo = "";
        recording.flagsChanged(flags);
        if (flags != 0 && !wakeLock.isHeld()) wakeLock.acquire();
        if (flags == 0 && wakeLock.isHeld()) wakeLock.release();
        publish();
    }

    private void restoreChannelsWhenVisible() {
        if (!connected || session == null || listener == null || authenticatedPeer == null || pendingRestoreFlags < 0) return;
        int wanted = pendingRestoreFlags; pendingRestoreFlags = -1;
        boolean microphoneGranted = checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
        int allowed = authenticatedPeer.withChannels(wanted).permittedFlags(true, true, microphoneGranted);
        try {
            applyFlags(allowed, false);
            if ((wanted & Protocol.MIC_FLAG) != 0 && !microphoneGranted)
                message = "PC recordado conectado. Autoriza el micrófono para volver a activarlo.";
            else message = allowed == 0 ? "PC recordado conectado · audio pausado"
                    : "PC recordado conectado · canales anteriores restaurados";
        } catch (RuntimeException error) {
            message = "PC recordado conectado. Activa los canales para continuar: " + error.getMessage();
        }
    }

    void disconnect() {
        disableRememberedResume();
        finish("Desconectado");
        directLink.disconnect();
    }

    private void finish(String reason) {
        consentRevision++;
        boolean releaseDirect = directForeground || connectionMode == ConnectionMode.WIFI_DIRECT;
        directForeground = false;
        Session previous = session; session = null;
        connectingPeer = authenticatedPeer = null; pendingRestoreFlags = -1;
        playbackSessionToken = null;
        recording.stop();
        telemetry = new AndroidAudioTelemetry();
        if (previous != null) previous.stop();
        connected = false; localFlags = activeFlags = 0;
        message = reason; echoInfo = ""; playbackInfo = "";
        if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
        if (releaseDirect) directLink.disconnect();
        publish();
    }

    private void promote(int flags) {
        if (Build.VERSION.SDK_INT >= 29) {
            int types = ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE;
            if ((flags & Protocol.DESKTOP_FLAG) != 0) types |= ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK;
            if (Build.VERSION.SDK_INT >= 30 && (flags & Protocol.MIC_FLAG) != 0)
                types |= ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE;
            startForeground(NOTIFICATION, notification(flags), types);
        } else startForeground(NOTIFICATION, notification(flags));
    }

    private Notification notification(int flags) {
        Intent open = new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP);
        PendingIntent show = PendingIntent.getActivity(this, 0, open, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        PendingIntent pause = PendingIntent.getService(this, 2, new Intent(this, AudioService.class).setAction(PAUSE),
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 1, new Intent(this, AudioService.class).setAction(STOP),
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        String text = session == null ? (directForeground ? "Wi-Fi Direct · audio apagado" : "Conectando con tu PC")
                : flags == 0 ? "Conectado · audio pausado" :
                "Micrófono: " + ((flags & 1) != 0 ? "habilitado" : "apagado") +
                " · Audio PC: " + ((flags & 2) != 0 ? "habilitado" : "apagado");
        Notification.Builder result = new Notification.Builder(this, CHANNEL)
                .setSmallIcon(android.R.drawable.ic_btn_speak_now)
                .setContentTitle("OscumaAudio Share")
                .setContentText(text).setContentIntent(show).setOngoing(true).setOnlyAlertOnce(true)
                .addAction(new Notification.Action.Builder(null, "Desconectar", stop).build());
        if (session != null && flags != 0) {
            result.addAction(new Notification.Action.Builder(null, "Pausar audio", pause).build());
        }
        if (session == null && directForeground) {
            result.setStyle(new Notification.BigTextStyle().bigText(text + "\n" + directLink.snapshot().message));
        }
        return result.build();
    }

    private void publish() {
        if (listener != null) listener.changed(this);
        if (session != null || directForeground) getSystemService(NotificationManager.class).notify(NOTIFICATION, notification(localFlags));
    }

    @Override public void connected(Session source) { main.post(() -> {
        if (session != source) return;
        connected = true;
        if (connectingPeer != null) {
            authenticatedPeer = RememberedPeer.authenticated(connectingPeer.host, connectingPeer.port,
                    connectingPeer.mode, connectingPeer.code, rememberedPeer);
            connectingPeer = null;
            pendingRestoreFlags = authenticatedPeer.flags;
            saveRemembered(authenticatedPeer);
        }
        message = "Conectado · activa una o ambas direcciones";
        restoreChannelsWhenVisible();
        publish();
    }); }
    @Override public void state(Session source, int flags) { main.post(() -> {
        if (session != source) return;
        activeFlags = source.snapshot().effective;
        recording.flagsChanged(activeFlags);
        if ((activeFlags & Protocol.MIC_FLAG) == 0) echoInfo = "";
        if ((activeFlags & Protocol.DESKTOP_FLAG) == 0) playbackInfo = "";
        message = activeFlags == 3 ? "Micrófono y audio del PC activos simultáneamente" : "Conectado";
        publish();
    }); }
    @Override public void audioInfo(Session source, String info) { main.post(() -> {
        if (session != source) return;
        echoInfo = info; publish();
    }); }
    @Override public void ended(Session source, String reason) { main.post(() -> {
        if (session != source) return;
        finish(reason);
    }); }
    @Override public void onTaskRemoved(Intent rootIntent) {
        // The notification remains the explicit Pause/Disconnect control after
        // the user removes the Activity from Recents. Android may still stop us.
        super.onTaskRemoved(rootIntent);
    }
    @Override public void onDestroy() {
        listener = null;
        main.removeCallbacks(idleCheck);
        recording.stop();
        if (session != null) session.stop();
        session = null;
        playbackSessionToken = null;
        directForeground = false;
        directLink.close();
        if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
        super.onDestroy();
    }
}
