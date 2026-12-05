package com.oscuma.audioshare;

/** The service keeps persistent pairing separate from importable preferences. */
interface PeerStore {
    RememberedPeer load();
    boolean save(RememberedPeer peer);
    boolean clear();
    String problem();
}
