package com.oscuma.audioshare;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.util.Arrays;
import java.util.Base64;
import javax.crypto.Cipher;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Bounded, authenticated envelope. Production keys are supplied by Android Keystore. */
final class PeerEncryption {
    private static final byte[] CONTEXT = "OscumaAudioShare:remembered-peer:v1".getBytes(StandardCharsets.US_ASCII);
    private PeerEncryption() { }

    static String seal(SecretKey key, RememberedPeer peer) throws GeneralSecurityException, IOException {
        byte[] plaintext = peer.encode();
        try {
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.ENCRYPT_MODE, key);
            cipher.updateAAD(CONTEXT);
            byte[] iv = cipher.getIV();
            if (iv == null || iv.length != 12) throw new GeneralSecurityException("IV de emparejamiento no compatible");
            byte[] ciphertext = cipher.doFinal(plaintext);
            byte[] envelope = new byte[1 + iv.length + ciphertext.length];
            envelope[0] = 1;
            System.arraycopy(iv, 0, envelope, 1, iv.length);
            System.arraycopy(ciphertext, 0, envelope, 13, ciphertext.length);
            return Base64.getEncoder().encodeToString(envelope);
        } finally { Arrays.fill(plaintext, (byte) 0); }
    }

    static RememberedPeer open(SecretKey key, String sealed) throws GeneralSecurityException, IOException {
        if (sealed == null || sealed.length() > 4096) throw new IOException("Emparejamiento cifrado inválido");
        byte[] envelope;
        try { envelope = Base64.getDecoder().decode(sealed); }
        catch (IllegalArgumentException error) { throw new IOException("Emparejamiento cifrado inválido", error); }
        if (envelope.length < 29 || envelope[0] != 1) throw new IOException("Emparejamiento cifrado inválido");
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, envelope, 1, 12));
        cipher.updateAAD(CONTEXT);
        byte[] plaintext = cipher.doFinal(envelope, 13, envelope.length - 13);
        try { return RememberedPeer.decode(plaintext); }
        finally { Arrays.fill(plaintext, (byte) 0); }
    }
}
