package com.oscuma.audioshare;

import android.Manifest;
import android.annotation.SuppressLint;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.location.LocationManager;
import android.net.wifi.WpsInfo;
import android.net.wifi.p2p.WifiP2pConfig;
import android.net.wifi.p2p.WifiP2pDevice;
import android.net.wifi.p2p.WifiP2pGroup;
import android.net.wifi.p2p.WifiP2pManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;

import java.net.Inet4Address;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.function.Consumer;

/** Main-thread P2P controller owned by AudioService, not an Activity or audio worker. */
@SuppressLint("MissingPermission") // Every entry and asynchronous query checks the current runtime permission.
final class WifiDirectLink implements AutoCloseable {
    static final class Peer {
        final String name, address;
        Peer(String name, String address) { this.name = name; this.address = address; }
        @Override public String toString() { return name + " · " + address; }
    }
    static final class Snapshot {
        final boolean supported, busy, ready, searching;
        final String message, serverAddress;
        final List<Peer> peers;
        Snapshot(boolean supported, boolean busy, boolean searching, String message, String serverAddress, List<Peer> peers) {
            this.supported = supported; this.busy = busy; this.message = message;
            this.searching = searching;
            this.serverAddress = serverAddress; this.ready = !serverAddress.isEmpty();
            this.peers = Collections.unmodifiableList(new ArrayList<>(peers));
        }
    }

    private final Context context;
    private final WifiP2pManager manager;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final DirectLinkRequest request = new DirectLinkRequest();
    private final boolean supported;
    private final List<Peer> peers = new ArrayList<>();
    private Consumer<Snapshot> listener;
    private WifiP2pManager.Channel channel;
    private boolean registered, discovering, connecting, releasing, disposed;
    private long channelGeneration, discoveryGeneration, queryGeneration;
    private String message, serverAddress = "";
    private Runnable discoveryTimeout, connectTimeout, cleanupTimeout;

    WifiDirectLink(Context context, Consumer<Snapshot> listener) {
        this.context = context.getApplicationContext(); this.listener = listener;
        manager = (WifiP2pManager) this.context.getSystemService(Context.WIFI_P2P_SERVICE);
        supported = manager != null && this.context.getPackageManager().hasSystemFeature(PackageManager.FEATURE_WIFI_DIRECT);
        message = supported ? "Activa el anfitrión Wi-Fi Direct en Windows y busca el PC"
                : "Este teléfono no anuncia compatibilidad con Wi-Fi Direct; puedes usar red local o USB";
    }

    static String runtimePermission() {
        return Build.VERSION.SDK_INT >= 33 ? Manifest.permission.NEARBY_WIFI_DEVICES : Manifest.permission.ACCESS_FINE_LOCATION;
    }
    static String[] runtimePermissions() {
        // Android 12 requires fine and coarse in the same request; P2P still
        // needs the precise grant on releases before NEARBY_WIFI_DEVICES.
        return Build.VERSION.SDK_INT >= 33 ? new String[]{Manifest.permission.NEARBY_WIFI_DEVICES}
                : new String[]{Manifest.permission.ACCESS_COARSE_LOCATION, Manifest.permission.ACCESS_FINE_LOCATION};
    }
    boolean hasPermission() { return context.checkSelfPermission(runtimePermission()) == PackageManager.PERMISSION_GRANTED; }
    Snapshot snapshot() { return new Snapshot(supported, discovering || connecting || releasing, discovering, message, serverAddress, peers); }
    private void publish() { if (!disposed) listener.accept(snapshot()); }
    private void requirePermission() {
        if (!hasPermission()) throw new SecurityException(Build.VERSION.SDK_INT >= 33
                ? "Autoriza dispositivos Wi-Fi cercanos para buscar el PC"
                : "Android necesita permiso de ubicación precisa para descubrir dispositivos Wi-Fi Direct");
    }

