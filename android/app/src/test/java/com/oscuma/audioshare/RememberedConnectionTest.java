package com.oscuma.audioshare;

import android.Manifest;
import android.app.Notification;
import android.content.Intent;
import android.os.Looper;
import java.io.IOException;
import java.util.function.Consumer;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ServiceController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.util.ReflectionHelpers;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

/** Exercises the real service lifecycle; storage uses the production AES-GCM
 * envelope with a JVM key because Robolectric has no device Android Keystore.
 * No socket, microphone or speaker is started by this test. */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = 34)
@LooperMode(LooperMode.Mode.PAUSED)
public class RememberedConnectionTest {
    private static final String HOST = "192.168.1.20";
    private static final int PORT = 49821;
    private static final String CODE = "A".repeat(32) + ":" + "B".repeat(64) + ":T2";
    private static final AudioService.Listener VISIBLE = service -> { };

    private static final class EncryptedMemoryStore implements PeerStore {
        final SecretKey key;
        String encrypted;
        EncryptedMemoryStore() throws Exception {
            KeyGenerator generator = KeyGenerator.getInstance("AES"); generator.init(256); key = generator.generateKey();
        }
        @Override public RememberedPeer load() {
            if (encrypted == null) return null;
            try { return PeerEncryption.open(key, encrypted); } catch (Exception failure) { throw new AssertionError(failure); }
        }
        @Override public boolean save(RememberedPeer peer) {
            try { encrypted = PeerEncryption.seal(key, peer); return true; } catch (Exception failure) { throw new AssertionError(failure); }
        }
        @Override public boolean clear() { encrypted = null; return true; }
        @Override public String problem() { return ""; }
    }

    private static AudioService inject(ServiceController<AudioService> controller, PeerStore store) {
        controller.create();
        AudioService service = controller.get();
        ReflectionHelpers.setField(service, "peerStore", store);
        ReflectionHelpers.setField(service, "rememberedPeer", store.load());
        return service;
    }

    private static Session pendingConnection(AudioService service, String code) {
        AudioDevices unavailable = new AudioDevices() {
            @Override public Microphone openMicrophone(boolean echo, Consumer<String> status) throws IOException {
                throw new AssertionError("This service-lifecycle test must not open audio hardware");
            }
            @Override public Speaker openSpeaker() throws IOException {
                throw new AssertionError("This service-lifecycle test must not open audio hardware");
            }
        };
        Session session = new Session(HOST, PORT, code, false, unavailable, service);
        ReflectionHelpers.setField(service, "session", session);
        ReflectionHelpers.setField(service, "connectingPeer", new RememberedPeer(HOST, PORT, "lan", code, 0, true));
        return session;
    }

    private static void authenticate(AudioService service, String code) {
        service.connected(pendingConnection(service, code));
        shadowOf(Looper.getMainLooper()).idle();
    }

    @Test public void closingAndReopeningRestoresAuthenticatedPeerAndChannels() throws Exception {
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.RECORD_AUDIO);
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        ServiceController<AudioService> first = Robolectric.buildService(AudioService.class);
        AudioService original = inject(first, store); original.observe(VISIBLE);
        Session pending = pendingConnection(original, CODE);
        assertNull("A scanned code or connection attempt is not a remembered peer", store.load());
        assertEquals(0, original.localFlags());
        original.connected(pending); shadowOf(Looper.getMainLooper()).idle();
        original.setFlags(3);
        assertEquals(3, store.load().flags);
        assertFalse("Persistent data must not contain the pairing secret", store.encrypted.contains(CODE));
        original.onTaskRemoved(new Intent());
        assertTrue("Removing Recents must leave the foreground audio session alive", original.isRunning());
        assertEquals(3, original.localFlags());
        assertNotNull(shadowOf(original).getLastForegroundNotification());
        assertFalse("The notification must stay attached after Recents is removed", shadowOf(original).isForegroundStopped());
        first.destroy();
        assertEquals(3, store.load().flags);
        assertTrue(store.load().resumeOnOpen);

