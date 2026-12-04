// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#include <ntifs.h> // IoGetRequestorProcessId: identity of the original I/O request.
#include <sysvad.h>
#include "ContosoKeywordDetector.h"
#include "simple.h"
#include "minwavert.h"
#include "OscumaMicKernel.h"

const GUID KSPROPSETID_OscumaMicrophone =
{ 0xf30d5e5b, 0x0c8b, 0x4fd0, { 0xa0, 0x73, 0xe8, 0xa4, 0xbe, 0xd4, 0x7d, 0x15 } };

#pragma code_seg("PAGE")
void OamMicState::Initialize() {
    PAGED_CODE();
    KeInitializeSpinLock(&lock_);
    ring_.Initialize();
    lease_.Clear();
    audioExpired_ = true;
}

// PortCls owns the property IRP. Snapshot the entire bounded value at PASSIVE,
// before acquiring a spin lock. Never retain a pointer to the caller's memory.
static NTSTATUS ReadValue(PPCPROPERTY_REQUEST request, void* copy, ULONG bytes) {
    __try {
        if (!request->Value) return STATUS_INVALID_PARAMETER;
        // KS/PortCls may have marshalled Value into a kernel buffer already.
        // Probe only an original user buffer, not framework-owned kernel data.
        if (request->Irp->RequestorMode != KernelMode && request->Value == request->Irp->UserBuffer)
            ProbeForRead(request->Value, bytes, 1);
        RtlCopyMemory(copy, request->Value, bytes);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return GetExceptionCode();
    }
    return STATUS_SUCCESS;
}

static NTSTATUS WriteValue(PPCPROPERTY_REQUEST request, const void* value, ULONG bytes) {
    __try {
        if (!request->Value) return STATUS_INVALID_PARAMETER;
        if (request->Irp->RequestorMode != KernelMode && request->Value == request->Irp->UserBuffer)
            ProbeForWrite(request->Value, bytes, 1);
        RtlCopyMemory(request->Value, value, bytes);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return GetExceptionCode();
    }
    request->ValueSize = bytes;
    return STATUS_SUCCESS;
}

