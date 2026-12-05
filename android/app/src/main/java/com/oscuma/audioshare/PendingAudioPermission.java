package com.oscuma.audioshare;

/** A microphone permission result is valid only for the user's current audio request. */
final class PendingAudioPermission {
    private Object owner;
    private long revision;
    private int flags = -1;

    void begin(Object service, long consentRevision, int requestedFlags) {
        if (service == null || (requestedFlags != 1 && requestedFlags != 3))
            throw new IllegalArgumentException("Solicitud de micrófono inválida");
        owner = service;
        revision = consentRevision;
        flags = requestedFlags;
    }

    int consume(Object service, long consentRevision, boolean connected) {
        int result = connected && owner == service && revision == consentRevision ? flags : -1;
        clear();
        return result;
    }

    void clear() { owner = null; flags = -1; }
}
