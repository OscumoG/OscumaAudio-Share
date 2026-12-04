package com.oscuma.audioshare;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.hardware.Camera;
import android.net.Uri;
import android.os.Looper;
import com.google.zxing.BarcodeFormat;
import com.google.zxing.Result;
import com.google.zxing.ResultPoint;
import com.google.zxing.client.android.Intents;
import com.google.zxing.integration.android.IntentIntegrator;
import com.google.zxing.integration.android.IntentResult;
import com.journeyapps.barcodescanner.BarcodeCallback;
import com.journeyapps.barcodescanner.BarcodeResult;
import com.journeyapps.barcodescanner.CaptureActivity;
import com.journeyapps.barcodescanner.CaptureManager;
import com.journeyapps.barcodescanner.DecoratedBarcodeView;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.LooperMode;
import org.robolectric.shadows.ShadowAlertDialog;
import org.robolectric.shadows.ShadowCamera;
import org.robolectric.util.ReflectionHelpers;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

/** Exercises the actual scanner Activity and merged Android resources.
 * Camera frames are not simulated: QR completion uses a synthetic decoder
 * result and does not claim to validate optical recognition on a phone. */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = 34)
@LooperMode(LooperMode.Mode.PAUSED)
public class QrCaptureActivityTest {
    private static Intent scanIntent() {
        return new Intent(Intents.Scan.ACTION)
                .putExtra(Intents.Scan.FORMATS, "QR_CODE")
                .putExtra(Intents.Scan.PROMPT_MESSAGE, "Escanea el QR de OscumaAudio Share en tu PC")
                .putExtra(Intents.Scan.BEEP_ENABLED, false);
    }

    @Test public void scannerInflatesAndRequestsCameraPermission() {
        try (ActivityController<CaptureActivity> controller = Robolectric.buildActivity(CaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            CaptureActivity activity = controller.get();
            DecoratedBarcodeView scanner = activity.findViewById(com.google.zxing.client.android.R.id.zxing_barcode_scanner);
            assertNotNull("The scanner must inflate its actual view resources", scanner);
            assertEquals("Escanea el QR de OscumaAudio Share en tu PC", scanner.getStatusView().getText().toString());
            assertFalse(activity.isFinishing());
            assertArrayEquals(new String[]{Manifest.permission.CAMERA}, shadowOf(activity).getLastRequestedPermission().requestedPermissions);
            assertEquals(PackageManager.PERMISSION_DENIED, activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }

    @Test public void cancelReturnsToCallerWithoutAnAudioPermission() {
        try (ActivityController<CaptureActivity> controller = Robolectric.buildActivity(CaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            controller.get().onBackPressed();
            assertTrue(controller.get().isFinishing());
            assertEquals(Activity.RESULT_CANCELED, shadowOf(controller.get()).getResultCode());
            assertEquals(PackageManager.PERMISSION_DENIED, controller.get().checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }

    @Test public void deniedCameraPermissionExplainsAndReturnsCanceled() {
        try (ActivityController<CaptureActivity> controller = Robolectric.buildActivity(CaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            CaptureActivity activity = controller.get();
            activity.onRequestPermissionsResult(CaptureManager.getCameraPermissionReqCode(),
                    new String[]{Manifest.permission.CAMERA}, new int[]{PackageManager.PERMISSION_DENIED});
            AlertDialog explanation = ShadowAlertDialog.getLatestAlertDialog();
            assertNotNull("Denial must have a native explanation instead of crashing", explanation);
            explanation.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(activity.isFinishing());
            assertEquals(Activity.RESULT_CANCELED, shadowOf(activity).getResultCode());
            assertTrue(shadowOf(activity).getResultIntent().getBooleanExtra(Intents.Scan.MISSING_CAMERA_PERMISSION, false));
        }
    }

    @Test public void grantedCameraPermissionOpensAndPauseReleasesTheScanner() {
        Camera.CameraInfo info = new Camera.CameraInfo();
        info.facing = Camera.CameraInfo.CAMERA_FACING_BACK;
        info.orientation = 90;
        ShadowCamera.addCameraInfo(0, info);
        shadowOf(RuntimeEnvironment.getApplication()).grantPermissions(Manifest.permission.CAMERA);
        try (ActivityController<CaptureActivity> controller = Robolectric.buildActivity(CaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            CaptureActivity activity = controller.get();
            DecoratedBarcodeView scanner = activity.findViewById(com.google.zxing.client.android.R.id.zxing_barcode_scanner);
            assertNull("A granted permission must not prompt again", shadowOf(activity).getLastRequestedPermission());
            assertNotNull("Resume must create the scanner's actual camera controller", scanner.getBarcodeView().getCameraInstance());
            controller.pause();
            assertNull("Leaving the scanner must release its camera controller", scanner.getBarcodeView().getCameraInstance());
            assertEquals(PackageManager.PERMISSION_DENIED, activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }

    @Test public void decodedQrReturnsThePairingDataThroughTheRealScannerCallback() {
        String code = "A".repeat(32) + ":" + "B".repeat(64) + ":T2";
        String content = "oscumaaudio://pair?v=1&host=192.168.1.20&port=49821&code=" + Uri.encode(code) + "&mode=lan";
        try (ActivityController<CaptureActivity> controller = Robolectric.buildActivity(CaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            CaptureActivity activity = controller.get();
            CaptureManager manager = ReflectionHelpers.getField(activity, "capture");
            BarcodeCallback callback = ReflectionHelpers.getField(manager, "callback");
            callback.barcodeResult(new BarcodeResult(new Result(content, new byte[0], new ResultPoint[0], BarcodeFormat.QR_CODE), null));
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(activity.isFinishing());
            assertEquals(Activity.RESULT_OK, shadowOf(activity).getResultCode());
            IntentResult result = IntentIntegrator.parseActivityResult(IntentIntegrator.REQUEST_CODE,
                    shadowOf(activity).getResultCode(), shadowOf(activity).getResultIntent());
            assertNotNull(result);
            assertEquals(content, result.getContents());
            PairingRequest pairing = PairingRequest.parse(result.getContents());
            assertEquals("192.168.1.20", pairing.host);
            assertEquals(49821, pairing.port);
            assertEquals(code, pairing.code);
            assertEquals("lan", pairing.mode);
            assertEquals(PackageManager.PERMISSION_DENIED, activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }
}
