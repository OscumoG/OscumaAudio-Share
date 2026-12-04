// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#pragma once
#include <stdint.h>

// Little-endian, fixed-width ABI. No pointers or platform-sized integers cross KS.
constexpr uint32_t OAM_MAGIC = 0x494d414f; // "OAMI"
constexpr uint32_t OAM_VERSION = 1;
constexpr uint32_t OAM_SAMPLE_RATE = 48000;
constexpr uint32_t OAM_CHANNELS = 1;
constexpr uint32_t OAM_BITS = 16;
constexpr uint32_t OAM_MAX_PCM_BYTES = 1920; // 20 ms
constexpr uint32_t OAM_RING_BYTES = 9600;   // hard 100 ms memory bound
constexpr uint64_t OAM_LEASE_100NS = 30000000; // 3000 ms

enum OamProperty : uint32_t { OamGetInfo = 0, OamBegin = 1, OamWrite = 2, OamEnd = 3 };

struct OamSessionHeader {
    uint32_t magic;
    uint32_t version;
    uint64_t token;
};
struct OamWriteHeader {
    OamSessionHeader session;
    uint32_t pcmBytes;
    uint32_t reserved;
};
struct OamInfo {
    uint32_t magic;
    uint32_t version;
    uint32_t sampleRate;
    uint32_t channels;
    uint32_t bits;
    uint32_t maxPcmBytes;
    uint32_t ringBytes;
    uint32_t flags; // bit 0: ready, bit 1: live producer lease
    uint64_t underrunBytes;
    uint64_t droppedBytes;
};
static_assert(sizeof(OamSessionHeader) == 16, "Session ABI");
static_assert(sizeof(OamWriteHeader) == 24, "Write ABI");
static_assert(sizeof(OamInfo) == 48, "Info ABI");

inline bool OamValidSession(const OamSessionHeader& session) {
    return session.magic == OAM_MAGIC && session.version == OAM_VERSION && session.token != 0;
}
inline bool OamValidWrite(const OamWriteHeader& header, uint32_t valueBytes) {
    return OamValidSession(header.session) && header.reserved == 0 &&
        header.pcmBytes >= 2 && header.pcmBytes <= OAM_MAX_PCM_BYTES &&
        (header.pcmBytes % 2) == 0 && valueBytes == sizeof(OamWriteHeader) + header.pcmBytes;
}
