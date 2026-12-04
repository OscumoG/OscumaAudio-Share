package com.oscuma.audioshare;

import android.Manifest;
import android.app.Activity;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.text.InputType;
import android.widget.*;

public final class MainActivity extends Activity implements AudioService.Listener {
    private static final int MIC_PERMISSION = 20, NOTIFICATION_PERMISSION = 21;
    private EditText host, port, code;
    private Button connect, both, resetLevels;
    private Switch mic, receive, echo;
    private SeekBar microphoneGain, playbackVolume;
    private TextView status, micStatus, audioStatus, echoStatus, microphoneGainLabel, playbackVolumeLabel;
    private AudioService service;
    private boolean bound, updating, visible;
    private int pendingPermissionFlags = -1;

    private final ServiceConnection binding = new ServiceConnection() {
        @Override public void onServiceConnected(ComponentName name, IBinder binder) {
            if (!visible) return;
            service = ((AudioService.LocalBinder) binder).service(); service.observe(MainActivity.this);
        }
        @Override public void onServiceDisconnected(ComponentName name) { service = null; renderDisconnected(); }
    };

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        LinearLayout root = new LinearLayout(this); root.setOrientation(LinearLayout.VERTICAL);
        int p = (int) (20 * getResources().getDisplayMetrics().density); root.setPadding(p, p, p, p);
        ScrollView scroll = new ScrollView(this); scroll.addView(root);
        TextView title = label(root, "OscumaAudio Share"); title.setTextSize(25);
        label(root, "Windows + Android · v0.1.0-alpha.4");
        label(root, "Dirección IP del PC");
        host = new EditText(this); host.setSingleLine(true); host.setHint("192.168.1.100");
        host.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS); root.addView(host);
        host.setText(getPreferences(MODE_PRIVATE).getString("host", ""));
        label(root, "Puerto TCP");
        port = new EditText(this); port.setSingleLine(true); port.setInputType(InputType.TYPE_CLASS_NUMBER);
        port.setText(getPreferences(MODE_PRIVATE).getString("port", String.valueOf(Protocol.DEFAULT_PORT))); root.addView(port);
        label(root, "Código de emparejamiento");
        code = new EditText(this); code.setSingleLine(true); code.setSaveEnabled(false);
        code.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD); root.addView(code);
        echo = new Switch(this); echo.setText("Intentar reducción de eco del dispositivo");
        echo.setChecked(getPreferences(MODE_PRIVATE).getBoolean("echo", false)); root.addView(echo);
        echoStatus = label(root, AndroidAudio.hasEchoCanceler()
                ? "Efecto de eco detectado; su eficacia depende del teléfono"
                : "Este teléfono no anuncia reducción de eco; usa auriculares");
        connect = new Button(this); connect.setText("Conectar"); root.addView(connect);
        both = new Button(this); both.setText("Activar micrófono + audio del PC"); root.addView(both);
        mic = new Switch(this); mic.setSaveEnabled(false); mic.setText("Compartir mi micrófono"); root.addView(mic);
        micStatus = label(root, "Micrófono: apagado");
        AudioLevels.Snapshot savedLevels = AudioService.loadAudioLevels(this).snapshot();
        microphoneGainLabel = label(root, "");
        microphoneGain = levelSlider(root, "Ganancia del micrófono", AudioLevels.MAX_MICROPHONE_PERCENT,
                savedLevels.microphonePercent);
        receive = new Switch(this); receive.setSaveEnabled(false); receive.setText("Recibir audio del PC"); root.addView(receive);
        audioStatus = label(root, "Audio del PC: apagado");
        playbackVolumeLabel = label(root, "");
        playbackVolume = levelSlider(root, "Volumen del audio del PC", AudioLevels.MAX_PLAYBACK_PERCENT,
                savedLevels.playbackPercent);
        resetLevels = new Button(this); resetLevels.setText("Restablecer niveles al 100 %"); root.addView(resetLevels);
        updateLevelLabels();
        label(root, "Los niveles se pueden ajustar sin desconectar. Una ganancia superior al 100 % puede distorsionar una voz fuerte.");
        label(root, "Poner el micrófono al 0 % silencia la señal; usa su interruptor para detener la captura.");
        status = label(root, "Desconectado");
        label(root, "Puedes usar ambas direcciones a la vez. Cada una también debe estar habilitada en Windows.");
        label(root, "La sesión continúa con la pantalla bloqueada. Detén el audio desde aquí o desde la notificación.");
        label(root, "Usa auriculares para evitar eco acústico. En Windows, la voz usa la entrada OscumaAudio Microphone; el audio del PC se captura directamente, sin salida virtual.");
        mic.setOnCheckedChangeListener((button, checked) -> { if (!updating) requestFlags(checkboxFlags()); });
        receive.setOnCheckedChangeListener((button, checked) -> { if (!updating) requestFlags(checkboxFlags()); });
        both.setOnClickListener(v -> requestFlags(3));
        resetLevels.setOnClickListener(v -> {
            if (service != null) service.setAudioLevels(AudioLevels.DEFAULT_PERCENT, AudioLevels.DEFAULT_PERCENT);
        });
        connect.setOnClickListener(v -> { if (service != null && service.isRunning()) service.disconnect(); else begin(); });
        setContentView(scroll); renderDisconnected();
    }

    private TextView label(LinearLayout root, String text) {
        TextView view = new TextView(this); view.setText(text); view.setPadding(0, 12, 0, 4); root.addView(view); return view;
    }
    private SeekBar levelSlider(LinearLayout root, String description, int maximum, int value) {
        SeekBar slider = new SeekBar(this);
        slider.setMax(maximum); slider.setProgress(value); slider.setSaveEnabled(false);
        slider.setContentDescription(description);
        slider.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int progress, boolean fromUser) {
                if (updating || !fromUser || service == null) return;
                service.setAudioLevels(microphoneGain.getProgress(), playbackVolume.getProgress());
            }
            @Override public void onStartTrackingTouch(SeekBar bar) { }
            @Override public void onStopTrackingTouch(SeekBar bar) { }
        });
        root.addView(slider);
        return slider;
    }
    private void updateLevelLabels() {
        microphoneGainLabel.setText("Ganancia del micrófono: " + microphoneGain.getProgress() + " %");
        playbackVolumeLabel.setText("Volumen del audio del PC: " + playbackVolume.getProgress() + " %");
    }
    private int checkboxFlags() { return (mic.isChecked() ? 1 : 0) | (receive.isChecked() ? 2 : 0); }

    private void begin() {
        if (service == null || !visible) return;
        try {
            String address = host.getText().toString().trim();
            int number = Integer.parseInt(port.getText().toString().trim());
            String pair = code.getText().toString().trim();
            if (address.isEmpty() || number < 1024 || number > 65535) throw new IllegalArgumentException("IP o puerto inválido");
            if (!pair.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}")) throw new IllegalArgumentException("Código de emparejamiento inválido");
            getPreferences(MODE_PRIVATE).edit().putString("host", address).putString("port", String.valueOf(number))
                    .putBoolean("echo", echo.isChecked()).apply();
            Intent intent = new Intent(this, AudioService.class).setAction(AudioService.CONNECT)
                    .putExtra("host", address).putExtra("port", number).putExtra("code", pair).putExtra("echo", echo.isChecked());
            startForegroundService(intent); status.setText("Conectando…"); connect.setEnabled(false);
            if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
                requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATION_PERMISSION);
        } catch (Exception e) { status.setText(e.getMessage()); }
    }

    private void requestFlags(int flags) {
        if (service == null || !service.isConnected() || !visible) return;
        if ((flags & 1) != 0 && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            // Listening does not depend on granting microphone access.
            pendingPermissionFlags = flags;
            try { service.setFlags(flags & ~1); } catch (Exception e) { status.setText(e.getMessage()); }
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, MIC_PERMISSION);
            return;
        }
        pendingPermissionFlags = -1;
        try { service.setFlags(flags); }
        catch (Exception e) { changed(service); status.setText("No se pudo activar: " + e.getMessage()); }
    }

    @Override public void changed(AudioService source) {
        if (service != source) return;
        boolean running = source.isRunning(), ready = source.isConnected();
        updating = true;
        mic.setChecked((source.localFlags() & 1) != 0); receive.setChecked((source.localFlags() & 2) != 0);
        AudioLevels.Snapshot levels = source.audioLevels();
        microphoneGain.setProgress(levels.microphonePercent); playbackVolume.setProgress(levels.playbackPercent);
        if (running) echo.setChecked(source.echoRequested());
        updating = false;
        updateLevelLabels();
        microphoneGain.setEnabled(true); playbackVolume.setEnabled(true); resetLevels.setEnabled(true);
        host.setEnabled(!running); port.setEnabled(!running); code.setEnabled(!running); echo.setEnabled(!running);
        mic.setEnabled(ready); receive.setEnabled(ready); both.setEnabled(ready && source.localFlags() != 3);
        connect.setEnabled(true); connect.setText(running ? (ready ? "Desconectar" : "Cancelar") : "Conectar");
        micStatus.setText("Micrófono: " + direction(source, 1));
        audioStatus.setText("Audio del PC: " + direction(source, 2));
        status.setText(source.message());
        if (!source.echoInfo().isEmpty()) echoStatus.setText(source.echoInfo());
        if (!running) pendingPermissionFlags = -1;
    }

    private String direction(AudioService source, int flag) {
        if ((source.localFlags() & flag) == 0) return "apagado";
        return (source.activeFlags() & flag) != 0 ? "activo" : "habilitado · esperando permiso en Windows";
    }
    private void renderDisconnected() {
        if (connect == null) return;
        updating = true; mic.setChecked(false); receive.setChecked(false); updating = false;
        mic.setEnabled(false); receive.setEnabled(false); both.setEnabled(false); connect.setEnabled(service != null);
        microphoneGain.setEnabled(service != null); playbackVolume.setEnabled(service != null); resetLevels.setEnabled(service != null);
        host.setEnabled(true); port.setEnabled(true); code.setEnabled(true); echo.setEnabled(true);
        connect.setText("Conectar"); status.setText("Desconectado");
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request != MIC_PERMISSION) return;
        int requested = pendingPermissionFlags; pendingPermissionFlags = -1;
        if (service == null || !service.isConnected() || !visible || requested < 0) return;
        if (results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) requestFlags(requested);
        else { changed(service); status.setText("Micrófono sin permiso; puedes seguir escuchando el audio del PC"); }
    }
    @Override protected void onStart() {
        super.onStart(); visible = true;
        bound = bindService(new Intent(this, AudioService.class), binding, BIND_AUTO_CREATE);
    }
    @Override protected void onStop() {
        visible = false; pendingPermissionFlags = -1;
        if (service != null) service.observe(null);
        service = null;
        if (bound) { unbindService(binding); bound = false; }
        super.onStop();
    }
}
