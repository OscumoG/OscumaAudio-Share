package com.oscuma.audioshare;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.util.Locale;

/** Authenticated peer and the user's last local channel choices. Never part of exported settings. */
final class RememberedPeer {
    final String host, mode, code;
    final int port, flags;
    final boolean resumeOnOpen;

    RememberedPeer(String host, int port, String mode, String code, int flags, boolean resumeOnOpen) {
        if (host == null || host.trim().isEmpty() || host.length() > 253
                || host.chars().anyMatch(value -> Character.isWhitespace(value) || Character.isISOControl(value)))
            throw new IllegalArgumentException("Dirección del PC recordado inválida");
        if (port < 1024 || port > 65535 || mode == null || !mode.matches("lan|wifiDirect|usb"))
            throw new IllegalArgumentException("Conexión recordada inválida");
        if (code == null || !code.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}(?::T[12])?"))
            throw new IllegalArgumentException("Emparejamiento recordado inválido");
        if ((flags & ~3) != 0) throw new IllegalArgumentException("Canales recordados inválidos");
        this.host = host; this.port = port; this.mode = mode;
        this.code = code.toUpperCase(Locale.ROOT); this.flags = flags; this.resumeOnOpen = resumeOnOpen;
    }

    boolean matchesEndpoint(String host, int port, String mode) {
        return this.host.equalsIgnoreCase(host) && this.port == port && this.mode.equals(mode);
    }

    boolean matchesIdentity(String pairCode) {
        return pairCode != null && pairCode.matches("[0-9a-fA-F]{32}:[0-9a-fA-F]{64}(?::T[12])?")
                && code.substring(0, 97).equalsIgnoreCase(pairCode.substring(0, 97));
    }

    RememberedPeer withChannels(int selectedFlags) {
        return new RememberedPeer(host, port, mode, code, selectedFlags, resumeOnOpen);
    }

    RememberedPeer disconnected() {
        return new RememberedPeer(host, port, mode, code, 0, false);
    }

    /** Called only after the TLS pin and pairing secret were accepted. */
    static RememberedPeer authenticated(String host, int port, String mode, String code, RememberedPeer previous) {
        int flags = previous != null && previous.matchesIdentity(code) ? previous.flags : 0;
        return new RememberedPeer(host, port, mode, code, flags, true);
    }

    int permittedFlags(boolean authenticated, boolean activityVisible, boolean microphonePermission) {
        if (!authenticated || !activityVisible) return 0;
        return microphonePermission ? flags : flags & ~1;
    }

    byte[] encode() throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        try (DataOutputStream output = new DataOutputStream(bytes)) {
            output.writeInt(1); output.writeUTF(host); output.writeInt(port); output.writeUTF(mode);
            output.writeUTF(code); output.writeByte(flags); output.writeBoolean(resumeOnOpen);
        }
        return bytes.toByteArray();
    }

    static RememberedPeer decode(byte[] value) throws IOException {
        if (value == null || value.length > 2048) throw new IOException("Emparejamiento inválido");
        try (DataInputStream input = new DataInputStream(new ByteArrayInputStream(value))) {
            if (input.readInt() != 1) throw new IOException("Versión de emparejamiento desconocida");
            RememberedPeer peer = new RememberedPeer(input.readUTF(), input.readInt(), input.readUTF(),
                    input.readUTF(), input.readUnsignedByte(), input.readBoolean());
            if (input.available() != 0) throw new IOException("Datos de emparejamiento adicionales");
            return peer;
        } catch (IllegalArgumentException error) { throw new IOException("Emparejamiento inválido", error); }
    }
}
