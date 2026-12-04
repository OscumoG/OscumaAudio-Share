/*
 * Playback buffer/loudness controls adapted from Audio Share's AudioScreen.kt.
 * Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 * Modified for OscumaAudio Share: Java/View controls and service-owned settings
 * instead of Compose/DataStore; range 1-10 and 0-3000 mB, default buffer 2.
 * Upstream: mkckr0/audio-share commit 342751fe675367483170b002ec6054e243966dc0,
 * android-app/app/src/main/java/io/github/mkckr0/audio_share_app/ui/screen/AudioScreen.kt.
 */
package com.oscuma.audioshare;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.TextUtils;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.net.Uri;
import android.provider.Settings;
import android.text.InputType;
import android.view.View;
import android.widget.*;

public final class MainActivity extends Activity implements AudioService.Listener {
    private static final int MIC_PERMISSION = 20, NOTIFICATION_PERMISSION = 21, DIRECT_PERMISSION = 22;
    private EditText host, port, code;
    private Button connect, both, pause, resetLevels, resetPlaybackOptions;
    private final Button[] navigation = new Button[3];
    private final ScrollView[] pages = new ScrollView[3];
    private int selectedPage;
    private static final int BG = Color.rgb(19, 17, 27), SURFACE = Color.rgb(32, 28, 44),
            INPUT = Color.rgb(43, 38, 58), TEXT = Color.rgb(248, 245, 255), MUTED = Color.rgb(196, 186, 217),
            ACCENT = Color.rgb(115, 65, 179), ACCENT_LIGHT = Color.rgb(211, 184, 255);
    private Switch mic, receive, echo;
    private SeekBar microphoneGain, playbackVolume, playbackBufferScale, playbackLoudness;
    private Spinner transport, directPeers;
    private ArrayAdapter<WifiDirectLink.Peer> directPeersAdapter;
    private LinearLayout directPanel;
    private Button directSearch, directConnect, directDisconnect;
    private TextView transportHint, directStatus;
    private ConnectionMode selectedMode = ConnectionMode.LAN;
    private String manualAddress = "";
    private TextView status, micStatus, audioStatus, echoStatus, microphoneGainLabel, playbackVolumeLabel;
    private TextView playbackBufferLabel, playbackLoudnessLabel, playbackTuningStatus;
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
        LinearLayout shell = new LinearLayout(this);
        shell.setOrientation(LinearLayout.VERTICAL);
        shell.setBackgroundColor(BG);
        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.VERTICAL);
        header.setBackgroundColor(SURFACE);
        header.setPadding(dp(16), dp(12), dp(16), dp(8));
        TextView title = label(header, "OscumaAudio Share");
        title.setTextSize(23); title.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        title.setPadding(0, 0, 0, 0); title.setTextColor(ACCENT_LIGHT);
        TextView version = note(header, "Android · v0.1.0-alpha.8");
        version.setPadding(0, dp(2), 0, 0);
        status = label(header, "Desconectado");
        status.setTextIsSelectable(false); status.setMaxLines(3); status.setEllipsize(TextUtils.TruncateAt.END);
        status.setOnClickListener(v -> new AlertDialog.Builder(this).setTitle("Estado de la sesión")
                .setMessage(status.getText()).setPositiveButton("Cerrar", null).show());
        shell.addView(header);
        LinearLayout nav = new LinearLayout(this);
        nav.setPadding(dp(8), dp(4), dp(8), dp(4));
        String[] names = {"Conexión", "Audio", "Ajustes"};
        for (int i = 0; i < names.length; i++) {
            final int index = i;
            Button tab = new Button(this);
            tab.setText(names[i]); tab.setTextSize(13); tab.setAllCaps(false);
            tab.setMinHeight(dp(48)); tab.setMinimumWidth(0); tab.setMinWidth(0);
            tab.setPadding(dp(4), dp(8), dp(4), dp(8));
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
            lp.setMargins(dp(2), 0, dp(2), 0);
            nav.addView(tab, lp); navigation[i] = tab;
            tab.setOnClickListener(v -> showPage(index));
        }
        shell.addView(nav);
        FrameLayout content = new FrameLayout(this);
        shell.addView(content, new LinearLayout.LayoutParams(-1, 0, 1));
        LinearLayout connectionPage = makePage(content, 0);
        LinearLayout audioPage = makePage(content, 1);
        LinearLayout settingsPage = makePage(content, 2);
        if (state != null) selectedPage = Math.max(0, Math.min(2, state.getInt("selectedPage", 0)));

        LinearLayout root = card(connectionPage, "1. Preparar conexión",
                "Elige el tipo de enlace. Prepararlo no activa el audio.");
        transport = new Spinner(this); transport.setSaveEnabled(false);
        ArrayAdapter<ConnectionMode> modes = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, ConnectionMode.values());
        modes.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item); transport.setAdapter(modes); root.addView(transport);
        if (state != null) try { selectedMode = ConnectionMode.fromId(state.getInt("connectionMode", 0)); }
        catch (IllegalArgumentException ignored) { selectedMode = ConnectionMode.LAN; }
        transport.setSelection(selectedMode.ordinal());
        transportHint = label(root, "");
        directPanel = new LinearLayout(this); directPanel.setOrientation(LinearLayout.VERTICAL); root.addView(directPanel);
        label(directPanel, "1. Activa el anfitrión Wi-Fi Direct en Windows. 2. Busca y enlaza el PC; confirma allí. 3. Inicia el servidor de Windows y copia su código para conectar el audio.");
        directSearch = new Button(this); directSearch.setText("Buscar PCs cercanos"); directPanel.addView(directSearch);
        directPeers = new Spinner(this); directPeers.setSaveEnabled(false);
        directPeersAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item);
        directPeersAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        directPeers.setAdapter(directPeersAdapter); directPanel.addView(directPeers);
        directConnect = new Button(this); directConnect.setText("Enlazar PC"); directPanel.addView(directConnect);
        directDisconnect = new Button(this); directDisconnect.setText("Cerrar enlace Wi-Fi Direct"); directPanel.addView(directDisconnect);
        directStatus = label(directPanel, "Preparando Wi-Fi Direct…");
        Button wifiSettings = new Button(this); wifiSettings.setText("Ajustes Wi-Fi"); directPanel.addView(wifiSettings);
        wifiSettings.setOnClickListener(v -> openSettings(Settings.ACTION_WIFI_SETTINGS));
        if (Build.VERSION.SDK_INT <= 32) {
            label(directPanel, "Esta versión de Android necesita permiso de ubicación precisa y Ubicación activada para buscar dispositivos. OscumaAudio no calcula tu ubicación.");
            Button locationSettings = new Button(this); locationSettings.setText("Ajustes de ubicación"); directPanel.addView(locationSettings);
            locationSettings.setOnClickListener(v -> openSettings(Settings.ACTION_LOCATION_SOURCE_SETTINGS));
        }
        label(directPanel, "Al pulsar Enlazar PC se mantiene la conexión aunque cambies de app para copiar el código. La notificación permite desconectar; el audio sigue apagado hasta que lo actives.");
        root = card(connectionPage, "2. Emparejar con Windows",
                "Introduce los datos que muestra OscumaAudio Share en el PC.");
        label(root, "Dirección IP del PC");
        host = new EditText(this); host.setSingleLine(true); host.setHint("192.168.1.100");
        host.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS); root.addView(host);
        manualAddress = getPreferences(MODE_PRIVATE).getString("host", ""); host.setText(manualAddress);
        label(root, "Puerto TCP");
        port = new EditText(this); port.setSingleLine(true); port.setInputType(InputType.TYPE_CLASS_NUMBER);
        port.setText(getPreferences(MODE_PRIVATE).getString("port", String.valueOf(Protocol.DEFAULT_PORT))); root.addView(port);
        label(root, "Código de emparejamiento");
        code = new EditText(this); code.setSingleLine(true); code.setSaveEnabled(false);
        code.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD); root.addView(code);
        connect = new Button(this); connect.setText("Conectar"); root.addView(connect);
        Button goAudio = new Button(this); goAudio.setText("Ir a controles de audio"); root.addView(goAudio);
        goAudio.setOnClickListener(v -> showPage(1));
        root = card(audioPage, "Control de transmisión",
                "Cada dirección también debe estar habilitada en Windows.");
        both = new Button(this); both.setText("Activar ambos"); root.addView(both);
        pause = new Button(this); pause.setText("Pausar todo"); root.addView(pause);
        pause.setOnClickListener(v -> requestFlags(0));
        root = card(audioPage, "Teléfono → PC", "Comparte el micrófono con las aplicaciones de Windows.");
        mic = new Switch(this); mic.setSaveEnabled(false); mic.setText("Compartir mi micrófono"); root.addView(mic);
        micStatus = label(root, "Micrófono: apagado");
        AudioLevels.Snapshot savedLevels = AudioService.loadAudioLevels(this).snapshot();
        microphoneGainLabel = label(root, "");
        microphoneGain = levelSlider(root, "Ganancia del micrófono", AudioLevels.MAX_MICROPHONE_PERCENT,
                savedLevels.microphonePercent);
        root = card(audioPage, "PC → teléfono", "Escucha el audio del PC sin configurar una salida virtual.");
        receive = new Switch(this); receive.setSaveEnabled(false); receive.setText("Recibir audio del PC"); root.addView(receive);
        audioStatus = label(root, "Audio del PC: apagado");
        playbackVolumeLabel = label(root, "");
        playbackVolume = levelSlider(root, "Volumen del audio del PC", AudioLevels.MAX_PLAYBACK_PERCENT,
                savedLevels.playbackPercent);
        root = card(audioPage, "Niveles y privacidad", "Un nivel de 0 % silencia; apagar el interruptor detiene la captura.");
        resetLevels = new Button(this); resetLevels.setText("Restablecer niveles al 100 %"); root.addView(resetLevels);
        updateLevelLabels();
        note(root, "Los niveles cambian en vivo. Una ganancia superior al 100 % puede distorsionar una voz fuerte.");
        note(root, "La sesión puede continuar con la pantalla bloqueada. Desconecta desde Conexión o desde la notificación.");
        note(root, "Usa auriculares para reducir el eco acústico.");
        Button goSettings = new Button(this); goSettings.setText("Ajustes avanzados"); root.addView(goSettings);
        goSettings.setOnClickListener(v -> showPage(2));
        root = card(settingsPage, "Micrófono", "El ajuste de eco se elige antes de conectar.");
        echo = new Switch(this); echo.setText("Intentar reducción de eco del dispositivo");
        echo.setChecked(getPreferences(MODE_PRIVATE).getBoolean("echo", false)); root.addView(echo);
        echoStatus = label(root, AndroidAudio.hasEchoCanceler()
                ? "Efecto de eco detectado; su eficacia depende del teléfono"
                : "Este teléfono no anuncia reducción de eco; usa auriculares");
        root = card(settingsPage, "Reproducción avanzada", "Ajusta el búfer y realce del audio del PC.");
        AudioSharePlaybackOptions.Snapshot savedPlayback = AudioService.loadPlaybackOptions(this).snapshot();
        playbackBufferLabel = label(root, "");
        playbackBufferScale = playbackSlider(root, "Multiplicador del búfer de reproducción",
                AudioSharePlaybackOptions.MAX_BUFFER_SCALE - 1, savedPlayback.bufferScale - 1);
        playbackLoudnessLabel = label(root, "");
        playbackLoudness = playbackSlider(root, "Realce del audio recibido",
                AudioSharePlaybackOptions.MAX_LOUDNESS_MB / AudioSharePlaybackOptions.LOUDNESS_STEP_MB,
                savedPlayback.loudnessGainMb / AudioSharePlaybackOptions.LOUDNESS_STEP_MB);
        resetPlaybackOptions = new Button(this); resetPlaybackOptions.setText("Restablecer búfer y realce");
        root.addView(resetPlaybackOptions);
        resetPlaybackOptions.setOnClickListener(v -> {
            if (service != null) service.setPlaybackOptions(AudioSharePlaybackOptions.DEFAULT_BUFFER_SCALE,
                    AudioSharePlaybackOptions.DEFAULT_LOUDNESS_MB);
        });
        updatePlaybackLabels();
        label(root, "Un búfer mayor permite acumular más audio y puede añadir retardo. El cambio se aplica al apagar y volver a activar Recibir audio del PC; el micrófono puede seguir activo.");
        label(root, "El realce cambia durante la reproducción y depende del teléfono. Empieza con poco realce para evitar distorsión.");
        playbackTuningStatus = label(root, "Los ajustes se aplicarán al activar la recepción.");
        root = card(settingsPage, "Acerca de", "Código de audio basado en Audio Share (mkckr0), Apache 2.0.");
        note(root, "Para utilizar la voz en otras aplicaciones, elige en Windows la entrada propia o un cable virtual instalado.");
        Button upstream = new Button(this); upstream.setText("Proyecto Audio Share"); root.addView(upstream);
        upstream.setOnClickListener(v -> {
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/mkckr0/audio-share"))); }
            catch (RuntimeException error) { Toast.makeText(this, "No hay un navegador disponible", Toast.LENGTH_SHORT).show(); }
        });
        Button licenses = new Button(this); licenses.setText("Licencia y atribuciones de Audio Share"); root.addView(licenses);
        licenses.setOnClickListener(v -> showAudioShareLicense());
        mic.setOnCheckedChangeListener((button, checked) -> { if (!updating) requestFlags(checkboxFlags()); });
        receive.setOnCheckedChangeListener((button, checked) -> { if (!updating) requestFlags(checkboxFlags()); });
        both.setOnClickListener(v -> requestFlags(3));
        resetLevels.setOnClickListener(v -> {
            if (service != null) service.setAudioLevels(AudioLevels.DEFAULT_PERCENT, AudioLevels.DEFAULT_PERCENT);
        });
        connect.setOnClickListener(v -> { if (service != null && service.isRunning()) service.disconnect(); else begin(); });
        transport.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                if (updating) return;
                ConnectionMode next = ConnectionMode.fromId(position);
                if (service != null && service.isRunning()) { transport.setSelection(service.connectionMode().ordinal()); return; }
                if (next != selectedMode) {
                    if (selectedMode == ConnectionMode.LAN) manualAddress = host.getText().toString();
                    if (selectedMode == ConnectionMode.WIFI_DIRECT && service != null) service.disconnectDirect();
                    selectedMode = next;
                    if (next == ConnectionMode.LAN) host.setText(manualAddress);
                }
                renderTransport();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) { }
        });
        directSearch.setOnClickListener(v -> discoverDirect());
        directConnect.setOnClickListener(v -> {
            if (service == null || service.isRunning() || !visible || selectedMode != ConnectionMode.WIFI_DIRECT) return;
            if (!(directPeers.getSelectedItem() instanceof WifiDirectLink.Peer)) return;
            WifiDirectLink.Peer peer = (WifiDirectLink.Peer) directPeers.getSelectedItem();
            try {
                startForegroundService(new Intent(this, AudioService.class).setAction(AudioService.CONNECT_DIRECT)
                        .putExtra("peer", peer.address));
                directConnect.setEnabled(false);
                requestNotificationPermission();
            } catch (RuntimeException e) { directStatus.setText("No se pudo iniciar el enlace: " + e.getMessage()); }
        });
        directDisconnect.setOnClickListener(v -> { if (service != null) service.disconnectDirect(); });
        stylePage(connectionPage); stylePage(audioPage); stylePage(settingsPage);
        primary(connect); primary(both);
        setContentView(shell); showPage(selectedPage); renderDisconnected();
    }

    private int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }

    private LinearLayout makePage(FrameLayout container, int index) {
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(12), dp(4), dp(12), dp(16));
        scroll.addView(page, new ScrollView.LayoutParams(-1, -2));
        container.addView(scroll, new FrameLayout.LayoutParams(-1, -1));
        pages[index] = scroll;
        return page;
    }
    private GradientDrawable background(int color, int corner) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color); drawable.setCornerRadius(dp(corner)); return drawable;
    }
    private LinearLayout card(LinearLayout parent, String heading, String description) {
        LinearLayout panel = new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setBackground(background(SURFACE, 16));
        panel.setPadding(dp(14), dp(12), dp(14), dp(12));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.bottomMargin = dp(12); parent.addView(panel, lp);
        TextView title = label(panel, heading);
        title.setTextColor(ACCENT_LIGHT); title.setTextSize(17);
        title.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        title.setPadding(0, 0, 0, dp(2));
        note(panel, description);
        return panel;
    }
    private TextView label(LinearLayout root, String text) {
        TextView view = new TextView(this);
        view.setText(text); view.setTextColor(TEXT); view.setTextSize(14);
        view.setPadding(0, dp(8), 0, dp(4)); root.addView(view); return view;
    }
    private TextView note(LinearLayout root, String text) {
        TextView view = label(root, text);
        view.setTextSize(13); view.setTextColor(MUTED);
        return view;
    }
    private ColorStateList buttonColors(int enabled) {
        return new ColorStateList(new int[][] { new int[] {-android.R.attr.state_enabled}, new int[] {} },
                new int[] {INPUT, enabled});
    }
    private void primary(Button button) { button.setBackgroundTintList(buttonColors(ACCENT)); }
    private void stylePage(View view) {
        if (view instanceof Button && !(view instanceof Switch)) {
            Button button = (Button) view;
            button.setAllCaps(false); button.setMinHeight(dp(48));
            button.setTextColor(new ColorStateList(new int[][] {new int[] {-android.R.attr.state_enabled}, new int[] {}},
                    new int[] {MUTED, TEXT}));
            button.setBackgroundTintList(buttonColors(INPUT));
        }
        if (view instanceof Switch) {
            Switch toggle = (Switch) view;
            toggle.setMinHeight(dp(48));
            toggle.setSwitchPadding(dp(12));
        }
        if (view instanceof EditText || view instanceof Spinner) view.setMinimumHeight(dp(48));
        if (view instanceof android.view.ViewGroup) {
            android.view.ViewGroup group = (android.view.ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) stylePage(group.getChildAt(i));
        }
    }
    private void showPage(int index) {
        selectedPage = index;
        for (int i = 0; i < pages.length; i++) {
            pages[i].setVisibility(i == index ? View.VISIBLE : View.GONE);
            navigation[i].setSelected(i == index);
            navigation[i].setBackgroundTintList(buttonColors(i == index ? ACCENT : INPUT));
            navigation[i].setTextColor(TEXT);
        }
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
    private SeekBar playbackSlider(LinearLayout root, String description, int maximum, int value) {
        SeekBar slider = new SeekBar(this);
        slider.setMax(maximum); slider.setProgress(value); slider.setSaveEnabled(false);
        slider.setContentDescription(description);
        slider.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int progress, boolean fromUser) {
                if (updating || !fromUser || service == null) return;
                service.setPlaybackOptions(playbackBufferScale.getProgress() + 1,
                        playbackLoudness.getProgress() * AudioSharePlaybackOptions.LOUDNESS_STEP_MB);
            }
            @Override public void onStartTrackingTouch(SeekBar bar) { }
            @Override public void onStopTrackingTouch(SeekBar bar) { }
        });
        root.addView(slider);
        return slider;
    }
    private void updatePlaybackLabels() {
        playbackBufferLabel.setText("Búfer: " + (playbackBufferScale.getProgress() + 1) + "× el mínimo del teléfono");
        int decibels = playbackLoudness.getProgress();
        playbackLoudnessLabel.setText("Realce: " + decibels + " dB" + (decibels == 0 ? " (apagado)" : ""));
    }
    private void showAudioShareLicense() {
        try {
            String text = readAsset("licenses/AudioShare-NOTICE.txt") + "\n\n" +
                    readAsset("licenses/AudioShare-Apache-2.0.txt");
            TextView content = new TextView(this); content.setText(text); content.setTextSize(12);
            content.setTextIsSelectable(true);
            int padding = (int) (16 * getResources().getDisplayMetrics().density);
            content.setPadding(padding, padding, padding, padding);
            ScrollView scroll = new ScrollView(this); scroll.addView(content);
            new AlertDialog.Builder(this).setTitle("Audio Share · licencia y atribuciones")
                    .setView(scroll).setPositiveButton("Cerrar", null).show();
        } catch (java.io.IOException error) {
            Toast.makeText(this, "No se pudieron abrir las licencias incluidas", Toast.LENGTH_LONG).show();
        }
    }
    private String readAsset(String name) throws java.io.IOException {
        try (java.io.InputStream input = getAssets().open(name);
             java.io.ByteArrayOutputStream output = new java.io.ByteArrayOutputStream()) {
            byte[] buffer = new byte[4096];
            for (int read; (read = input.read(buffer)) != -1;) output.write(buffer, 0, read);
            return new String(output.toByteArray(), java.nio.charset.StandardCharsets.UTF_8);
        }
    }
    private int checkboxFlags() { return (mic.isChecked() ? 1 : 0) | (receive.isChecked() ? 2 : 0); }

    private void openSettings(String action) {
        try { startActivity(new Intent(action)); }
        catch (RuntimeException e) { directStatus.setText("No se pudieron abrir los ajustes: " + e.getMessage()); }
    }
    private void discoverDirect() {
        if (service == null || service.isRunning() || !visible || selectedMode != ConnectionMode.WIFI_DIRECT) return;
        if (checkSelfPermission(WifiDirectLink.runtimePermission()) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(WifiDirectLink.runtimePermissions(), DIRECT_PERMISSION); return;
        }
        service.discoverDirect();
    }
    private void requestNotificationPermission() {
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATION_PERMISSION);
    }
    private void renderTransport() {
        boolean running = service != null && service.isRunning();
        transport.setEnabled(!running);
        directPanel.setVisibility(selectedMode == ConnectionMode.WIFI_DIRECT ? View.VISIBLE : View.GONE);
        host.setEnabled(!running && selectedMode == ConnectionMode.LAN);
        if (selectedMode == ConnectionMode.LAN) {
            transportHint.setText("Conecta PC y teléfono a la misma red. También admite la IP del enlace de tethering USB.");
        } else if (selectedMode == ConnectionMode.USB_ADB) {
            transportHint.setText("Conecta el cable USB, habilita y autoriza Depuración USB. En Windows elige USB y pulsa Preparar USB. Usa el mismo puerto y el código del servidor; este modo utiliza ADB reverse.");
            host.setText("127.0.0.1");
        } else {
            transportHint.setText("Enlace directo con el PC, sin router. El emparejamiento Wi-Fi y el código de audio son pasos separados.");
            WifiDirectLink.Snapshot link = service == null ? null : service.directLink();
            host.setText(link == null ? "" : link.serverAddress);
            directStatus.setText(link == null ? "Preparando Wi-Fi Direct…" : link.message);
            directSearch.setEnabled(!running && link != null && link.supported && !link.busy && !link.ready);
            directConnect.setEnabled(!running && link != null && !link.ready && (!link.busy || link.searching) && !link.peers.isEmpty());
            directPeers.setEnabled(directConnect.isEnabled());
            directDisconnect.setEnabled(link != null && (link.ready || link.busy || !link.peers.isEmpty()));
            updateDirectPeers(link == null ? java.util.Collections.emptyList() : link.peers);
        }
        connect.setEnabled(service != null && (running || selectedMode != ConnectionMode.WIFI_DIRECT || service.directLink().ready));
    }
    private void updateDirectPeers(java.util.List<WifiDirectLink.Peer> peers) {
        boolean same = directPeersAdapter.getCount() == peers.size();
        for (int i = 0; same && i < peers.size(); i++) same = directPeersAdapter.getItem(i).toString().equals(peers.get(i).toString());
        if (same) return;
        WifiDirectLink.Peer selected = (WifiDirectLink.Peer) directPeers.getSelectedItem();
        int selectedIndex = 0;
        directPeersAdapter.setNotifyOnChange(false); directPeersAdapter.clear();
        for (int i = 0; i < peers.size(); i++) {
            WifiDirectLink.Peer peer = peers.get(i); directPeersAdapter.add(peer);
            if (selected != null && selected.address.equalsIgnoreCase(peer.address)) selectedIndex = i;
        }
        directPeersAdapter.notifyDataSetChanged();
        if (!peers.isEmpty()) directPeers.setSelection(selectedIndex);
    }

    private void begin() {
        if (service == null || !visible) return;
        try {
            String address = selectedMode.serverAddress(host.getText().toString(), service.directLink().serverAddress);
            int number = Integer.parseInt(port.getText().toString().trim());
            String pair = code.getText().toString().trim();
            if (address.isEmpty() || number < 1024 || number > 65535) throw new IllegalArgumentException("IP o puerto inválido");
            if (!pair.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}")) throw new IllegalArgumentException("Código de emparejamiento inválido");
            android.content.SharedPreferences.Editor saved = getPreferences(MODE_PRIVATE).edit()
                    .putString("port", String.valueOf(number)).putBoolean("echo", echo.isChecked());
            if (selectedMode == ConnectionMode.LAN) { manualAddress = address; saved.putString("host", address); }
            saved.apply();
            Intent intent = new Intent(this, AudioService.class).setAction(AudioService.CONNECT)
                    .putExtra("host", address).putExtra("port", number).putExtra("code", pair).putExtra("echo", echo.isChecked())
                    .putExtra("mode", selectedMode.ordinal());
            startForegroundService(intent); status.setText("Conectando…"); connect.setEnabled(false);
            requestNotificationPermission();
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
        if (running || source.keepsDirectLink()) {
            selectedMode = running ? source.connectionMode() : ConnectionMode.WIFI_DIRECT;
            transport.setSelection(selectedMode.ordinal());
            if (running) host.setText(source.address());
        }
        mic.setChecked((source.localFlags() & 1) != 0); receive.setChecked((source.localFlags() & 2) != 0);
        AudioLevels.Snapshot levels = source.audioLevels();
        microphoneGain.setProgress(levels.microphonePercent); playbackVolume.setProgress(levels.playbackPercent);
        AudioSharePlaybackOptions.Snapshot playback = source.playbackOptions();
        playbackBufferScale.setProgress(playback.bufferScale - 1);
        playbackLoudness.setProgress(playback.loudnessGainMb / AudioSharePlaybackOptions.LOUDNESS_STEP_MB);
        if (running) echo.setChecked(source.echoRequested());
        updating = false;
        updateLevelLabels();
        updatePlaybackLabels();
        microphoneGain.setEnabled(true); playbackVolume.setEnabled(true); resetLevels.setEnabled(true);
        playbackBufferScale.setEnabled(true); playbackLoudness.setEnabled(true); resetPlaybackOptions.setEnabled(true);
        host.setEnabled(!running); port.setEnabled(!running); code.setEnabled(!running); echo.setEnabled(!running);
        mic.setEnabled(ready); receive.setEnabled(ready); both.setEnabled(ready && source.localFlags() != 3);
        pause.setEnabled(ready && source.localFlags() != 0);
        connect.setEnabled(true); connect.setText(running ? (ready ? "Desconectar" : "Cancelar") : "Conectar");
        micStatus.setText("Micrófono: " + direction(source, 1));
        audioStatus.setText("Audio del PC: " + direction(source, 2));
        status.setText(source.message());
        if (!source.echoInfo().isEmpty()) echoStatus.setText(source.echoInfo());
        playbackTuningStatus.setText((source.activeFlags() & Protocol.DESKTOP_FLAG) == 0
                ? "Los ajustes se aplicarán al activar la recepción."
                : source.playbackInfo().isEmpty() ? "Preparando la reproducción…" : source.playbackInfo());
        if (!running) pendingPermissionFlags = -1;
        renderTransport();
    }

    private String direction(AudioService source, int flag) {
        if ((source.localFlags() & flag) == 0) return "apagado";
        return (source.activeFlags() & flag) != 0 ? "activo" : "habilitado · esperando permiso en Windows";
    }
    private void renderDisconnected() {
        if (connect == null) return;
        updating = true; mic.setChecked(false); receive.setChecked(false); updating = false;
        mic.setEnabled(false); receive.setEnabled(false); both.setEnabled(false); pause.setEnabled(false); connect.setEnabled(service != null);
        microphoneGain.setEnabled(service != null); playbackVolume.setEnabled(service != null); resetLevels.setEnabled(service != null);
        playbackBufferScale.setEnabled(service != null); playbackLoudness.setEnabled(service != null);
        resetPlaybackOptions.setEnabled(service != null);
        playbackTuningStatus.setText("Los ajustes se aplicarán al activar la recepción.");
        host.setEnabled(true); port.setEnabled(true); code.setEnabled(true); echo.setEnabled(true);
        connect.setText("Conectar"); status.setText("Desconectado");
        renderTransport();
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request == DIRECT_PERMISSION) {
            if (!visible || service == null || selectedMode != ConnectionMode.WIFI_DIRECT) return;
            if (checkSelfPermission(WifiDirectLink.runtimePermission()) == PackageManager.PERMISSION_GRANTED) discoverDirect();
            else directStatus.setText("Sin permiso para descubrir Wi-Fi Direct; puedes usar red local o USB");
            return;
        }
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
        if (service != null) { service.observe(null); service.pauseDirectDiscovery(); }
        service = null;
        if (bound) { unbindService(binding); bound = false; }
        super.onStop();
    }
    @Override protected void onSaveInstanceState(Bundle state) {
        state.putInt("connectionMode", selectedMode.ordinal());
        state.putInt("selectedPage", selectedPage);
        super.onSaveInstanceState(state);
    }
}
