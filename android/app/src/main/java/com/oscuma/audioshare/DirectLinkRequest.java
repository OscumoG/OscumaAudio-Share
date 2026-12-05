package com.oscuma.audioshare;

import java.util.Collection;

/** Pure ownership and callback-generation guard, shared by the Android P2P wrapper and tests. */
final class DirectLinkRequest {
    private long generation;
    private String peer;
    private boolean issued, cancelled;

    long begin(String address) {
        if (address == null || !address.matches("(?i)[0-9a-f]{2}(:[0-9a-f]{2}){5}"))
            throw new IllegalArgumentException("Identificador Wi-Fi Direct inválido");
        if (issued) throw new IllegalStateException("Termina el enlace anterior antes de crear otro");
        ++generation; peer = address; cancelled = false;
        return generation;
    }
    long generation() { return generation; }
    boolean accepts(long token) { return token == generation && !cancelled && peer != null; }
    void markIssued(long token) { if (accepts(token)) issued = true; }
    boolean wasIssued() { return issued; }
    void cancel() { ++generation; cancelled = true; }
    void forget() { ++generation; peer = null; issued = cancelled = false; }

    // A pre-existing or unrelated group is never ours, even if it happens to
    // have the same name. Only a submitted connect request grants cleanup scope.
    boolean ownsGroup(String owner, Collection<String> clients) {
        if (!issued || peer == null) return false;
        if (peer.equalsIgnoreCase(owner)) return true;
        for (String client : clients) if (peer.equalsIgnoreCase(client)) return true;
        return false;
    }
}
