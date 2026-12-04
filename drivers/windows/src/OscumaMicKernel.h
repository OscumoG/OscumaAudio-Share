// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#pragma once
#include <portcls.h>
#include "OscumaMicRing.h"
#include "OscumaMicLease.h"

extern const GUID KSPROPSETID_OscumaMicrophone;
NTSTATUS PropertyHandler_OscumaMicrophone(_In_ PPCPROPERTY_REQUEST request);

// Embedded in CMiniportWaveRT, which SysVAD allocates from nonpaged pool.
// No network I/O, blocking waits, pageable access or allocation in Consume().
class OamMicState {
public:
    _IRQL_requires_max_(PASSIVE_LEVEL)
    void Initialize();
    _IRQL_requires_max_(PASSIVE_LEVEL)
    NTSTATUS Property(_In_ PPCPROPERTY_REQUEST request);
    _IRQL_requires_max_(DISPATCH_LEVEL)
    void Consume(OamReadCursor& cursor, _Out_writes_bytes_(bytes) OamUInt8* output, OamUInt32 bytes);

private:
    void ExpireAudio(OamUInt64 now);
    KSPIN_LOCK lock_;
    OamPcmRing ring_;
    OamProducerLease lease_;
    bool audioExpired_;
};
