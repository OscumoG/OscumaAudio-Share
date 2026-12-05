package com.oscuma.audioshare;

import com.google.zxing.BinaryBitmap;
import com.google.zxing.RGBLuminanceSource;
import com.google.zxing.Result;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.awt.image.BufferedImage;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;
import javax.imageio.ImageIO;

/** Decodes pixels captured from the actual bundled UI, then uses Android's parser. */
public final class JavaQrImageDecodeTest {
    public static void main(String[] args) throws Exception {
        if (args.length != 1) throw new IllegalArgumentException("Usage: JavaQrImageDecodeTest FIXTURE_DIRECTORY");
        Path directory = Path.of(args[0]).toAbsolutePath().normalize();
        List<String> rows = Files.readAllLines(directory.resolve("manifest.tsv"), StandardCharsets.UTF_8);
        if (rows.size() < 2 || !rows.get(0).equals("image\turi\thost\tport\tcode\tmode"))
            throw new AssertionError("Missing rendered QR fixtures or unsupported manifest");
        int count = 0;
        for (String row : rows.subList(1, rows.size())) {
            if (row.isEmpty()) continue;
            String[] fields = row.split("\t", -1);
            if (fields.length != 6) throw new AssertionError("Invalid QR fixture row");
            Path imagePath = directory.resolve(fields[0]).normalize();
            if (!imagePath.getParent().equals(directory) || !fields[0].endsWith(".png"))
                throw new AssertionError("QR fixture must be a PNG within its directory");
            BufferedImage image = ImageIO.read(imagePath.toFile());
            if (image == null) throw new AssertionError("Unreadable QR screenshot: " + fields[0]);
            int width = image.getWidth(), height = image.getHeight();
            int[] pixels = image.getRGB(0, 0, width, height, null, 0, width);
            var bitmap = new BinaryBitmap(new HybridBinarizer(new RGBLuminanceSource(width, height, pixels)));
            Result decoded;
            try {
                // No PURE_BARCODE bypass: exercise finder detection and sampling
                // as the scanner does, using the Android application's ZXing version.
                decoded = new QRCodeReader().decode(bitmap);
            } catch (Exception error) {
                throw new AssertionError("ZXing could not decode rendered QR " + fields[0] + " (" + width + "x" + height + ")", error);
            }
            if (!decoded.getText().equals(fields[1])) throw new AssertionError("Decoded QR payload differs: " + fields[0]);
            PairingRequest request = PairingRequest.parse(decoded.getText());
            if (!request.host.equals(fields[2]) || request.port != Integer.parseInt(fields[3]) ||
                    !request.code.equals(fields[4]) || !request.mode.equals(fields[5]))
                throw new AssertionError("Rendered QR did not preserve Android pairing fields: " + fields[0]);
            System.out.println("PASS rendered QR " + fields[0] + " " + width + "x" + height +
                " -> ZXing -> Android pairing (" + request.mode + ")");
            count++;
        }
        if (count == 0) throw new AssertionError("No QR image was decoded");
        System.out.println("PASS " + count + " actual browser-rendered QR images, exact payloads and native pairing parser");
    }
}
