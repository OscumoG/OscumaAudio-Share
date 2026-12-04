package com.oscuma.audioshare;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.ActivityInfo;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.ImageFormat;
import android.graphics.Rect;
import android.hardware.Camera;
import android.net.Uri;
import android.os.Looper;
import android.widget.TextView;
import com.google.zxing.BarcodeFormat;
import com.google.zxing.RGBLuminanceSource;
import com.google.zxing.Result;
import com.google.zxing.ResultPoint;
import com.google.zxing.client.android.Intents;
import com.google.zxing.client.android.camera.open.OpenCameraInterface;
import com.google.zxing.common.BitMatrix;
import com.google.zxing.integration.android.IntentIntegrator;
import com.google.zxing.integration.android.IntentResult;
import com.google.zxing.oned.Code128Writer;
import com.journeyapps.barcodescanner.BarcodeCallback;
import com.journeyapps.barcodescanner.BarcodeResult;
import com.journeyapps.barcodescanner.BarcodeView;
import com.journeyapps.barcodescanner.CaptureManager;
import com.journeyapps.barcodescanner.DecoratedBarcodeView;
import com.journeyapps.barcodescanner.Decoder;
import com.journeyapps.barcodescanner.Size;
import com.journeyapps.barcodescanner.SourceData;
import com.journeyapps.barcodescanner.camera.CameraConfigurationUtils;
import com.journeyapps.barcodescanner.camera.CameraSettings;
import com.journeyapps.barcodescanner.camera.CenterCropStrategy;
import com.journeyapps.barcodescanner.camera.DisplayConfiguration;
import java.io.InputStream;
import java.util.Arrays;
import java.util.Collections;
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
import org.robolectric.util.ReflectionHelpers.ClassParameter;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

/** Exercises the actual pairing Activity, native permissions, crop mapping and QR decoder.
 * The image fixture is a browser capture of our real QR renderer with fake credentials.
 * Camera frames are synthetic; these checks do not establish physical camera performance. */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = 34)
@LooperMode(LooperMode.Mode.PAUSED)
public class QrCaptureActivityTest {
    private static Intent scanIntent() {
        try (ActivityController<Activity> caller = Robolectric.buildActivity(Activity.class).create()) {
            return PairingQrCaptureActivity.createIntent(caller.get());
        }
    }

    @Test public void scannerInflatesAndRequestsCameraPermission() {
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            PairingQrCaptureActivity activity = controller.get();
            DecoratedBarcodeView scanner = activity.findViewById(com.google.zxing.client.android.R.id.zxing_barcode_scanner);
            assertNotNull("The scanner must inflate its actual view resources", scanner);
            assertTrue(scanner.getBarcodeView() instanceof PairingQrBarcodeView);
            assertTrue(scanner.getViewFinder() instanceof PairingQrViewfinder);
            assertEquals(activity.getString(R.string.pairing_qr_frame_hint),
                    ((TextView) activity.findViewById(R.id.pairing_qr_instruction)).getText().toString());
            assertFalse(ReflectionHelpers.getField(scanner.getViewFinder(), "laserVisibility"));
            assertFalse(activity.isFinishing());
            assertArrayEquals(new String[]{Manifest.permission.CAMERA}, shadowOf(activity).getLastRequestedPermission().requestedPermissions);
            assertEquals(PackageManager.PERMISSION_DENIED, activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }

    @Test public void cancelReturnsToCallerWithoutAnAudioPermission() {
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            controller.get().onBackPressed();
            assertTrue(controller.get().isFinishing());
            assertEquals(Activity.RESULT_CANCELED, shadowOf(controller.get()).getResultCode());
            assertEquals(PackageManager.PERMISSION_DENIED, controller.get().checkSelfPermission(Manifest.permission.RECORD_AUDIO));
        }
    }

