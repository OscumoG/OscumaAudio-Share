#!/usr/bin/env python3
"""Fetch SHA-256-locked SysVAD sources and apply the capture-only overlay.

No SDK, binary, installer, or downloaded executable is run by this script.
An optional --upstream path accepts an existing Windows-driver-samples checkout;
every input is checked against the same manifest before applying any edits.
"""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import urllib.request

ROOT = Path(__file__).resolve().parent


def replace_one(text: str, before: str, after: str, context: str) -> str:
    if text.count(before) != 1:
        raise ValueError(f"Overlay anchor mismatch in {context}: expected exactly one {before[:75]!r}")
    return text.replace(before, after, 1)


def block_end(text: str, brace: int) -> int:
    depth = 0
    for pos in range(brace, len(text)):
        if text[pos] == "{":
            depth += 1
        elif text[pos] == "}":
            depth -= 1
            if depth == 0:
                return pos + 1
    raise ValueError("Unbalanced pinned source block")


def transform(path: str, text: str) -> str:
    if path == "TabletAudioSample/minipairs.h":
        return (ROOT / "overlay/minipairs.h").read_text(encoding="utf-8")
    if path == "adapter.cpp":
        start = text.index("InstallAllRenderFilters(")
        brace = text.index("{", start)
        end = block_end(text, brace)
        text = text[:brace] + """{
    PAGED_CODE();
    UNREFERENCED_PARAMETER(_pDeviceObject);
    UNREFERENCED_PARAMETER(_pIrp);
    UNREFERENCED_PARAMETER(_pAdapterCommon);
    // OscumaAudio exposes capture only. There is no render endpoint to install.
    return STATUS_SUCCESS;
}""" + text[end:]
    elif path == "EndpointsCommon/minwavert.h":
        text = replace_one(text, "#define _SYSVAD_MINWAVERT_H_", "#define _SYSVAD_MINWAVERT_H_\n#include \"OscumaMicKernel.h\"", path)
        text = replace_one(text, "public:\n    DECLARE_PROPERTYHANDLER(Get_SoundDetectorSupportedPatterns);",
            "public:\n    OamMicState m_OscumaMic;\n    DECLARE_PROPERTYHANDLER(Get_SoundDetectorSupportedPatterns);", path)
        text = replace_one(text, "        KeInitializeSpinLock(&m_DeviceFormatsAndModesLock);",
            "        m_OscumaMic.Initialize();\n        KeInitializeSpinLock(&m_DeviceFormatsAndModesLock);", path)
    elif path == "EndpointsCommon/minwavert.cpp":
        # The embedded ingress ring is consumed from a timer DPC. Enforce its
        # allocation policy here rather than relying on every future caller.
        text = replace_one(text, "    UNREFERENCED_PARAMETER(UnknownOuter);",
            "    UNREFERENCED_PARAMETER(UnknownOuter);\n    UNREFERENCED_PARAMETER(PoolFlags);", path)
        text = replace_one(text, "new (PoolFlags, MINWAVERT_POOLTAG) CMiniportWaveRT",
            "new (POOL_FLAG_NON_PAGED, MINWAVERT_POOLTAG) CMiniportWaveRT", path)
    elif path == "EndpointsCommon/minwavertstream.h":
        text = replace_one(text, "    ToneGenerator               m_ToneGenerator;",
            "    OamReadCursor               m_OscumaCursor{};\n    ToneGenerator               m_ToneGenerator;", path)
        # Included independently by several upstream implementation units.
        text = '#include "OscumaMicRing.h"\n' + text
    elif path == "EndpointsCommon/minwavertstream.cpp":
        text = replace_one(text,
            "m_ToneGenerator.GenerateSine(m_pDmaBuffer + bufferOffset, runWrite);",
            "m_pMiniport->m_OscumaMic.Consume(m_OscumaCursor, m_pDmaBuffer + bufferOffset, runWrite);", path)
        text = replace_one(text, "            // Reset DMA\n", "            // Reset DMA\n            m_OscumaCursor = {};\n", path)
        anchor = "    if (m_bCapture)\n    {\n        ReadRegistrySettings();"
        if text.count(anchor) != 1:
            raise ValueError("Capture initialization anchor mismatch")
        start = text.index(anchor)
        end = block_end(text, text.index("{", start))
        text = text[:start] + """    if (m_bCapture)
    {
        // PCM supplied by the phone replaces the sample's generated test tone.
        if (pWfEx->nSamplesPerSec != OAM_SAMPLE_RATE || pWfEx->nChannels != OAM_CHANNELS ||
            pWfEx->wBitsPerSample != OAM_BITS || pWfEx->nBlockAlign != 2 ||
            pWfEx->nAvgBytesPerSec != 96000)
        {
            return STATUS_NO_MATCH;
        }
    }""" + text[end:]
        text = text.replace("// Write sine wave to buffer.", "// Copy received PCM or silence into the capture DMA buffer.")
        text = text.replace("This function writes the audio buffer using a sine wave generator",
            "This function fills capture DMA with bounded injected PCM, or silence on underrun.")
    elif path == "TabletAudioSample/micinwavtable.h":
        text = replace_one(text, "#define MICIN_MIN_SAMPLE_RATE               8000", "#define MICIN_MIN_SAMPLE_RATE               48000", path)
        start = text.index("KSDATAFORMAT_WAVEFORMATEXTENSIBLE MicInPinSupportedDeviceFormats[] =")
        brace = text.index("{", start)
        end = block_end(text, brace)
        text = text[:brace] + """{
    {
        { sizeof(KSDATAFORMAT_WAVEFORMATEXTENSIBLE), 0, 0, 0,
          STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO), STATICGUIDOF(KSDATAFORMAT_SUBTYPE_PCM),
          STATICGUIDOF(KSDATAFORMAT_SPECIFIER_WAVEFORMATEX) },
        { { WAVE_FORMAT_EXTENSIBLE, 1, 48000, 96000, 2, 16,
            sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX) },
          16, KSAUDIO_SPEAKER_MONO, STATICGUIDOF(KSDATAFORMAT_SUBTYPE_PCM) }
    }
}""" + text[end:]
        # Every advertised processing mode uses the sole accepted PCM format.
        text = re.sub(r"&MicInPinSupportedDeviceFormats\[[^\n]+?\]\.DataFormat[^\n]*",
            "&MicInPinSupportedDeviceFormats[0].DataFormat,", text)
        text = replace_one(text, "PCPROPERTY_ITEM PropertiesMicInWaveFilter[] =\n{",
            """PCPROPERTY_ITEM PropertiesMicInWaveFilter[] =
{
    { &KSPROPSETID_OscumaMicrophone, OamGetInfo, KSPROPERTY_TYPE_GET | KSPROPERTY_TYPE_BASICSUPPORT, PropertyHandler_OscumaMicrophone },
    { &KSPROPSETID_OscumaMicrophone, OamBegin, KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT, PropertyHandler_OscumaMicrophone },
    { &KSPROPSETID_OscumaMicrophone, OamWrite, KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT, PropertyHandler_OscumaMicrophone },
    { &KSPROPSETID_OscumaMicrophone, OamEnd, KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT, PropertyHandler_OscumaMicrophone },""", path)
        text = '#include "OscumaMicKernel.h"\n' + text
    elif path == "TabletAudioSample/micintoptable.h":
        text = replace_one(text, "    ePortConnJack,", "    ePortConnIntegratedDevice,", path)
    return text


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path, help="Use a local Windows-driver-samples source checkout")
    parser.add_argument("--output", type=Path, default=ROOT / ".build/sysvad")
    args = parser.parse_args()
    manifest = json.loads((ROOT / "upstream.lock.json").read_text(encoding="utf-8"))
    output = args.output.resolve()
    if output == ROOT or ROOT in output.parents and output.name == "src":
        raise ValueError("Refusing to use a maintained source directory for prepared output")
    cache = ROOT / ".build/cache" / manifest["commit"]
    cache.mkdir(parents=True, exist_ok=True)

    def get(item: dict) -> tuple[str, bytes]:
        relative = item["path"]
        if Path(relative).is_absolute() or ".." in Path(relative).parts:
            raise ValueError("Invalid source manifest path")
        source = args.upstream / relative if args.upstream else cache / relative
        if not source.is_file():
            if args.upstream:
                raise FileNotFoundError(source)
            url = f'https://raw.githubusercontent.com/microsoft/Windows-driver-samples/{manifest["commit"]}/{relative}'
            request = urllib.request.Request(url, headers={"User-Agent": "OscumaAudioShare-source-preparation"})
            with urllib.request.urlopen(request, timeout=60) as response:
                data = response.read(item["bytes"] + 1)
            if len(data) != item["bytes"] or hashlib.sha256(data).hexdigest() != item["sha256"]:
                raise ValueError(f"Downloaded source does not match the lock: {relative}")
            source.parent.mkdir(parents=True, exist_ok=True)
            source.write_bytes(data)
        data = source.read_bytes()
        if len(data) != item["bytes"] or hashlib.sha256(data).hexdigest() != item["sha256"]:
            raise ValueError(f"Source does not match the lock: {relative}")
        return relative, data

    # Validate all inputs and all patch anchors before replacing any build tree.
    with ThreadPoolExecutor(max_workers=8) as workers:
        inputs = list(workers.map(get, manifest["files"]))
    prepared: dict[str, str] = {}
    license_text = ""
    for relative, data in inputs:
        text = data.decode("utf-8-sig").replace("\r\n", "\n")
        if relative == "LICENSE":
            license_text = text
            continue
        short = relative.removeprefix("audio/sysvad/")
        prepared[short] = transform(short, text)
    verify_overlay(prepared)
    output.mkdir(parents=True, exist_ok=True)
    # This directory is wholly generated; overwrite known outputs atomically.
    for relative, text in prepared.items():
        target = output / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        temporary = target.with_suffix(target.suffix + ".tmp")
        temporary.write_text(text, encoding="utf-8", newline="\n")
        temporary.replace(target)
    (output / "LICENSE-MS-PL.txt").write_text(license_text, encoding="utf-8")
    record = {"upstreamCommit": manifest["commit"], "captureEndpoints": 1, "renderEndpoints": 0,
              "sampleRate": 48000, "channels": 1, "bits": 16,
              "files": {p: hashlib.sha256(t.encode()).hexdigest() for p, t in sorted(prepared.items())}}
    (output / "OSCUMA_PREPARED.json").write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
    print(f'Prepared {len(prepared)} pinned source files: {output}')
    print("One capture endpoint; zero render endpoints; native WDK build remains a separate step.")


def verify_overlay(prepared: dict[str, str]) -> None:
    pairs = prepared["TabletAudioSample/minipairs.h"]
    stream = prepared["EndpointsCommon/minwavertstream.cpp"]
    formats = prepared["TabletAudioSample/micinwavtable.h"]
    assert "#define g_cRenderEndpoints 0" in pairs
    assert "g_CaptureEndpoints[] = { &MicInMiniports }" in pairs
    assert "m_ToneGenerator.GenerateSine" not in stream
    assert "m_ToneGenerator.Init" not in stream
    assert "m_OscumaMic.Consume" in stream
    assert formats.count("OamGetInfo") == 1 and formats.count("OamWrite") == 1
    assert "&MicInPinSupportedDeviceFormats[2]" not in formats
    assert "&MicInPinSupportedDeviceFormats[4]" not in formats


if __name__ == "__main__":
    main()