    private void initialize() {
        if (disposed) throw new IllegalStateException("El enlace Wi-Fi Direct ya se cerró");
        if (!supported) throw new IllegalStateException(message);
        requirePermission();
        if (releasing) throw new IllegalStateException("Espera a que termine el cierre de Wi-Fi Direct");
        if (channel != null) return;
        final long generation = ++channelGeneration;
        channel = manager.initialize(context, Looper.getMainLooper(), () -> {
            if (generation != channelGeneration || disposed) return;
            ++channelGeneration; ++discoveryGeneration; ++queryGeneration;
            channel = null; request.forget(); cancelTimers(); unregister();
            discovering = connecting = releasing = false; serverAddress = ""; peers.clear();
            message = "Android cerró el canal Wi-Fi Direct; vuelve a buscar el PC"; publish();
        });
        if (channel == null) throw new IllegalStateException("No se pudo abrir Wi-Fi Direct en este teléfono");
        IntentFilter filter = new IntentFilter();
        filter.addAction(WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION);
        filter.addAction(WifiP2pManager.WIFI_P2P_PEERS_CHANGED_ACTION);
        filter.addAction(WifiP2pManager.WIFI_P2P_CONNECTION_CHANGED_ACTION);
        try {
            // These are framework-protected broadcasts. Exporting also receives
            // framework Wi-Fi broadcasts sent from a privileged non-system UID.
            if (Build.VERSION.SDK_INT >= 33) context.registerReceiver(receiver, filter, Context.RECEIVER_EXPORTED);
            else context.registerReceiver(receiver, filter);
            registered = true;
        } catch (RuntimeException e) { closeChannel(channel); channel = null; throw e; }
    }

    void discover() {
        try {
            initialize();
            if (connecting || !serverAddress.isEmpty()) return;
            // AOSP T+ routes discovery through Nearby Devices; declaring
            // neverForLocation skips its Location Mode/FINE checks. The older
            // checkCanAccessWifiDirect path still requires Location Mode.
            if (Build.VERSION.SDK_INT <= 32) {
                LocationManager location = context.getSystemService(LocationManager.class);
                boolean enabled = location != null && (Build.VERSION.SDK_INT >= 28
                        ? location.isLocationEnabled() : !location.getProviders(true).isEmpty());
                if (!enabled) throw new IllegalStateException("Activa Ubicación en Android para buscar Wi-Fi Direct; la app no calcula tu ubicación");
            }
            final long generation = ++discoveryGeneration;
            final WifiP2pManager.Channel current = channel;
            discovering = true; peers.clear(); message = "Buscando PCs cercanos por Wi-Fi Direct…"; publish();
            manager.discoverPeers(current, action(() -> {
                if (current != channel || generation != discoveryGeneration) return;
                readPeers();
                if (discoveryTimeout != null) main.removeCallbacks(discoveryTimeout);
                discoveryTimeout = () -> {
                    if (current != channel || generation != discoveryGeneration) return;
                    stopDiscovery();
                    message = peers.isEmpty() ? "No se encontró ningún dispositivo. Comprueba el anfitrión de Windows y vuelve a buscar"
                            : "Selecciona el PC y pulsa Enlazar PC";
                    publish();
                };
                main.postDelayed(discoveryTimeout, 20000);
            }, reason -> {
                if (current != channel || generation != discoveryGeneration) return;
                discovering = false; message = failure("buscar dispositivos", reason); publish();
            }));
        } catch (RuntimeException e) { discovering = false; message = detail(e); publish(); }
    }

    void connect(Peer peer) {
        try {
            initialize();
            if (connecting || !serverAddress.isEmpty()) return;
            boolean listed = false;
            for (Peer found : peers) if (found.address.equalsIgnoreCase(peer.address)) listed = true;
            if (!listed) throw new IllegalArgumentException("Vuelve a buscar y selecciona un dispositivo disponible");
            stopDiscovery();
            final WifiP2pManager.Channel current = channel;
            final long token = request.begin(peer.address);
            connecting = true; message = "Comprobando el enlace Wi-Fi Direct…"; publish();
            connectTimeout = () -> {
                if (current == channel && request.accepts(token) && connecting)
                    release("No se completó el enlace. Comprueba la confirmación en Windows y vuelve a intentarlo");
            };
            main.postDelayed(connectTimeout, 90000);
            manager.requestGroupInfo(current, group -> {
                if (current != channel || !request.accepts(token)) return;
                if (group != null) {
                    main.removeCallbacks(connectTimeout);
                    request.forget(); connecting = false;
                    message = "Ya existe otro grupo Wi-Fi Direct. Ciérralo desde su aplicación o ajustes antes de enlazar el PC"; publish();
                    return;
                }
                try {
                    requirePermission();
                    WifiP2pConfig config = new WifiP2pConfig();
                    config.deviceAddress = peer.address; config.groupOwnerIntent = 0; config.wps.setup = WpsInfo.PBC;
                    request.markIssued(token);
                    message = "Solicitando enlace con " + peer.name + ". Confirma la solicitud en Windows"; publish();
                    manager.connect(current, config, action(() -> {
                        if (current != channel || !request.accepts(token)) return;
                        refreshConnection();
                    }, reason -> {
                        if (current != channel || !request.accepts(token)) return;
                        release(failure("enlazar el PC", reason));
                    }));
                } catch (RuntimeException e) { release(detail(e)); }
            });
        } catch (RuntimeException e) { connecting = false; message = detail(e); publish(); }
    }

