package com.oscuma.audioshare;

import java.util.Arrays;
import java.util.Collections;

/** Host-side tests for transport routing and ownership; does not simulate Android radios. */
public final class JavaDirectLinkTest {
    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
    private static void reject(Runnable action) {
        try { action.run(); } catch (IllegalArgumentException | IllegalStateException expected) { return; }
        throw new AssertionError("Expected an invalid or stale operation to fail");
    }
    public static void main(String[] args) {
        String first = "01:23:45:67:89:ab", second = "fe:dc:ba:98:76:54", unrelated = "12:34:56:78:90:ab";
        DirectLinkRequest request = new DirectLinkRequest();
        long old = request.begin(first);
        check(!request.ownsGroup(first, Collections.emptyList()), "An unsubmitted request claimed a pre-existing group");
        long active = request.begin(second);
        check(!request.accepts(old) && request.accepts(active), "A stale callback survived the next attempt");
        request.markIssued(old);
        check(!request.ownsGroup(first, Collections.emptyList()) && !request.wasIssued(), "A stale callback acquired cleanup rights");
        request.markIssued(active);
        check(request.ownsGroup(second.toUpperCase(java.util.Locale.ROOT), Collections.emptyList()), "Requested Windows owner was not recognized");
        check(request.ownsGroup(null, Arrays.asList(unrelated, second)), "Our peer as client must allow cleanup when Android accidentally becomes owner");
        check(!request.ownsGroup(unrelated, Collections.singletonList(first)), "An unrelated group could be removed");
        reject(() -> request.begin(first));
        request.cancel();
        check(!request.accepts(active), "A late success could revive a cancelled attempt");
        check(request.ownsGroup(second, Collections.emptyList()), "Cancellation lost the scope needed to clean up our own group");
        request.forget();
        check(!request.ownsGroup(second, Collections.emptyList()), "Closed request still owns a later group");
        long fresh = request.begin(first);
        check(request.accepts(fresh) && !request.accepts(active), "A fresh request reused an old generation");
        reject(() -> request.begin("PC name"));
        check(request.accepts(fresh), "Invalid peer altered the active request");

        check(ConnectionMode.USB_ADB.serverAddress("192.0.2.4", "192.0.2.5").equals("127.0.0.1"), "USB could leave loopback");
        check(ConnectionMode.WIFI_DIRECT.serverAddress("192.0.2.4", "172.20.7.1").equals("172.20.7.1"), "P2P ignored the actual group-owner address");
        reject(() -> ConnectionMode.WIFI_DIRECT.serverAddress("192.168.49.1", ""));
        reject(() -> ConnectionMode.WIFI_DIRECT.serverAddress("192.168.49.1", null));
        check(ConnectionMode.LAN.serverAddress(" 192.0.2.4 ", "172.20.7.1").equals("192.0.2.4"), "LAN address was replaced by the P2P group");
        reject(() -> ConnectionMode.LAN.serverAddress(" ", "172.20.7.1"));
        reject(() -> ConnectionMode.fromId(-1));
        reject(() -> ConnectionMode.fromId(3));
        System.out.println("PASS Android transport isolation, actual P2P host address, stale callbacks and cleanup limited to requested groups (no radio test)");
    }
}
