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

/** Keeps an explicitly started session alive across screen lock and Activity recreation. */
public final class AudioService extends Service implements Session.Events {
    static final String CONNECT = "com.oscuma.audioshare.CONNECT";
    static final String CONNECT_DIRECT = "com.oscuma.audioshare.CONNECT_DIRECT";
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
    private String message = "Desconectado", echoInfo = "", address = "";
    private boolean echoRequested;
    private AudioLevels levels = new AudioLevels();
    private AudioSharePlaybackOptions playbackOptions = new AudioSharePlaybackOptions();
    private String playbackInfo = "";
    private Object playbackSessionToken;
    private WifiDirectLink directLink;
    private ConnectionMode connectionMode = ConnectionMode.LAN;
    private boolean directForeground;

    @Override public void onCreate() {
        super.onCreate();
        levels = loadAudioLevels(this);
        playbackOptions = loadPlaybackOptions(this);
        directLink = new WifiDirectLink(this, this::directChanged);
        NotificationChannel channel = new NotificationChannel(CHANNEL, "Sesión de audio", NotificationManager.IMPORTANCE_LOW);
        channel.setDescription("Conexión de audio con el PC y botón para detenerla");
        getSystemService(NotificationManager.class).createNotificationChannel(channel);
        wakeLock = getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "OscumaAudio:stream");
        wakeLock.setReferenceCounted(false);
    }

    @Override public IBinder onBind(Intent intent) { return binder; }
    void observe(Listener listener) { this.listener = listener; if (listener != null) listener.changed(this); }
    boolean isRunning() { return session != null; }
    boolean isConnected() { return connected; }
    int localFlags() { return localFlags; }
    int activeFlags() { return activeFlags; }
    String message() { return message; }
    String echoInfo() { return echoInfo; }
    String playbackInfo() { return playbackInfo; }
    String address() { return address; }
    boolean echoRequested() { return echoRequested; }
    ConnectionMode connectionMode() { return connectionMode; }
    boolean keepsDirectLink() { return directForeground; }
    WifiDirectLink.Snapshot directLink() { return directLink.snapshot(); }
    void discoverDirect() { if (session == null) directLink.discover(); }
    void disconnectDirect() {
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
        if (intent == null || STOP.equals(intent.getAction())) { disconnect(); return START_NOT_STICKY; }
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
            echoRequested = intent.getBooleanExtra("echo", false);
            Object token = new Object();
            playbackSessionToken = token;
            playbackInfo = "";
            Session next = new Session(address, intent.getIntExtra("port", Protocol.DEFAULT_PORT),
                    intent.getStringExtra("code"), echoRequested,
                    new AndroidAudio(this, levels, playbackOptions, info -> playbackChanged(token, info)), this);
            session = next; connected = false; localFlags = activeFlags = 0;
            message = "Conectando y verificando identidad…";
            echoInfo = echoRequested ? "Reducción de eco solicitada; pendiente de abrir el micrófono" : "Reducción de eco desactivada";
            publish(); next.start();
        } catch (Exception e) { finish("No se pudo conectar: " + e.getMessage()); }
        return START_NOT_STICKY; // Never restart microphone capture after process death.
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
        }
        // Fail closed: Android must authorize the FGS type before a new audio bit is enabled.
        promote(flags);
        localFlags = flags;
        session.setFlags(flags);
        if (flags != 0 && !wakeLock.isHeld()) wakeLock.acquire();
        if (flags == 0 && wakeLock.isHeld()) wakeLock.release();
        publish();
    }

    void disconnect() {
        finish("Desconectado");
        directLink.disconnect();
    }

    private void finish(String reason) {
        boolean releaseDirect = directForeground || connectionMode == ConnectionMode.WIFI_DIRECT;
        directForeground = false;
        Session previous = session; session = null;
        playbackSessionToken = null;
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
        if (session == null && directForeground)
            result.setStyle(new Notification.BigTextStyle().bigText(text + "\n" + directLink.snapshot().message));
        return result.build();
    }

    private void publish() {
        if (listener != null) listener.changed(this);
        if (session != null || directForeground) getSystemService(NotificationManager.class).notify(NOTIFICATION, notification(localFlags));
    }

    @Override public void connected(Session source) { main.post(() -> {
        if (session != source) return;
        connected = true; message = "Conectado · activa una o ambas direcciones"; publish();
    }); }
    @Override public void state(Session source, int flags) { main.post(() -> {
        if (session != source) return;
        activeFlags = source.snapshot().effective;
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
    @Override public void onTaskRemoved(Intent rootIntent) { disconnect(); super.onTaskRemoved(rootIntent); }
    @Override public void onDestroy() {
        listener = null;
        if (session != null) session.stop();
        session = null;
        playbackSessionToken = null;
        directForeground = false;
        directLink.close();
        if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
        super.onDestroy();
    }
}