    void disconnect() { release("Enlace Wi-Fi Direct cerrado"); }
    void pauseDiscovery() { if (discovering) { stopDiscovery(); message = "Búsqueda pausada"; publish(); } }

    private void readPeers() {
        if (channel == null || disposed || releasing || !hasPermission()) return;
        final WifiP2pManager.Channel current = channel;
        final long generation = discoveryGeneration;
        try {
            manager.requestPeers(current, devices -> {
                if (current != channel || generation != discoveryGeneration || disposed || releasing) return;
                peers.clear();
                for (WifiP2pDevice device : devices.getDeviceList()) {
                    if (peers.size() == 64) break;
                    String address = device.deviceAddress;
                    if (address == null || !address.matches("(?i)[0-9a-f]{2}(:[0-9a-f]{2}){5}")) continue;
                    String name = device.deviceName == null ? "Dispositivo" : device.deviceName.replaceAll("[\\p{Cntrl}\\p{Cf}]", "").trim();
                    if (name.isEmpty()) name = "Dispositivo";
                    if (name.length() > 64) name = name.substring(0, 64);
                    peers.add(new Peer(name, address));
                }
                Collections.sort(peers, (a, b) -> a.toString().compareToIgnoreCase(b.toString()));
                publish();
            });
        } catch (RuntimeException e) { message = detail(e); publish(); }
    }

    private void refreshConnection() {
        if (channel == null || disposed || releasing) return;
        if (!hasPermission()) { release("Se retiró el permiso de Wi-Fi Direct"); return; }
        final WifiP2pManager.Channel current = channel;
        final long query = ++queryGeneration;
        try {
            manager.requestConnectionInfo(current, info -> {
                if (current != channel || query != queryGeneration || disposed || releasing) return;
                if (info == null || !info.groupFormed) {
                    if (!serverAddress.isEmpty()) release("Se perdió el enlace Wi-Fi Direct con el PC");
                    return;
                }
                try {
                    requirePermission();
                    manager.requestGroupInfo(current, group -> {
                        if (current != channel || query != queryGeneration || disposed || releasing || group == null) return;
                        if (!owns(group)) {
                            // Ignore incoming groups and links created by another app.
                            if (request.wasIssued()) { release("El enlace Wi-Fi Direct cambió a un grupo ajeno"); return; }
                            serverAddress = ""; message = "Existe un grupo Wi-Fi Direct que esta app no ha solicitado"; publish();
                            return;
                        }
                        if (info.isGroupOwner) {
                            release("El teléfono quedó como anfitrión. Activa primero el anfitrión de Windows y vuelve a enlazar"); return;
                        }
                        if (!(info.groupOwnerAddress instanceof Inet4Address) || info.groupOwnerAddress.isAnyLocalAddress()
                                || info.groupOwnerAddress.isLoopbackAddress() || info.groupOwnerAddress.isMulticastAddress()) {
                            release("El anfitrión no proporcionó una dirección IPv4 utilizable"); return;
                        }
                        connecting = false;
                        if (connectTimeout != null) main.removeCallbacks(connectTimeout);
                        serverAddress = info.groupOwnerAddress.getHostAddress();
                        message = "Enlace con Windows listo: " + serverAddress + ". Inicia el servidor en el PC e introduce su código para conectar el audio";
                        publish();
                    });
                } catch (RuntimeException e) { release(detail(e)); }
            });
        } catch (RuntimeException e) { release(detail(e)); }
    }

    private boolean owns(WifiP2pGroup group) {
        List<String> clients = new ArrayList<>();
        for (WifiP2pDevice device : group.getClientList()) clients.add(device.deviceAddress);
        return request.ownsGroup(group.getOwner() == null ? null : group.getOwner().deviceAddress, clients);
    }

