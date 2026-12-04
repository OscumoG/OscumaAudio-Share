// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#include "OscumaMicRing.h"
#include "OscumaMicLease.h"
#include <array>
#include <cassert>
#include <cstring>
#include <iostream>
#include <random>

static void silence(const uint8_t* p, size_t count) {
    for (size_t i = 0; i < count; ++i) assert(p[i] == 0);
}
static void protocol() {
    OamWriteHeader h = {{OAM_MAGIC, 1, 7}, 1920, 0};
    assert(OamValidWrite(h, 1944));
    assert(!OamValidWrite(h, 1943));
    assert(!OamValidWrite(h, 1945));
    for (uint32_t bytes : {0u, 1u, 3u, 1919u, 1921u, 0xffffffffu}) {
        h.pcmBytes = bytes;
        assert(!OamValidWrite(h, 24 + bytes));
    }
    h.pcmBytes = 2; assert(OamValidWrite(h, 26));
    h.reserved = 1; assert(!OamValidWrite(h, 26)); h.reserved = 0;
    h.session.token = 0; assert(!OamValidWrite(h, 26)); h.session.token = 1;
    h.session.version = 2; assert(!OamValidWrite(h, 26));
    assert(sizeof(OamInfo) == 48 && sizeof(OamWriteHeader) == 24 && sizeof(OamSessionHeader) == 16);
}
static void broadcast_and_silence() {
    OamPcmRing ring; ring.Initialize(); OamReadCursor one, two;
    std::array<uint8_t, 1920> pcm{}, a{}, b{};
    std::mt19937 random(0x0a01);
    ring.Read(one, a.data(), 1920); silence(a.data(), 1920);
    for (unsigned frame = 0; frame != 5000; ++frame) {
        for (auto& value : pcm) value = static_cast<uint8_t>(random());
        assert(ring.Write(pcm.data(), 1920));
        ring.Read(one, a.data(), 1920); ring.Read(two, b.data(), 1920);
        assert(a == pcm && b == pcm); // independent readers, wrap many times
    }
    ring.Read(one, a.data(), 1920); silence(a.data(), 1920);
    assert(ring.UnderrunBytes() == 3840);
    assert(ring.DroppedBytes() == 0);
    assert(!ring.Write(nullptr, 2)); assert(!ring.Write(pcm.data(), 1921));
    assert(!ring.Write(pcm.data(), 1));
    // Muting / END invalidates buffered audio and every consumer generation.
    assert(ring.Write(pcm.data(), 1920)); ring.Reset();
    ring.Read(one, a.data(), 1920); ring.Read(two, b.data(), 1920);
    silence(a.data(), 1920); silence(b.data(), 1920);
}
static void partial_overrun_and_join() {
    OamPcmRing ring; ring.Initialize(); OamReadCursor slow, joined;
    std::array<uint8_t, 1920> pcm{}, out{};
    ring.Read(slow, out.data(), 2); // establishes the current generation
    for (uint8_t n = 1; n <= 8; ++n) { pcm.fill(n); assert(ring.Write(pcm.data(), 1920)); }
    ring.Read(slow, out.data(), 1920);
    for (uint8_t n : out) assert(n == 4); // oldest retained packet after overrun
    assert(ring.DroppedBytes() == 5760);
    ring.Read(joined, out.data(), 1920);
    for (uint8_t n : out) assert(n == 8); // joining starts at most 20 ms behind
    ring.Reset(); pcm.fill(0x4a); assert(ring.Write(pcm.data(), 128));
    out.fill(0xcc); ring.Read(joined, out.data(), 1920);
    for (size_t i = 0; i < 128; ++i) assert(out[i] == 0x4a);
    silence(out.data() + 128, out.size() - 128);
    // Invalid odd-size DMA input must not split a 16-bit sample.
    assert(ring.Write(pcm.data(), 4)); ring.Read(joined, out.data(), 3);
    assert(out[0] == 0x4a && out[1] == 0x4a && out[2] == 0);
    ring.Read(joined, out.data(), 2); assert(out[0] == 0x4a && out[1] == 0x4a);
}
static void leases() {
    OamProducerLease lease;
    const uint64_t start = 1000;
    assert(!lease.Active(start)); assert(!lease.Begin(0, 12, start));
    assert(!lease.Begin(1, 0, start)); assert(lease.Begin(11, 12, start));
    assert(lease.Active(start)); assert(lease.Owns(11, 12));
    assert(!lease.Owns(11, 13)); assert(!lease.Owns(12, 12));
    assert(!lease.Begin(11, 13, start + 1)); assert(!lease.Begin(12, 12, start + 1));
    assert(lease.Begin(11, 12, start + 1)); // idempotent BEGIN
    assert(lease.Active(start + OAM_LEASE_100NS));
    assert(!lease.Active(start + OAM_LEASE_100NS + 1));
    assert(lease.Renew(11, 12, start + OAM_LEASE_100NS + 1)); // old owner after a stall
    assert(!lease.Renew(11, 13, start + OAM_LEASE_100NS + 2));
    assert(lease.Begin(22, 13, start + 2 * OAM_LEASE_100NS + 1)); // expired takeover
    assert(!lease.Renew(11, 12, start + 2 * OAM_LEASE_100NS + 2));
    lease.Clear(); assert(!lease.Active(start)); assert(!lease.Owns(22, 13));
    assert(lease.Begin(33, 14, start));
    assert(!lease.Active(start - 1)); // clock reversal never grants an infinite lease
}
int main() {
    protocol(); broadcast_and_silence(); partial_overrun_and_join(); leases();
    std::cout << "Oscuma driver core: ABI, bounds, 5000-frame broadcast, wrap, underrun, reset, join, lease passed.\n";
}
