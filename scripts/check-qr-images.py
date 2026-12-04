#!/usr/bin/env python3
"""Decode browser QR screenshots with the ZXing dependency resolved by Gradle.

The interface job renders fixtures from the actual app.js/vendor SVG into PNG.
The Android job runs this after Gradle, reusing its JDK and ZXing core JAR.
No additional browser, image library, service, or dependency download is used.
"""

import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixtures", type=Path)
    parser.add_argument("--zxing-jar", type=Path, help="Override the Gradle-resolved ZXing core 3.4.1 JAR")
    args = parser.parse_args()
    repository = Path(__file__).resolve().parent.parent
    if not (args.fixtures / "manifest.tsv").is_file():
        parser.error("QR fixture manifest is missing; run the interface test with OAS_QR_FIXTURES_DIR first")
    jar = args.zxing_jar
    if jar is None:
        gradle = Path(os.environ.get("GRADLE_USER_HOME", str(Path.home() / ".gradle")))
        jars = sorted((gradle / "caches/modules-2/files-2.1/com.google.zxing/core/3.4.1").glob("*/core-3.4.1.jar"))
        if not jars:
            parser.error("ZXing core 3.4.1 is not in the Gradle cache; run the Android build or pass --zxing-jar")
        jar = jars[0]
    if not jar.is_file():
        parser.error("The ZXing JAR does not exist")
    java_home = os.environ.get("JAVA_HOME")
    suffix = ".exe" if os.name == "nt" else ""
    java = str(Path(java_home) / "bin" / ("java" + suffix)) if java_home else "java"
    javac = str(Path(java_home) / "bin" / ("javac" + suffix)) if java_home else "javac"
    with tempfile.TemporaryDirectory(prefix="oscuma-qr-decode-") as classes:
        subprocess.run([javac, "-encoding", "UTF-8", "--release", "17", "-cp", str(jar.resolve()), "-d", classes,
            str(repository / "android/app/src/main/java/com/oscuma/audioshare/PairingRequest.java"),
            str(repository / "tests/JavaQrImageDecodeTest.java")], check=True)
        subprocess.run([java, "-Djava.awt.headless=true", "-cp", classes + os.pathsep + str(jar.resolve()),
            "com.oscuma.audioshare.JavaQrImageDecodeTest", str(args.fixtures.resolve())], check=True)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, subprocess.CalledProcessError) as error:
        print("FAIL QR image interoperability: " + str(error), file=sys.stderr)
        sys.exit(1)
