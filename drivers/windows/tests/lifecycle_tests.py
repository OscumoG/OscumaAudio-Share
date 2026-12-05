#!/usr/bin/env python3
"""Exercise prepared SysVAD allocation/teardown bodies against host API stubs.

This deliberately compiles the actual generated method bodies, not a second
implementation of their decisions. The stubs inject allocation/mapping failures
and assert callback/resource ordering. This is NOT a WDK build or a kernel test;
PortCls, IRQL, concurrent scheduling and real driver loading still need Windows.
"""
from __future__ import annotations

import argparse
from pathlib import Path
import re
import subprocess
import sys
import tempfile

DRIVER_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(DRIVER_ROOT))
from prepare import block_end  # noqa: E402


STUBS = r"""
#include <cassert>
#include <cstdint>
#include <iostream>

#define _In_
#define _Out_
#define _In_opt_
#define PAGED_CODE() ((void)0)
#define DPF_ENTER(x) ((void)0)
#define TRUE true
#define FALSE false
#define MINWAVERTSTREAM_POOLTAG 0
#define NT_SUCCESS(x) ((x) >= 0)

using ULONG = uint32_t;
using BYTE = uint8_t;
using NTSTATUS = int;
constexpr int STATUS_SUCCESS = 0;
constexpr int STATUS_UNSUCCESSFUL = -1;
constexpr int STATUS_INVALID_PARAMETER = -2;
constexpr int STATUS_INSUFFICIENT_RESOURCES = -3;
constexpr ULONG MAXULONG = UINT32_MAX;
struct PHYSICAL_ADDRESS { ULONG HighPart, LowPart; };
struct MDL { ULONG bytes; };
using PMDL = MDL*;
ULONG MmGetMdlByteCount(PMDL mdl) { return mdl->bytes; }
enum MEMORY_CACHING_TYPE { MmCached };

struct Port {
    bool failAllocate = false;
    bool failMap = false;
    ULONG available = 1920;
    int freeCalls = 0;
    int mapCalls = 0;
    MDL mdl{};
    BYTE data[1920]{};

    PMDL AllocatePagesForMdl(PHYSICAL_ADDRESS, ULONG) {
        mdl.bytes = available;
        return failAllocate ? nullptr : &mdl;
    }
    void* MapAllocatedPages(PMDL, MEMORY_CACHING_TYPE) {
        ++mapCalls;
        return failMap ? nullptr : data;
    }
    void FreePagesFromMdl(PMDL pointer) {
        assert(pointer == &mdl);
        assert(++freeCalls == 1);
    }
};

struct Wave { struct { ULONG nBlockAlign = 2; } Format; };
struct Save { NTSTATUS SetMaxWriteSize(ULONG) { return STATUS_SUCCESS; } };
bool g_DoNotCreateDataFiles = true;
bool timerDrained = false;
bool dpcsDrained = false;

struct Miniport {
    bool released = false;
    void FreeStreamAudioModules(void*, ULONG) {}
    void StreamClosed(ULONG, void*) {}
    void Release() {
        assert(timerDrained && dpcsDrained);
        released = true;
    }
};
struct Timer { Miniport* miniport; };
void ExDeleteTimer(Timer* timer, bool cancel, bool wait, void*) {
    assert(cancel && wait);
    assert(timer->miniport && !timer->miniport->released);
    timerDrained = true;
}
void KeFlushQueuedDpcs() { dpcsDrained = true; }
// Stub resources use automatic storage; verify ordering without freeing them.
void ExFreePoolWithTag(void*, int) {}

struct CMiniportWaveRTStream {
    Port* m_pPortStream = nullptr;
    Wave wave;
    Wave* m_pWfExt = &wave;
    bool m_bCapture = true;
    bool m_bUnregisterStream = false;
    Save m_SaveData;
    BYTE* m_pDmaBuffer = nullptr;
    ULONG m_ulDmaBufferSize = 0;
    ULONG m_ulNotificationsPerBuffer = 0;
    ULONG m_ulNotificationIntervalMs = 0;
    ULONG m_ulDmaMovementRate = 96000;
    ULONG m_ulPin = 0;
    ULONG m_AudioModuleCount = 0;
    Miniport* m_pMiniport = nullptr;
    Timer* m_pNotificationTimer = nullptr;
    void* m_pDpc = nullptr;
    void* m_pTimer = nullptr;
    void* m_pbMuted = nullptr;
    void* m_plVolumeLevel = nullptr;
    void* m_plPeakMeter = nullptr;
    void* m_pAudioModules = nullptr;

    ~CMiniportWaveRTStream();
    NTSTATUS AllocateBufferWithNotification(ULONG, ULONG, PMDL*, ULONG*, ULONG*, MEMORY_CACHING_TYPE*);
    NTSTATUS AllocateAudioBuffer(ULONG, PMDL*, ULONG*, ULONG*, MEMORY_CACHING_TYPE*);
};
"""

