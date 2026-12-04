package com.oscuma.audioshare;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.view.KeyEvent;
import com.google.zxing.BarcodeFormat;
import com.google.zxing.DecodeHintType;
import com.google.zxing.client.android.Intents;
import com.google.zxing.integration.android.IntentIntegrator;
import com.journeyapps.barcodescanner.BarcodeResult;
import com.journeyapps.barcodescanner.CaptureManager;
import com.journeyapps.barcodescanner.DecoratedBarcodeView;
import com.journeyapps.barcodescanner.DefaultDecoderFactory;
import com.journeyapps.barcodescanner.camera.CameraSettings;
import java.util.Collections;

/** Dedicated pairing screen; JourneyApps still owns camera permissions and capture lifecycle. */
public final class PairingQrCaptureActivity extends Activity {
    private DecoratedBarcodeView scanner;
    private PairingCaptureManager capture;
    private boolean cancelled;

    static Intent createIntent(Activity caller) {
        return new IntentIntegrator(caller)
                .setCaptureActivity(PairingQrCaptureActivity.class)
                .setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
                // The manifest requests portrait. Do not lock the previous screen's orientation
                // while Android is still applying that request.
                .setOrientationLocked(false)
                .setPrompt(caller.getString(R.string.pairing_qr_frame_hint))
                .setBeepEnabled(false).setBarcodeImageEnabled(false)
                .addExtra(DecodeHintType.TRY_HARDER.name(), true)
                .addExtra(Intents.Scan.SHOW_MISSING_CAMERA_PERMISSION_DIALOG, true)
                .addExtra(Intents.Scan.MISSING_CAMERA_PERMISSION_DIALOG_MESSAGE,
                        caller.getString(R.string.pairing_qr_camera_permission))
                .createScanIntent();
    }

    @Override protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_pairing_qr);
        scanner = findViewById(R.id.zxing_barcode_scanner);
        capture = new PairingCaptureManager();
        capture.initializeFromIntent(getIntent(), savedInstanceState);

        CameraSettings settings = scanner.getCameraSettings();
        // JourneyApps selects the first rear camera for -1, or the available camera
        // on front-only devices. No camera is opened before its runtime permission.
        settings.setRequestedCameraId(-1);
        settings.setAutoFocusEnabled(true);
        // Its camera configuration chooses continuous-picture, continuous-video,
        // then auto, using only modes reported by the actual camera.
        settings.setContinuousFocusEnabled(true);
        scanner.setCameraSettings(settings);
        scanner.setDecoderFactory(new DefaultDecoderFactory(
                Collections.singletonList(BarcodeFormat.QR_CODE),
                Collections.singletonMap(DecodeHintType.TRY_HARDER, Boolean.TRUE),
                null, Intents.Scan.NORMAL_SCAN));
        scanner.getViewFinder().setLaserVisibility(false);
        findViewById(R.id.pairing_qr_cancel).setOnClickListener(view -> cancelScan());
        capture.decode();
    }

    private void cancelScan() {
        cancelled = true;
        scanner.getBarcodeView().stopDecoding();
        setResult(RESULT_CANCELED);
        capture.cancelAndFinish();
    }

    private final class PairingCaptureManager extends CaptureManager {
        PairingCaptureManager() { super(PairingQrCaptureActivity.this, scanner); }

        void cancelAndFinish() { closeAndFinish(); }

        @Override protected void returnResult(BarcodeResult result) {
            // A decoded frame may already be queued when Cancel is pressed.
            if (!cancelled && !isFinishing() && !isDestroyed()) super.returnResult(result);
        }
    }

    @Override public void onBackPressed() { cancelScan(); }

    @Override protected void onResume() {
        super.onResume();
        if (!cancelled && !isFinishing()) capture.onResume();
    }

    @Override protected void onPause() {
        super.onPause();
        capture.onPause();
    }

    @Override protected void onDestroy() {
        super.onDestroy();
        capture.onDestroy();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        capture.onSaveInstanceState(state);
    }

    @Override public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        if (!cancelled && !isFinishing()) capture.onRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    @Override public boolean onKeyDown(int keyCode, KeyEvent event) {
        return scanner.onKeyDown(keyCode, event) || super.onKeyDown(keyCode, event);
    }
}
