"""Build-time path checks for the native installer; Windows CI tests installation."""
import importlib.util
from pathlib import Path
import sys
import tempfile
import unittest

MODULE_PATH = Path(__file__).resolve().parents[1] / "scripts/build-installer.py"
SPEC = importlib.util.spec_from_file_location("oas_installer", MODULE_PATH)
builder = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = builder
SPEC.loader.exec_module(builder)


class PayloadTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="oas-installer-test-")
        self.root = Path(self.temporary.name) / "payload"
        self.root.mkdir()
        for name in builder.REQUIRED_FILES:
            (self.root / name).parent.mkdir(parents=True, exist_ok=True)
            (self.root / name).write_bytes(b"MZfixture" if name.endswith(".exe") else b"fixture")

    def tearDown(self):
        self.temporary.cleanup()

    def test_inventory_and_literal_dollar(self):
        sub = self.root / "user $literal"
        sub.mkdir()
        (sub / "$INSTDIR.txt").write_text("data")
        payload = builder.inspect_payload(self.root)
        generated = Path(self.temporary.name) / "includes"
        generated.mkdir()
        builder.write_includes(payload, generated)
        installed = (generated / "install-files.nsh").read_text(encoding="utf-8-sig")
        deleted = (generated / "uninstall-files.nsh").read_text(encoding="utf-8-sig")
        directories = (generated / "remove-directories.nsh").read_text(encoding="utf-8-sig")
        self.assertIn('"$INSTDIR\\user $$literal\\$$INSTDIR.txt"', deleted)
        self.assertIn('"/oname=$$INSTDIR.txt"', installed)
        self.assertNotIn("RMDir /r", directories)
        self.assertNotIn('RMDir "$INSTDIR"', directories)
        self.assertEqual(len(payload.files), len(builder.REQUIRED_FILES) + 1)

    def test_windows_names_and_case_collisions(self):
        for invalid in ["..", "CON", "COM1.txt", "bad*name", "trailing.", "trailing ", "bad:name", "a\\b"]:
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                builder.check_component(invalid)
        if sys.platform != "win32":
            (self.root / "README.MD").write_text("other")
            with self.assertRaises(ValueError):
                builder.inspect_payload(self.root)

    def test_reserved_file_and_incomplete_payload(self):
        reserved = self.root / "Uninstall.exe"
        reserved.write_bytes(b"MZ")
        with self.assertRaises(ValueError):
            builder.inspect_payload(self.root)
        reserved.unlink()
        (self.root / "coreclr.dll").unlink()
        with self.assertRaises(ValueError):
            builder.inspect_payload(self.root)

    @unittest.skipIf(sys.platform == "win32", "Creating symlinks may require a developer setting on Windows")
    def test_symlink_rejected(self):
        (self.root / "outside").symlink_to(Path(self.temporary.name), target_is_directory=True)
        with self.assertRaises(ValueError):
            builder.inspect_payload(self.root)

    def test_pe_version(self):
        self.assertEqual(builder.version_numbers("0.1.0-alpha.6"), "0.1.0.6")
        for invalid in ["latest", "0.1.0-alpha.70000", '0.1.0\"!include bad']:
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                builder.version_numbers(invalid)


if __name__ == "__main__":
    unittest.main()
