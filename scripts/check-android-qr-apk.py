#!/usr/bin/env python3
"""Check QR scanner runtime classes in the APK we actually distribute.

JourneyApps 4.3.0's published POM omits its AndroidX implementation
dependencies. Compilation, lint, and JVM tests can all pass while the camera
screen crashes with NoClassDefFoundError. Read DEX class definitions (not just
type references), so test-only dependencies cannot hide a broken APK.
"""

import argparse
import re
import struct
import sys
from pathlib import Path
from zipfile import BadZipFile, ZipFile


REQUIRED_CLASSES = {
    "com.oscuma.audioshare.MainActivity",
    "com.oscuma.audioshare.PairingQrCaptureActivity",
    "com.oscuma.audioshare.PairingQrBarcodeView",
    "com.oscuma.audioshare.PairingQrViewfinder",
    "com.journeyapps.barcodescanner.CaptureActivity",
    "com.journeyapps.barcodescanner.CaptureManager",
    "com.google.zxing.integration.android.IntentIntegrator",
    "com.google.zxing.qrcode.QRCodeReader",
    # Camera permission checks and requests in CaptureManager.onResume().
    "androidx.core.content.ContextCompat",
    "androidx.core.app.ActivityCompat",
    # Public types used by the scanner's intent/result integration.
    "androidx.fragment.app.Fragment",
    "androidx.fragment.app.FragmentActivity",
    "androidx.activity.result.contract.ActivityResultContract",
}


def class_definitions(dex):
    if len(dex) < 112 or not re.fullmatch(rb"dex\n0(35|37|38|39|40)\x00", dex[:8]):
        raise ValueError("Unsupported or invalid DEX header")

    def uint(offset):
        return struct.unpack_from("<I", dex, offset)[0]

    string_count, string_offset = uint(56), uint(60)
    type_count, type_offset = uint(64), uint(68)
    class_count, class_offset = uint(96), uint(100)
    for count, offset, width in (
        (string_count, string_offset, 4),
        (type_count, type_offset, 4),
        (class_count, class_offset, 32),
    ):
        if offset + count * width > len(dex):
            raise ValueError("Truncated DEX table")

    classes = set()
    for index in range(class_count):
        type_index = uint(class_offset + index * 32)
        if type_index >= type_count:
            raise ValueError("Invalid DEX class index")
        string_index = uint(type_offset + type_index * 4)
        if string_index >= string_count:
            raise ValueError("Invalid DEX descriptor index")
        position = uint(string_offset + string_index * 4)
        # Skip the ULEB128 UTF-16 length. Class names we check are ASCII.
        for _ in range(5):
            if position >= len(dex):
                raise ValueError("Truncated DEX string")
            byte = dex[position]
            position += 1
            if not byte & 0x80:
                break
        else:
            raise ValueError("Invalid DEX string length")
        end = dex.find(b"\0", position)
        if end < 0:
            raise ValueError("Unterminated DEX string")
        descriptor = dex[position:end].decode("utf-8", errors="replace")
        if descriptor.startswith("L") and descriptor.endswith(";"):
            classes.add(descriptor[1:-1].replace("/", "."))
    return classes


def check_apk(path):
    definitions = set()
    with ZipFile(path) as apk:
        dex_files = [name for name in apk.namelist() if re.fullmatch(r"classes(?:[2-9]|[1-9][0-9]+)?\.dex", name)]
        if not dex_files:
            raise ValueError("APK contains no DEX files")
        for name in dex_files:
            definitions.update(class_definitions(apk.read(name)))
    missing = sorted(REQUIRED_CLASSES - definitions)
    if missing:
        raise ValueError("QR runtime classes missing from APK: " + ", ".join(missing))
    print(f"PASS QR runtime: {len(REQUIRED_CLASSES)} required classes defined in {len(dex_files)} DEX file(s): {path.name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    args = parser.parse_args()
    try:
        check_apk(args.apk)
    except (OSError, BadZipFile, ValueError, struct.error) as error:
        print(f"FAIL {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
