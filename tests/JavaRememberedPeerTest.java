package com.oscuma.audioshare;

import java.util.Base64;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;

/** Actual AES-GCM round trips, tamper rejection and authenticated identity scoping. */
public final class JavaRememberedPeerTest {
    private static void require(boolean condition, String message) { if (!condition) throw new AssertionError(message); }
    public static void main(String[] args) throws Exception {
        String code = "A".repeat(32) + ":" + "B".repeat(64) + ":T2";
        RememberedPeer peer = new RememberedPeer("192.168.1.20", 49821, "lan", code, 3, true);
        KeyGenerator generator = KeyGenerator.getInstance("AES"); generator.init(256); SecretKey key = generator.generateKey();
        String first = PeerEncryption.seal(key, peer), second = PeerEncryption.seal(key, peer);
        require(!first.equals(second), "Each save uses a fresh random GCM IV");
        RememberedPeer restored = PeerEncryption.open(key, first);
        require(restored.code.equals(code) && restored.flags == 3 && restored.resumeOnOpen, "Peer and choices survive encrypted reload");
        require(restored.matchesEndpoint("192.168.1.20", 49821, "lan"), "Exact saved connection can reuse its credential");
        require(!restored.matchesEndpoint("192.168.1.21", 49821, "lan"), "Unknown endpoint cannot borrow the saved credential");
        require(restored.permittedFlags(false, true, true) == 0, "Never restore before authentication");
        require(restored.permittedFlags(true, false, true) == 0, "Never start audio from hidden Activity");
        require(restored.permittedFlags(true, true, false) == 2, "Mic permission does not block playback");
        require(restored.disconnected().flags == 0 && !restored.disconnected().resumeOnOpen, "Explicit Disconnect clears activation intent");
        require(restored.withChannels(0).resumeOnOpen, "Pause preserves the idle connection preference");
        require(RememberedPeer.authenticated(restored.host, restored.port, restored.mode, code, restored).flags == 3, "Same authenticated identity preserves choices");
        require(RememberedPeer.authenticated(restored.host, restored.port, restored.mode, "C".repeat(32) + ":" + "D".repeat(64), restored).flags == 0,
                "Another authenticated PC starts with channels off");
        byte[] changed = Base64.getDecoder().decode(first); changed[changed.length - 1] ^= 1;
        for (String damaged : new String[]{Base64.getEncoder().encodeToString(changed), first.substring(0, first.length() - 4), "invalid"}) {
            boolean rejected = false;
            try { PeerEncryption.open(key, damaged); } catch (Exception expected) { rejected = true; }
            require(rejected, "Tampered or incomplete pairing cannot restore credentials or flags");
        }
        boolean rejected = false;
        try { PeerEncryption.open(generator.generateKey(), first); } catch (Exception expected) { rejected = true; }
        require(rejected, "Copying the encrypted peer to a different key cannot restore it");
        System.out.println("PASS remembered peer AES-GCM, authenticated identity and explicit restoration choices");
    }
}