    @Test public void deniedCameraPermissionExplainsAndReturnsCanceled() {
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            PairingQrCaptureActivity activity = controller.get();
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
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            PairingQrCaptureActivity activity = controller.get();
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
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            PairingQrCaptureActivity activity = controller.get();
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

    @Test public void launchTargetsPrivatePortraitQrActivityWithoutLockingThePreviousOrientation() throws Exception {
        Intent intent = scanIntent();
        assertEquals(PairingQrCaptureActivity.class.getName(), intent.getComponent().getClassName());
        assertEquals("QR_CODE", intent.getStringExtra(Intents.Scan.FORMATS));
        assertFalse(intent.getBooleanExtra(Intents.Scan.ORIENTATION_LOCKED, true));
        ActivityInfo info = RuntimeEnvironment.getApplication().getPackageManager().getActivityInfo(intent.getComponent(), 0);
        assertFalse(info.exported);
        assertEquals(ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT, info.screenOrientation);
    }

    @Test public void cancelButtonWinsOverAnAlreadyQueuedQrAndLatePermissionGrant() {
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent())) {
            controller.create().start().resume().visible();
            PairingQrCaptureActivity activity = controller.get();
            CaptureManager manager = ReflectionHelpers.getField(activity, "capture");
            BarcodeCallback callback = ReflectionHelpers.getField(manager, "callback");
            callback.barcodeResult(new BarcodeResult(new Result("queued", null, new ResultPoint[0], BarcodeFormat.QR_CODE), null));
            activity.findViewById(R.id.pairing_qr_cancel).performClick();
            activity.onRequestPermissionsResult(CaptureManager.getCameraPermissionReqCode(),
                    new String[]{Manifest.permission.CAMERA}, new int[]{PackageManager.PERMISSION_GRANTED});
            shadowOf(Looper.getMainLooper()).idle();
            assertTrue(activity.isFinishing());
            assertEquals(Activity.RESULT_CANCELED, shadowOf(activity).getResultCode());
            assertNull(shadowOf(activity).getResultIntent());
            DecoratedBarcodeView scanner = activity.findViewById(R.id.zxing_barcode_scanner);
            assertNull("A cancelled scanner must not reopen for a late permission result", scanner.getBarcodeView().getCameraInstance());
        }
    }

    @Test public void prefersRearCameraAndUsesOnlySupportedContinuousOrAutoFocus() {
        Camera.CameraInfo front = new Camera.CameraInfo();
        front.facing = Camera.CameraInfo.CAMERA_FACING_FRONT;
        ShadowCamera.addCameraInfo(0, front);
        Camera.CameraInfo rear = new Camera.CameraInfo();
        rear.facing = Camera.CameraInfo.CAMERA_FACING_BACK;
        ShadowCamera.addCameraInfo(1, rear);
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent()).create()) {
            DecoratedBarcodeView scanner = controller.get().findViewById(R.id.zxing_barcode_scanner);
            CameraSettings settings = scanner.getCameraSettings();
            assertEquals(1, OpenCameraInterface.getCameraId(settings.getRequestedCameraId()));
            assertTrue(settings.isAutoFocusEnabled());
            assertEquals(CameraSettings.FocusMode.CONTINUOUS, settings.getFocusMode());
            Camera camera = Camera.open(1);
            try {
                Camera.Parameters parameters = camera.getParameters();
                shadowOf(parameters).setSupportedFocusModes(Camera.Parameters.FOCUS_MODE_AUTO, Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
                CameraConfigurationUtils.setFocus(parameters, settings.getFocusMode(), false);
                assertEquals(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE, parameters.getFocusMode());
                shadowOf(parameters).setSupportedFocusModes(Camera.Parameters.FOCUS_MODE_AUTO);
                CameraConfigurationUtils.setFocus(parameters, settings.getFocusMode(), false);
                assertEquals("A camera without continuous focus must fall back to supported auto focus",
                        Camera.Parameters.FOCUS_MODE_AUTO, parameters.getFocusMode());
            } finally { camera.release(); }
            assertNull("Choosing focus must not open the scanner before permission", scanner.getBarcodeView().getCameraInstance());
        }
    }

    @Test public void squareGuideFixesTheLibraryLandscapeRectangleAndStaysInsideVisiblePreview() {
        BarcodeView original = new BarcodeView(RuntimeEnvironment.getApplication());
        Rect landscape = new Rect(0, 0, 1000, 600);
        Rect originalFrame = ReflectionHelpers.callInstanceMethod(original, "calculateFramingRect",
                ClassParameter.from(Rect.class, landscape), ClassParameter.from(Rect.class, landscape));
        assertTrue("Reproduce the library's wide barcode rectangle in its default landscape Activity",
                originalFrame.width() > originalFrame.height() * 1.5);

        PairingQrBarcodeView square = new PairingQrBarcodeView(RuntimeEnvironment.getApplication(), null);
        Rect[][] cases = {
                {landscape, landscape},
                {new Rect(0, 0, 1080, 1920), new Rect(-180, 0, 1260, 1920)},
                {new Rect(0, 0, 360, 360), new Rect(0, -80, 360, 440)},
                {new Rect(0, 0, 900, 400), new Rect(70, 0, 830, 400)},
                {new Rect(0, 0, 320, 481), new Rect(0, 40, 320, 441)}
        };
        for (Rect[] entry : cases) {
            Rect frame = square.calculateFramingRect(entry[0], entry[1]);
            Rect visible = new Rect(entry[0]);
            assertTrue(visible.intersect(entry[1]));
            assertEquals("Guide must stay square for portrait, tablet and multi-window layouts", frame.width(), frame.height());
            assertTrue(visible.contains(frame));
            assertTrue("The guide must use most of the available image", frame.width() >= Math.min(visible.width(), visible.height()) * 0.88);
            assertEquals(visible.exactCenterX(), frame.exactCenterX(), 0.5);
            assertEquals(visible.exactCenterY(), frame.exactCenterY(), 0.5);
        }
        assertTrue(square.calculateFramingRect(new Rect(0, 0, 10, 10), new Rect(20, 20, 30, 30)).isEmpty());
    }

    @Test public void actualBrowserQrDecodesThroughMappedCameraCropAtAllSensorRotations() throws Exception {
        // Captured from ui/app.js + vendor/qrcode.js in Chromium at alpha.11.
        // Fake credentials: SHA256("test-secret-lan")[0:32] and SHA256("test-fingerprint-lan").
        String expected = "oscumaaudio://pair?v=1&host=192.168.1.20&port=49821&code="
                + "19311405CF8146E54FB608A871865B7A%3A"
                + "A3720C09D87DBCCCC0D161542043307C6109676D97BAA896043C0D267F114D85%3AT2&mode=lan";
        Bitmap qr;
        try (InputStream input = getClass().getResourceAsStream("/pairing-qr-lan.png")) {
            assertNotNull("The fixture must be the real browser-rendered QR", input);
            qr = BitmapFactory.decodeStream(input);
        }
        assertNotNull(qr);
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent()).create()) {
            DecoratedBarcodeView scanner = controller.get().findViewById(R.id.zxing_barcode_scanner);
            BarcodeView preview = scanner.getBarcodeView();
            Decoder decoder = scanner.getDecoderFactory().createDecoder(Collections.emptyMap());
            for (int[] dimensions : new int[][]{{360, 640, 720, 1280}, {640, 360, 1280, 720}}) {
                configurePreviewGeometry(preview, dimensions[0], dimensions[1], dimensions[2], dimensions[3]);
                Rect guide = preview.getFramingRect();
                Rect crop = preview.getPreviewFramingRect();
                assertEquals(guide.width(), guide.height());
                assertNotNull(crop);
                for (int rotation : new int[]{0, 90, 180, 270}) {
                    int rawWidth = rotation % 180 == 0 ? dimensions[2] : dimensions[3];
                    int rawHeight = rotation % 180 == 0 ? dimensions[3] : dimensions[2];
                    SourceData frame = new SourceData(cameraLuminance(qr, rawWidth, rawHeight),
                            rawWidth, rawHeight, ImageFormat.NV21, rotation);
                    frame.setCropRect(crop);
                    Result result = decoder.decode(frame.createSource());
                    assertNotNull("Real QR must decode inside the actual mapped crop; rotation=" + rotation, result);
                    assertEquals(expected, result.getText());
                    assertEquals("192.168.1.20", PairingRequest.parse(result.getText()).host);
                }
            }
            assertNull("Synthetic frame decoding must not open physical camera hardware", preview.getCameraInstance());
        } finally { qr.recycle(); }
    }

    @Test public void qrDecoderRejectsAnOrdinaryOneDimensionalBarcode() {
        try (ActivityController<PairingQrCaptureActivity> controller = Robolectric.buildActivity(PairingQrCaptureActivity.class, scanIntent()).create()) {
            DecoratedBarcodeView scanner = controller.get().findViewById(R.id.zxing_barcode_scanner);
            BitMatrix barcode = new Code128Writer().encode("123456789012", BarcodeFormat.CODE_128, 440, 140);
            int[] pixels = new int[barcode.getWidth() * barcode.getHeight()];
            for (int y = 0; y < barcode.getHeight(); y++)
                for (int x = 0; x < barcode.getWidth(); x++)
                    pixels[y * barcode.getWidth() + x] = barcode.get(x, y) ? 0xFF000000 : 0xFFFFFFFF;
            Decoder decoder = scanner.getDecoderFactory().createDecoder(Collections.emptyMap());
            assertNull(decoder.decode(new RGBLuminanceSource(barcode.getWidth(), barcode.getHeight(), pixels)));
        }
    }

    private static void configurePreviewGeometry(BarcodeView preview, int width, int height, int sensorWidth, int sensorHeight) {
        Size container = new Size(width, height);
        DisplayConfiguration display = new DisplayConfiguration(0, container);
        display.setPreviewScalingStrategy(new CenterCropStrategy());
        ReflectionHelpers.setField(preview, "containerSize", container);
        ReflectionHelpers.setField(preview, "previewSize", new Size(sensorWidth, sensorHeight));
        ReflectionHelpers.setField(preview, "displayConfiguration", display);
        ReflectionHelpers.callInstanceMethod(preview, "calculateFrames");
    }

    private static byte[] cameraLuminance(Bitmap qr, int width, int height) {
        byte[] frame = new byte[width * height];
        Arrays.fill(frame, (byte) 255);
        int scale = 2;
        int left = (width - qr.getWidth() * scale) / 2;
        int top = (height - qr.getHeight() * scale) / 2;
        for (int y = 0; y < qr.getHeight() * scale; y++) {
            for (int x = 0; x < qr.getWidth() * scale; x++) {
                int pixel = qr.getPixel(x / scale, y / scale);
                int luminance = (((pixel >> 16) & 255) + 2 * ((pixel >> 8) & 255) + (pixel & 255)) / 4;
                frame[(top + y) * width + left + x] = (byte) luminance;
            }
        }
        return frame;
    }
}
