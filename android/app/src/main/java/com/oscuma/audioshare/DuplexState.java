package com.oscuma.audioshare;

/** Atomically published permissions; each direction has its own lifetime. */
final class DuplexState {
    static final class Snapshot {
        final int local, remote, effective;
        final long micEpoch, playEpoch;
        Snapshot(int local, int remote, long micEpoch, long playEpoch) {
            this.local = local;
            this.remote = remote;
            this.effective = local & remote;
            this.micEpoch = micEpoch;
            this.playEpoch = playEpoch;
        }
    }

    private volatile Snapshot value = new Snapshot(0, 0, 0, 0);
    private boolean closed;

    Snapshot snapshot() { return value; }

    synchronized void setLocal(int flags) {
        validate(flags);
        if (!closed) update(flags, value.remote);
    }

    synchronized void setRemote(int flags) {
        validate(flags);
        if (!closed) update(value.local, flags);
    }

    synchronized void close() {
        if (closed) return;
        closed = true;
        Snapshot old = value;
        value = new Snapshot(0, 0, old.micEpoch + 1, old.playEpoch + 1);
    }

    private void update(int local, int remote) {
        Snapshot old = value;
        int changed = (old.local ^ local) | (old.remote ^ remote);
        value = new Snapshot(local, remote,
                old.micEpoch + ((changed & Protocol.MIC_FLAG) != 0 ? 1 : 0),
                old.playEpoch + ((changed & Protocol.DESKTOP_FLAG) != 0 ? 1 : 0));
    }

    private static void validate(int flags) {
        if ((flags & ~3) != 0) throw new IllegalArgumentException("Máscara de audio inválida");
    }
}
