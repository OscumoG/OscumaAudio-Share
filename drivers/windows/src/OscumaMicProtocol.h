// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#pragma once
// Keep the portable PCM core usable from both WDK and host-side tests. Pulling
// MSVC's stdint.h into a kernel translation unit also imports the user-mode CRT.
#if defined(_KERNEL_MODE)
#include <ntdef.h>
using OamUInt8 = UCHAR;
using OamUInt32 = ULONG;
using OamUInt64 = ULONGLONG;
#else
#include <stdint.h>
using OamUInt8 = uint8_t;
using OamUInt32 = uint32_t;
using OamUInt64 = uint64_t;
#endif
static_assert(sizeof(OamUInt8) == 1, "8-bit PCM byte");
static_assert(sizeof(OamUInt32) == 4, "32-bit protocol integer");
static_assert(sizeof(OamUInt64) == 8, "64-bit protocol integer");
constexpr OamUInt64 OAM_UINT64_MAX = ~OamUInt64{0};

// Little-endian, fixed-width ABI. No pointers or platform-sized integers cross KS.
constexpr OamUInt32 OAM_MAGIC = 0x494d414f; // "OAMI"
constexpr OamUInt32 OAM_VERSION = 1;
constexpr OamUInt32 OAM_SAMPLE_RATE = 48000;
constexpr OamUInt32 OAM_CHANNELS = 1;
constexpr OamUInt32 OAM_BITS = 16;
constexpr OamUInt32 OAM_MAX_PCM_BYTES = 1920; // 20 ms
constexpr OamUInt32 OAM_RING_BYTES = 9600;   // hard 100 ms memory bound
constexpr OamUInt64 OAM_LEASE_100NS = 30000000; // 3000 ms

enum OamProperty : OamUInt32 { OamGetInfo = 0, OamBegin = 1, OamWrite = 2, OamEnd = 3 };

struct OamSessionHeader {
    OamUInt32 magic;
    OamUInt32 version;
    OamUInt64 token;
};
struct OamWriteHeader {
    OamSessionHeader session;
    OamUInt32 pcmBytes;
    OamUInt32 reserved;
};
struct OamInfo {
    OamUInt32 magic;
    OamUInt32 version;
    OamUInt32 sampleRate;
    OamUInt32 channels;
    OamUInt32 bits;
    OamUInt32 maxPcmBytes;
    OamUInt32 ringBytes;
    OamUInt32 flags; // bit 0: ready, bit 1: live producer lease
    OamUInt64 underrunBytes;
    OamUInt64 droppedBytes;
};
static_assert(sizeof(OamSessionHeader) == 16, "Session ABI");
static_assert(sizeof(OamWriteHeader) == 24, "Write ABI");
static_assert(sizeof(OamInfo) == 48, "Info ABI");

inline bool OamValidSession(const OamSessionHeader& session) {
    return session.magic == OAM_MAGIC && session.version == OAM_VERSION && session.token != 0;
}
inline bool OamValidWrite(const OamWriteHeader& header, OamUInt32 valueBytes) {
    return OamValidSession(header.session) && header.reserved == 0 &&
        header.pcmBytes >= 2 && header.pcmBytes <= OAM_MAX_PCM_BYTES &&
        (header.pcmBytes % 2) == 0 && valueBytes == sizeof(OamWriteHeader) + header.pcmBytes;
}