    private void stopDiscovery() {
        ++discoveryGeneration;
        if (discoveryTimeout != null) main.removeCallbacks(discoveryTimeout);
        boolean wasDiscovering = discovering; discovering = false;
        if (wasDiscovering && channel != null) try { manager.stopPeerDiscovery(channel, null); } catch (RuntimeException ignored) { }
    }

    private void release(String reason) {
        if (releasing) return;
        boolean cancelNegotiation = connecting && request.wasIssued();
        stopDiscovery(); request.cancel(); ++queryGeneration;
        connecting = false; serverAddress = ""; message = reason;
        if (connectTimeout != null) main.removeCallbacks(connectTimeout);
        if (channel == null) { request.forget(); publish(); return; }
        final WifiP2pManager.Channel current = channel;
        releasing = true; publish();
        Runnable finish = () -> {
            if (current != channel) return;
            if (cleanupTimeout != null) main.removeCallbacks(cleanupTimeout);
            unregister(); ++channelGeneration; channel = null; closeChannel(current);
            request.forget(); peers.clear(); releasing = false; publish();
        };
        cleanupTimeout = finish; main.postDelayed(finish, 2500);
        if (!request.wasIssued()) { finish.run(); return; }
        Runnable inspect = () -> {
            if (current != channel) return;
            try {
                requirePermission();
                manager.requestGroupInfo(current, group -> {
                    if (current != channel) return;
                    if (group == null || !owns(group)) { finish.run(); return; }
                    try { manager.removeGroup(current, action(finish, ignored -> finish.run())); }
                    catch (RuntimeException e) { finish.run(); }
                });
            } catch (RuntimeException e) { finish.run(); }
        };
        // Once our group is established, only inspect/remove that group. A
        // global cancelConnect must not cancel a later negotiation by another app.
        if (!cancelNegotiation) { inspect.run(); return; }
        try { manager.cancelConnect(current, action(inspect, ignored -> inspect.run())); }
        catch (RuntimeException e) { inspect.run(); }
    }

    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        @Override public void onReceive(Context ignored, Intent intent) {
            if (disposed || channel == null || releasing) return;
            String action = intent.getAction();
            if (WifiP2pManager.WIFI_P2P_PEERS_CHANGED_ACTION.equals(action)) readPeers();
            else if (WifiP2pManager.WIFI_P2P_STATE_CHANGED_ACTION.equals(action)
                    && intent.getIntExtra(WifiP2pManager.EXTRA_WIFI_STATE, -1) != WifiP2pManager.WIFI_P2P_STATE_ENABLED)
                release("Wi-Fi Direct está desactivado. Activa Wi-Fi y vuelve a buscar");
            else refreshConnection();
        }
    };
    private void unregister() { if (registered) { context.unregisterReceiver(receiver); registered = false; } }
    private static void closeChannel(WifiP2pManager.Channel value) {
        // API 26 has no public Channel.close. Its submitted negotiation/group
        // was already cancelled/removed explicitly; drop the old client handle.
        if (Build.VERSION.SDK_INT >= 27) value.close();
    }
    private void cancelTimers() {
        if (discoveryTimeout != null) main.removeCallbacks(discoveryTimeout);
        if (connectTimeout != null) main.removeCallbacks(connectTimeout);
        if (cleanupTimeout != null) main.removeCallbacks(cleanupTimeout);
    }
    @Override public void close() {
        if (disposed) return;
        disposed = true; listener = ignored -> { }; release("Enlace Wi-Fi Direct cerrado");
    }
    private static WifiP2pManager.ActionListener action(Runnable success, Consumer<Integer> failure) {
        return new WifiP2pManager.ActionListener() {
            @Override public void onSuccess() { success.run(); }
            @Override public void onFailure(int reason) { failure.accept(reason); }
        };
    }
    private static String failure(String operation, int reason) {
        if (reason == WifiP2pManager.P2P_UNSUPPORTED) return "Este teléfono no permite Wi-Fi Direct";
        if (reason == WifiP2pManager.BUSY) return "Android está ocupado con otra operación Wi-Fi Direct; vuelve a intentarlo";
        return "No se pudo " + operation + " (" + reason + "). Comprueba Wi-Fi, los permisos y el anfitrión de Windows";
    }
    private static String detail(RuntimeException e) { return e.getMessage() == null ? "No se pudo preparar Wi-Fi Direct" : e.getMessage(); }
}