        ServiceController<AudioService> second = Robolectric.buildService(AudioService.class);
        AudioService reopened = inject(second, store);
        assertNull("Service creation alone must not reconnect", reopened.rememberedConnectIntent());
        assertEquals(0, reopened.localFlags());
        reopened.observe(VISIBLE);
        Intent resume = reopened.rememberedConnectIntent();
        assertNotNull(resume); assertEquals(CODE, resume.getStringExtra("code"));
        assertEquals(HOST, resume.getStringExtra("host")); assertEquals(PORT, resume.getIntExtra("port", 0));
        pendingConnection(reopened, CODE);
        assertEquals("Remembered switches remain off until authentication completes", 0, reopened.localFlags());
        Session current = ReflectionHelpers.getField(reopened, "session");
        reopened.connected(current); shadowOf(Looper.getMainLooper()).idle();
        assertEquals(3, reopened.localFlags());
        second.destroy();
    }

    @Test public void pausePersistsZeroAndDisconnectDisablesFutureAutomaticResume() throws Exception {
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.RECORD_AUDIO);
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store); service.observe(VISIBLE); authenticate(service, CODE);
        service.setFlags(3); service.setFlags(0);
        assertEquals(0, store.load().flags); assertTrue(store.load().resumeOnOpen);
        service.setFlags(3); service.disconnect();
        assertEquals(0, store.load().flags); assertFalse(store.load().resumeOnOpen);
        assertEquals("Manual reconnection may reuse the authenticated peer", CODE, service.rememberedCode(HOST, PORT, ConnectionMode.LAN));
        assertNull(service.rememberedConnectIntent());
        controller.destroy();
        ServiceController<AudioService> reopenedController = Robolectric.buildService(AudioService.class);
        AudioService reopened = inject(reopenedController, store); reopened.observe(VISIBLE);
        assertNull("Explicit Disconnect remains disconnected after reopening", reopened.rememberedConnectIntent());
        reopenedController.destroy();
    }

    @Test public void restorationWaitsForVisibleActivityAndRespectsRevokedMicPermission() throws Exception {
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        store.save(new RememberedPeer(HOST, PORT, "lan", CODE, 3, true));
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store);
        authenticate(service, CODE);
        assertEquals("No channel is enabled while the Activity is absent", 0, service.localFlags());
        service.observe(VISIBLE);
        assertEquals("Playback can resume without permission to record the microphone", 2, service.localFlags());
        assertEquals("The remembered choice is not rewritten by an OS permission failure", 3, store.load().flags);
        service.setFlags(0); assertEquals(0, store.load().flags);
        controller.destroy();
    }

    @Test public void pauseDuringAuthenticationCancelsRememberedChannelRestoration() throws Exception {
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.RECORD_AUDIO);
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        store.save(new RememberedPeer(HOST, PORT, "lan", CODE, 3, true));
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store); service.observe(VISIBLE);
        Session pending = pendingConnection(service, CODE);
        service.setFlags(0);
        service.connected(pending); shadowOf(Looper.getMainLooper()).idle();
        assertEquals(0, service.localFlags()); assertEquals(0, store.load().flags);
        controller.destroy();
    }

    @Test public void differentAuthenticatedPcCannotInheritOldChannelsAndForgetRemovesPeer() throws Exception {
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.RECORD_AUDIO);
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        store.save(new RememberedPeer(HOST, PORT, "lan", CODE, 3, true));
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store); service.observe(VISIBLE);
        String different = "C".repeat(32) + ":" + "D".repeat(64) + ":T2";
        authenticate(service, different);
        assertEquals(0, service.localFlags()); assertEquals(different, store.load().code);
        String exported = service.preferences().exportJson();
        assertFalse(exported.contains(different)); assertFalse(exported.contains("resumeOnOpen"));
        service.forgetPairing(); assertNull(store.load()); assertNull(service.rememberedPeer());
        assertFalse(service.isRunning()); controller.destroy();
    }

    @Test public void backgroundNotificationActionsReallyPauseAndDisconnectRememberedChannels() throws Exception {
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.RECORD_AUDIO);
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store); service.observe(VISIBLE); authenticate(service, CODE);
        service.setFlags(3); service.observe(null); service.onTaskRemoved(new Intent());
        Notification notification = shadowOf(service).getLastForegroundNotification();
        assertEquals("Pausar audio", notification.actions[1].title.toString());
        service.onStartCommand(shadowOf(notification.actions[1].actionIntent).getSavedIntent(), 0, 21);
        assertTrue(service.isRunning()); assertEquals(0, service.localFlags());
        assertEquals(0, store.load().flags); assertTrue(store.load().resumeOnOpen);
        assertEquals("Desconectar", notification.actions[0].title.toString());
        service.onStartCommand(shadowOf(notification.actions[0].actionIntent).getSavedIntent(), 0, 22);
        assertFalse(service.isRunning()); assertTrue(shadowOf(service).isForegroundStopped());
        assertEquals(0, store.load().flags); assertFalse(store.load().resumeOnOpen);
        controller.destroy();
    }

    @Test public void importingSettingsAndApplyingProfilesCannotStorePairingOrStartAudio() throws Exception {
        EncryptedMemoryStore store = new EncryptedMemoryStore();
        ServiceController<AudioService> controller = Robolectric.buildService(AudioService.class);
        AudioService service = inject(controller, store); service.observe(VISIBLE);
        service.applySettings(service.preferences().profile("voice"));
        String exported = service.preferences().exportJson();
        service.applySettings(service.preferences().importCandidate(exported));
        PairingRequest.parse("oscumaaudio://pair?v=1&host=" + HOST + "&port=" + PORT + "&code=" + CODE);
        assertNull(store.load()); assertFalse(service.isRunning()); assertEquals(0, service.localFlags());
        assertNull(service.rememberedConnectIntent());
        controller.destroy();
    }
}
