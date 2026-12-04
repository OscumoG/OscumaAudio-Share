package com.oscuma.audioshare;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.io.IOException;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;

/** AES-GCM encrypted private preferences with a non-exportable Android Keystore key. */
final class AndroidPeerStore implements PeerStore {
    private static final String ALIAS = "OscumaAudioShare.Pairing.v1";
    private final SharedPreferences preferences;
    private String problem = "";

    AndroidPeerStore(Context context) {
        preferences = context.getSharedPreferences("com.oscuma.audioshare.remembered_peer.v1", Context.MODE_PRIVATE);
    }

    @Override public RememberedPeer load() {
        Object stored = preferences.getAll().get("sealed");
        if (stored == null) return null;
        try {
            if (!(stored instanceof String)) throw new IOException("Formato inválido");
            RememberedPeer result = PeerEncryption.open(key(false), (String) stored);
            problem = ""; return result;
        } catch (GeneralSecurityException | IOException | RuntimeException failure) {
            problem = "No se pudo recuperar el PC recordado. Vuelve a emparejarlo.";
            return null;
        }
    }

    @Override public boolean save(RememberedPeer peer) {
        try {
            String sealed = PeerEncryption.seal(key(true), peer);
            if (!preferences.edit().putString("sealed", sealed).commit()) throw new IOException("No se pudo guardar");
            problem = ""; return true;
        } catch (GeneralSecurityException | IOException | RuntimeException failure) {
            problem = "La sesión funciona, pero Android no pudo guardar el emparejamiento de forma segura.";
            return false;
        }
    }

    @Override public boolean clear() {
        boolean cleared = preferences.edit().remove("sealed").commit();
        try {
            KeyStore keys = KeyStore.getInstance("AndroidKeyStore"); keys.load(null);
            keys.deleteEntry(ALIAS);
        } catch (GeneralSecurityException | IOException | RuntimeException ignored) {
            // The ciphertext is already removed. Never write an unencrypted fallback.
        }
        problem = cleared ? "" : "Android no pudo borrar el emparejamiento guardado.";
        return cleared;
    }

    @Override public String problem() { return problem; }

    private static SecretKey key(boolean create) throws GeneralSecurityException, IOException {
        KeyStore keys = KeyStore.getInstance("AndroidKeyStore"); keys.load(null);
        java.security.Key existing = keys.getKey(ALIAS, null);
        if (existing instanceof SecretKey) return (SecretKey) existing;
        if (!create) throw new GeneralSecurityException("Clave de emparejamiento no disponible");
        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore");
        generator.init(new KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256).setRandomizedEncryptionRequired(true).setUserAuthenticationRequired(false).build());
        return generator.generateKey();
    }
}
