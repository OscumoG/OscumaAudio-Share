/* Copyright (c) Microsoft Corporation. All rights reserved.
 * Derived from SysVAD TabletAudioSample/minipairs.h, under MS-PL.
 * OscumaAudio Share changes: register exactly one capture endpoint.
 */
#pragma once
#include "OscumaMicKernel.h"
#include "micintopo.h"
#include "micintoptable.h"
#include "micinwavtable.h"

NTSTATUS CreateMiniportWaveRTSYSVAD(_Out_ PUNKNOWN*, _In_ REFCLSID,
    _In_opt_ PUNKNOWN, _In_ POOL_FLAGS, _In_ PUNKNOWN, _In_opt_ PVOID,
    _In_ PENDPOINT_MINIPAIR);
NTSTATUS CreateMiniportTopologySYSVAD(_Out_ PUNKNOWN*, _In_ REFCLSID,
    _In_opt_ PUNKNOWN, _In_ POOL_FLAGS, _In_ PUNKNOWN, _In_opt_ PVOID,
    _In_ PENDPOINT_MINIPAIR);

static PHYSICALCONNECTIONTABLE MicInTopologyPhysicalConnections[] = {
    { KSPIN_TOPO_BRIDGE, KSPIN_WAVE_BRIDGE, CONNECTIONTYPE_TOPOLOGY_OUTPUT }
};
static ENDPOINT_MINIPAIR MicInMiniports = {
    eMicInDevice,
    L"TopologyMicIn", nullptr, CreateMiniportTopologySYSVAD,
    &MicInTopoMiniportFilterDescriptor, 0, nullptr,
    L"WaveMicIn", nullptr, CreateMiniportWaveRTSYSVAD,
    &MicInWaveMiniportFilterDescriptor, 0, nullptr,
    MICIN_DEVICE_MAX_CHANNELS,
    MicInPinDeviceFormatsAndModes, SIZEOF_ARRAY(MicInPinDeviceFormatsAndModes),
    MicInTopologyPhysicalConnections, SIZEOF_ARRAY(MicInTopologyPhysicalConnections),
    ENDPOINT_NO_FLAGS, nullptr, 0, nullptr
};

// SysVAD's generic adapter references this array even with zero render filters.
// The sole null sentinel is never enumerated. No render device is registered.
static PENDPOINT_MINIPAIR g_RenderEndpoints[1] = { nullptr };
#define g_cRenderEndpoints 0
static PENDPOINT_MINIPAIR g_CaptureEndpoints[] = { &MicInMiniports };
#define g_cCaptureEndpoints (SIZEOF_ARRAY(g_CaptureEndpoints))
#define g_MaxMiniports (g_cCaptureEndpoints * 2)
