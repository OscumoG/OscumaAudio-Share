#!/usr/bin/env python3
"""Build a per-user Windows setup from a complete, already published app.

Only this build-time inventory determines what the uninstaller can delete.
No editable file list from the target computer is evaluated by the installer.
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET


REPOSITORY = Path(__file__).resolve().parents[1]
RESERVED_FILES = {"uninstall.exe", ".oscumaaudio-install.ini"}
REQUIRED_FILES = {
    "OscumaAudioShare.exe", "OscumaAudioShare.dll",
    "OscumaAudioShare.deps.json", "OscumaAudioShare.runtimeconfig.json",
    "coreclr.dll", "hostfxr.dll", "hostpolicy.dll",
    "README.md", "THIRD_PARTY_NOTICES.md", "VERSION.txt", "LICENSE",
    "DOTNET-LICENSE.txt", "DOTNET-ThirdPartyNotices.txt",
    "docs/licenses/NSIS-LICENSE.txt",
    "docs/licenses/AudioShare-Apache-2.0.txt", "docs/licenses/AudioShare-NOTICE.txt",
    "docs/licenses/NAudio-WDL-LICENSE.txt",
    "docs/licenses/Concentus-LICENSE.txt", "docs/licenses/QRCode-LICENSE.txt",
    "docs/licenses/WebView2-LICENSE.txt", "docs/licenses/WebView2-NOTICE.txt",
    "ui/index.html", "ui/styles.css", "ui/app.js", "ui/vendor/qrcode.js",
    "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
    "Concentus.dll",
}
DEVICE_NAME = re.compile(r"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", re.I)


@dataclass(frozen=True)
class Payload:
    root: Path
    files: tuple[str, ...]
    directories: tuple[str, ...]
    size: int


def check_component(name: str) -> None:
    if (not name or name in (".", "..") or name.endswith((".", " "))
            or any(ord(c) < 32 or c in '<>:"/\\|?*' for c in name)
            or DEVICE_NAME.match(name)):
        raise ValueError(f"Nombre no válido o ambiguo en Windows: {name!r}")


def nsis_text(value: str) -> str:
    if any(ord(c) < 32 for c in value):
        raise ValueError("Una ruta o valor contiene caracteres de control")
    return value.replace("$", "$$").replace('"', '$\\"')


def inspect_payload(directory: Path) -> Payload:
    if (directory.is_symlink() or not directory.is_dir()
            or (hasattr(directory, "is_junction") and directory.is_junction())):
        raise ValueError("El payload debe ser una carpeta real, no un enlace")
    root = directory.resolve()
    files: list[str] = []
    directories: list[str] = []
    seen: set[str] = set()
    size = 0
    for current, names, filenames in os.walk(root, followlinks=False):
        names.sort(); filenames.sort()
        for name in names + filenames:
            check_component(name)
            path = Path(current) / name
            if path.is_symlink() or (hasattr(path, "is_junction") and path.is_junction()):
                raise ValueError(f"No se empaquetan enlaces ni junctions: {path}")
            relative = path.relative_to(root).as_posix()
            key = relative.casefold()
            if key in seen:
                raise ValueError(f"Colisión de nombres en Windows: {relative}")
            seen.add(key)
            if key in RESERVED_FILES:
                raise ValueError(f"El payload ocupa un archivo reservado del instalador: {relative}")
            if path.is_dir():
                directories.append(relative)
            elif path.is_file():
                files.append(relative)
                size += path.stat().st_size
            else:
                raise ValueError(f"No se empaquetan archivos especiales: {relative}")
    missing = sorted(REQUIRED_FILES.difference(files))
    if missing:
        raise ValueError("Publicación autocontenida incompleta: " + ", ".join(missing))
    if (root / "OscumaAudioShare.exe").read_bytes()[:2] != b"MZ":
        raise ValueError("El ejecutable del payload no es un PE de Windows")
    return Payload(root, tuple(sorted(files)),
                   tuple(sorted(directories, key=lambda p: (p.count("/"), p))), size)


def version_numbers(version: str) -> str:
    match = re.fullmatch(r"(\d+)\.(\d+)\.(\d+)(?:-alpha\.(\d+))?", version)
    if not match:
        raise ValueError("La versión debe ser X.Y.Z o X.Y.Z-alpha.N")
    parts = [int(n or "0") for n in match.groups()]
    if any(n > 65535 for n in parts):
        raise ValueError("La versión excede el rango de metadatos PE")
    return ".".join(map(str, parts))


def target_path(relative: str) -> str:
    return "$INSTDIR" + ("\\" + nsis_text(relative.replace("/", "\\")) if relative else "")


def write_includes(payload: Payload, destination: Path) -> None:
    install: list[str] = []
    uninstall: list[str] = []
    checks = ["!macro OAS_CHECK_PAYLOAD PREFIX"]
    for relative in ("",) + payload.directories:
        target = target_path(relative)
        checks += [f'  Push "{target}"', "  Call ${PREFIX}CheckDirectory"]
        install += ["ClearErrors", f'SetOutPath "{target}"', "IfErrors InstallFilesFailed"]
        for name in payload.files:
            parent = name.rpartition("/")[0]
            if parent != relative:
                continue
            filename = nsis_text(Path(name).name)
            source = nsis_text(str(payload.root / name))
            install += ["ClearErrors", f'File "/oname={filename}" "{source}"', "IfErrors InstallFilesFailed"]
    for relative in payload.files:
        target = target_path(relative)
        checks += [f'  Push "{target}"', "  Call ${PREFIX}CheckFile"]
        uninstall += [f'${{If}} ${{FileExists}} "{target}"', "  ClearErrors",
                      f'  Delete "{target}"', "  IfErrors UninstallFilesFailed", "${EndIf}"]
    checks.append("!macroend")
    remove_directories = [f'RMDir "{target_path(p)}"' for p in reversed(payload.directories)]
    for name, lines in (("install-files.nsh", install), ("uninstall-files.nsh", uninstall),
                        ("remove-directories.nsh", remove_directories), ("check-payload.nsh", checks)):
        (destination / name).write_text("\n".join(lines) + "\n", encoding="utf-8-sig")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--payload", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--makensis", default="makensis")
    parser.add_argument("--version")
    args = parser.parse_args()
    payload = inspect_payload(args.payload)
    output = args.output.resolve()
    if output.is_relative_to(payload.root) or output.suffix.lower() != ".exe":
        raise ValueError("El instalador debe ser un .exe fuera de la carpeta del payload")
    version = args.version or ET.parse(REPOSITORY / "windows/OscumaAudioShare.csproj").findtext(".//Version")
    file_version = version_numbers(version or "")
    executable = shutil.which(args.makensis)
    if not executable:
        raise FileNotFoundError("No se encontró makensis; instala NSIS 3.11 o indica --makensis")
    compiler_version = subprocess.check_output([executable, "/VERSION" if os.name == "nt" else "-VERSION"], text=True).strip()
    compiler_match = re.match(r"v?(\d+)\.(\d+)", compiler_version)
    if not compiler_match or tuple(map(int, compiler_match.groups())) < (3, 11):
        raise ValueError("Se necesita NSIS 3.11 o posterior")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="OscumaAudioSetup-") as temporary:
        generated = Path(temporary)
        write_includes(payload, generated)
        entrypoint = generated / "build.nsi"
        entrypoint.write_text("\n".join([
            f'!define APP_VERSION "{nsis_text(version)}"',
            f'!define FILE_VERSION "{file_version}"',
            f'!define OUTPUT_FILE "{nsis_text(str(output))}"',
            f'!define PAYLOAD_SIZE_KB {(payload.size + 1023) // 1024}',
            # NSIS resolves !include paths differently on Windows. Supply native
            # absolute paths instead of concatenating a separator in the script.
            f'!define CHECK_PAYLOAD_INCLUDE "{nsis_text(str(generated / "check-payload.nsh"))}"',
            f'!define INSTALL_FILES_INCLUDE "{nsis_text(str(generated / "install-files.nsh"))}"',
            f'!define UNINSTALL_FILES_INCLUDE "{nsis_text(str(generated / "uninstall-files.nsh"))}"',
            f'!define REMOVE_DIRECTORIES_INCLUDE "{nsis_text(str(generated / "remove-directories.nsh"))}"',
            f'!include "{nsis_text(str(REPOSITORY / "installer/windows/OscumaAudioShare.nsi"))}"',
        ]) + "\n", encoding="utf-8-sig")
        flag = "/" if os.name == "nt" else "-"
        subprocess.run([executable, flag + "NOCONFIG", flag + "INPUTCHARSET", "UTF8",
                        flag + "WX", flag + "V3", str(entrypoint)], check=True)
    with output.open("rb") as result:
        if result.read(2) != b"MZ":
            raise ValueError("NSIS no produjo un ejecutable PE")
    print(f"Instalador: {output}\nArchivos del payload: {len(payload.files)}\nNSIS: {compiler_version}")


if __name__ == "__main__":
    main()