#pragma code_seg()
// Property requests arrive at PASSIVE, but this routine must remain resident:
// its short critical sections temporarily run at DISPATCH while holding lock_.
NTSTATUS OamMicState::Property(PPCPROPERTY_REQUEST request) {
    PAGED_CODE();
    if (!request || !request->Irp || !request->PropertyItem || request->InstanceSize != 0 ||
        request->MinorTarget != nullptr || request->Node != static_cast<ULONG>(-1))
        return STATUS_INVALID_PARAMETER;

    const ULONG id = request->PropertyItem->Id;
    if (id > OamEnd) return STATUS_INVALID_DEVICE_REQUEST;
    if (request->Verb & KSPROPERTY_TYPE_BASICSUPPORT) {
        ULONG access = KSPROPERTY_TYPE_BASICSUPPORT | (id == OamGetInfo ? KSPROPERTY_TYPE_GET : KSPROPERTY_TYPE_SET);
        if (request->ValueSize < sizeof(access)) return STATUS_BUFFER_TOO_SMALL;
        return WriteValue(request, &access, sizeof(access));
    }
    if (id == OamGetInfo) {
        if (request->Verb != KSPROPERTY_TYPE_GET) return STATUS_INVALID_DEVICE_REQUEST;
        if (request->ValueSize == 0) { request->ValueSize = sizeof(OamInfo); return STATUS_BUFFER_OVERFLOW; }
        if (request->ValueSize < sizeof(OamInfo)) return STATUS_BUFFER_TOO_SMALL;
        OamInfo info = { OAM_MAGIC, OAM_VERSION, OAM_SAMPLE_RATE, OAM_CHANNELS,
                        OAM_BITS, OAM_MAX_PCM_BYTES, OAM_RING_BYTES, 1, 0, 0 };
        KIRQL oldIrql;
        KeAcquireSpinLock(&lock_, &oldIrql);
        info.flags |= lease_.Active(KeQueryInterruptTime()) ? 2u : 0u;
        info.underrunBytes = ring_.UnderrunBytes();
        info.droppedBytes = ring_.DroppedBytes();
        KeReleaseSpinLock(&lock_, oldIrql);
        return WriteValue(request, &info, sizeof(info));
    }
    if (request->Verb != KSPROPERTY_TYPE_SET) return STATUS_INVALID_DEVICE_REQUEST;
    const ULONG valueBytes = request->ValueSize;
    if ((id != OamWrite && valueBytes != sizeof(OamSessionHeader)) ||
        (id == OamWrite && (valueBytes < sizeof(OamWriteHeader) + 2 ||
                           valueBytes > sizeof(OamWriteHeader) + OAM_MAX_PCM_BYTES)))
        return STATUS_INVALID_BUFFER_SIZE;

    // Aligned storage avoids unaligned 64-bit field reads. At most 1944 bytes.
    struct Packet { OamWriteHeader header; OamUInt8 pcm[OAM_MAX_PCM_BYTES]; } packet = {};
    NTSTATUS status = ReadValue(request, &packet, valueBytes);
    if (!NT_SUCCESS(status)) return status;
    if (!OamValidSession(packet.header.session) ||
        (id == OamWrite && !OamValidWrite(packet.header, valueBytes))) return STATUS_INVALID_PARAMETER;
    const ULONG processId = IoGetRequestorProcessId(request->Irp);
    if (processId == 0) return STATUS_ACCESS_DENIED;

    KIRQL oldIrql;
    KeAcquireSpinLock(&lock_, &oldIrql);
    const OamUInt64 now = KeQueryInterruptTime();
    const bool owned = lease_.Owns(packet.header.session.token, processId);
    if (id == OamBegin) {
        const bool fresh = !owned || !lease_.Active(now);
        if (!lease_.Begin(packet.header.session.token, processId, now)) {
            status = STATUS_DEVICE_BUSY;
        } else {
            if (fresh) ring_.Reset();
            audioExpired_ = false;
        }
    } else if (!owned) {
        status = STATUS_ACCESS_DENIED;
    } else if (id == OamEnd) {
        ring_.Reset();
        lease_.Clear();
        audioExpired_ = true;
    } else {
        // A stalled owner can renew unless another BEGIN acquired its lease.
        ExpireAudio(now);
        ring_.Write(packet.pcm, packet.header.pcmBytes);
        lease_.Renew(packet.header.session.token, processId, now);
        audioExpired_ = false;
    }
    KeReleaseSpinLock(&lock_, oldIrql);
    if (NT_SUCCESS(status)) request->ValueSize = 0;
    return status;
}

NTSTATUS PropertyHandler_OscumaMicrophone(PPCPROPERTY_REQUEST request) {
    PAGED_CODE();
    if (!request || !request->MajorTarget) return STATUS_INVALID_PARAMETER;
    auto miniport = reinterpret_cast<CMiniportWaveRT*>(request->MajorTarget);
    miniport->AddRef();
    const NTSTATUS status = miniport->m_OscumaMic.Property(request);
    miniport->Release();
    return status;
}

#pragma code_seg()
void OamMicState::ExpireAudio(OamUInt64 now) {
    if (!lease_.Active(now) && !audioExpired_) {
        ring_.Reset();
        audioExpired_ = true;
    }
}
void OamMicState::Consume(OamReadCursor& cursor, OamUInt8* output, OamUInt32 bytes) {
    // All data, code and output DMA pages here are nonpaged. Chunk each copy to
    // cap spin-lock hold time even when the audio engine asks for a large buffer.
    while (bytes) {
        OamUInt32 chunk = bytes > OAM_MAX_PCM_BYTES ? OAM_MAX_PCM_BYTES : bytes;
        KIRQL oldIrql;
        KeAcquireSpinLock(&lock_, &oldIrql);
        ExpireAudio(KeQueryInterruptTime());
        ring_.Read(cursor, output, chunk);
        KeReleaseSpinLock(&lock_, oldIrql);
        output += chunk;
        bytes -= chunk;
    }
}
