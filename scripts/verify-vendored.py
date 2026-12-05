"""Verify the exact upstream bytes distributed with the offline interface/codecs."""
from pathlib import Path
import hashlib
import json

ROOT = Path(__file__).resolve().parents[1]


def verify(relative, expected):
    actual = hashlib.sha256((ROOT / relative).read_bytes()).hexdigest()
    if actual != expected:
        raise SystemExit(f"Vendored file changed: {relative}")


codec = json.loads((ROOT / "third_party/concentus/upstream.lock.json").read_text())
verify(codec["license"], codec["licenseSha256"])
expected_files = set(codec["files"])
actual_files = {p.relative_to(ROOT / "third_party/concentus/java").as_posix()
                for p in (ROOT / "third_party/concentus/java").rglob("*.java")}
if actual_files != expected_files:
    raise SystemExit("The Concentus source inventory differs from its lock manifest")
for name, digest in codec["files"].items():
    verify("third_party/concentus/java/" + name, digest)
qr = json.loads((ROOT / "third_party/qrcode-generator/upstream.lock.json").read_text())
for entry in qr["files"]:
    verify(entry["local"], entry["sha256"])
for name in ("index.html", "styles.css", "app.js", "vendor/qrcode.js"):
    if not (ROOT / "ui" / name).is_file():
        raise SystemExit(f"Missing interface asset: {name}")
print(f"PASS exact Concentus sources ({len(expected_files)}), QR generator, licenses and local interface")