TESTS = r"""
int main() {
    // Both event-driven and position-driven clients must handle every failure.
    for (bool notifications : {false, true}) {
        for (int fault = 0; fault < 4; ++fault) {
            Port port;
            CMiniportWaveRTStream stream;
            stream.m_pPortStream = &port;
            if (fault == 1) port.failAllocate = true;
            if (fault == 2) port.available = 960;
            if (fault == 3) port.failMap = true;

            PMDL mdl = nullptr;
            ULONG actual = 0;
            ULONG offset = 0;
            MEMORY_CACHING_TYPE cache = MmCached;
            NTSTATUS status = notifications
                ? stream.AllocateBufferWithNotification(2, 1920, &mdl, &actual, &offset, &cache)
                : stream.AllocateAudioBuffer(1920, &mdl, &actual, &offset, &cache);
            if (fault == 0) {
                assert(status == STATUS_SUCCESS);
                assert(mdl && actual == 1920 && stream.m_pDmaBuffer);
                assert(stream.m_ulDmaBufferSize == 1920);
                assert(port.freeCalls == 0 && port.mapCalls == 1);
            } else {
                assert(!NT_SUCCESS(status));
                assert(!mdl && actual == 0 && !stream.m_pDmaBuffer);
                assert(stream.m_ulDmaBufferSize == 0);
                assert(port.freeCalls == (fault == 1 ? 0 : 1));
                assert(port.mapCalls == (fault == 3 ? 1 : 0));
            }
        }
    }

    // Simulate a live notification callback when stream destruction begins.
    Miniport miniport;
    Timer timer{&miniport};
    timerDrained = dpcsDrained = false;
    {
        CMiniportWaveRTStream stream;
        stream.m_pMiniport = &miniport;
        stream.m_pNotificationTimer = &timer;
    }
    assert(timerDrained && dpcsDrained && miniport.released);
    std::cout << "Stream lifecycle: 8 allocation cases and callback drain ordering passed. "
                 "Host API stubs only; not a WDK or kernel execution test.\n";
}
"""


def extract(source: str, name: str) -> str:
    definitions = list(re.finditer(r"^" + re.escape(name) + r"\s*\(", source, re.MULTILINE))
    if len(definitions) != 1:
        raise ValueError(f"Expected exactly one method definition: {name}")
    start = definitions[0].start()
    end = block_end(source, source.index("{", start))
    return source[start:end]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-directory", type=Path, default=DRIVER_ROOT / ".build/sysvad",
                        help="Prepared SysVAD directory; defaults to drivers/windows/.build/sysvad")
    parser.add_argument("--compiler", default="g++", help="Host C++ compiler with ASan/UBSan support")
    args = parser.parse_args()
    source_file = args.source_directory / "EndpointsCommon/minwavertstream.cpp"
    if not source_file.is_file():
        parser.error("Prepared stream source not found. Run python drivers/windows/prepare.py first.")
    source = source_file.read_text(encoding="utf-8-sig")
    methods = [extract(source, name) for name in (
        "CMiniportWaveRTStream::~CMiniportWaveRTStream",
        "NTSTATUS CMiniportWaveRTStream::AllocateBufferWithNotification",
        "NTSTATUS CMiniportWaveRTStream::AllocateAudioBuffer",
    )]
    with tempfile.TemporaryDirectory(prefix="oscuma-lifecycle-") as temporary:
        directory = Path(temporary)
        program = directory / "lifecycle.cpp"
        executable = directory / "lifecycle"
        program.write_text(STUBS + "\n".join(methods) + TESTS, encoding="utf-8")
        subprocess.run([
            args.compiler, "-std=c++17", "-Wall", "-Wextra", "-Werror",
            "-fsanitize=address,undefined", "-fno-omit-frame-pointer", "-g",
            str(program), "-o", str(executable),
        ], check=True)
        subprocess.run([str(executable)], check=True)


if __name__ == "__main__":
    main()
