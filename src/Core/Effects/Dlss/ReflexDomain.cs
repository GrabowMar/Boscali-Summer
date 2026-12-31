using System;
using System.Runtime.InteropServices;

namespace BoscaliSummer.Core.Effects.Dlss;

internal enum ReflexMode : byte
{
    Off = 0,
    On = 1,
    Boost = 2,
}

internal enum ReflexRuntimeState : byte
{
    Unknown = 0,
    Active = 1,
    Inactive = 2,
    PermanentlyUnavailable = 3,
}

// Verified NVAPI Reflex identifiers and Direct3D COM vtable constants (Windows x64).
// Source refs:
//   - NVIDIA NVAPI docs: NvAPI_Initialize, NvAPI_Unload, NvAPI_D3D_SetSleepMode,
//     NvAPI_D3D_Sleep, NvAPI_D3D_GetSleepStatus, MAKE_NVAPI_VERSION, _NV_SET_SLEEP_MODE_PARAMS.
//   - Function IDs cross-checked against dxvk-nvapi / NVAPI query interface tables.
//   - COM vtable indices cross-checked against d3d12.h (ID3D12DeviceChild::GetDevice = 7)
//     and d3d11.h (ID3D11DeviceChild::GetDevice = 3).
internal static class NvApiIds
{
    internal const uint Initialize = 0x0150E828u;
    internal const uint Unload = 0xD22BDD7Eu;
    internal const uint D3DSetSleepMode = 0xAC1CA9E0u;
    internal const uint D3DSleep = 0x852CD1D2u;
    internal const uint D3DGetSleepStatus = 0xAEF96CA1u;

    internal const int StatusOk = 0;
    internal const uint NvidiaVendorId = 0x10DEu;
    internal const uint LoadLibrarySearchSystem32 = 0x00000800u;

    // IUnknown (0..2), ID3D12Object (3..6), ID3D12DeviceChild::GetDevice (7).
    internal const int D3D12DeviceChildGetDeviceVtblIndex = 7;
    // IUnknown (0..2), ID3D11DeviceChild::GetDevice (3).
    internal const int D3D11DeviceChildGetDeviceVtblIndex = 3;

    internal static readonly Guid IidId3D12Device = new Guid("189819f1-1db6-4b57-be54-1821339b85f7");
    internal static readonly Guid IidId3D11Device = new Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140");

    // #define MAKE_NVAPI_VERSION(typeName, ver) ((NvU32)(sizeof(typeName) | ((ver) << 16)))
    internal static uint MakeNvApiVersion(int structSizeBytes, int version) =>
        unchecked((uint)((structSizeBytes & 0xFFFF) | ((version & 0xFFFF) << 16)));
}

// Exact mirror of NV_SET_SLEEP_MODE_PARAMS_V1 (_NV_SET_SLEEP_MODE_PARAMS in nvapi.h) on Windows x64:
//   NvU32  version;               // offset 0  (4 bytes)
//   NvBool bLowLatencyMode;       // offset 4  (1 byte, NvBool = NvU8)
//   NvBool bLowLatencyBoost;      // offset 5  (1 byte)
//   [implicit 2-byte alignment padding at offsets 6..7]
//   NvU32  minimumIntervalUs;     // offset 8  (4 bytes)
//   NvBool bUseMarkersToOptimize; // offset 12 (1 byte)
//   NvBool bUseMinQueueTime;      // offset 13 (1 byte; byte 0 of rsvd[31] in older headers, kept 0)
//   NvU8   rsvd[30];              // offsets 14..43 (30 bytes, zeroed)
// Total size: 44 bytes (0x2C), alignment: 4.
[StructLayout(LayoutKind.Sequential)]
internal struct NvSetSleepModeParamsV1
{
    internal const int ExpectedSizeBytes = 44;
    internal static readonly uint Version1 = NvApiIds.MakeNvApiVersion(ExpectedSizeBytes, 1);

    internal uint Version;
    internal byte LowLatencyMode;
    internal byte LowLatencyBoost;
    internal ushort Pad0;
    internal uint MinimumIntervalUs;
    internal byte UseMarkersToOptimize;
    internal byte UseMinQueueTime;
    internal ushort Rsvd0;
    internal uint Rsvd1;
    internal uint Rsvd2;
    internal uint Rsvd3;
    internal uint Rsvd4;
    internal uint Rsvd5;
    internal uint Rsvd6;
    internal uint Rsvd7;
}

internal static class ReflexPolicy
{
    /// <summary>
    /// Resolves the effective Reflex mode. When DLSS-G Frame Generation is active and the player left
    /// Reflex Off, Reflex auto-enables On (matching NVIDIA's DLSS-G low-latency recommendation).
    /// Explicit On and Boost selections are preserved.
    /// </summary>
    internal static ReflexMode ResolveEffectiveMode(ReflexMode requested, bool frameGenActive)
    {
        if (frameGenActive && requested == ReflexMode.Off)
            return ReflexMode.On;
        return requested;
    }

    /// <summary>
    /// Converts a target FPS cap to NVAPI <c>minimumIntervalUs</c> (0 = uncapped).
    /// </summary>
    internal static uint ComputeMinimumIntervalUs(int targetFps)
    {
        if (targetFps <= 0) return 0u;
        long us = (long)System.Math.Round(1_000_000.0 / targetFps);
        if (us < 1L) return 1u;
        if (us > uint.MaxValue) return uint.MaxValue;
        return (uint)us;
    }

    internal static NvSetSleepModeParamsV1 BuildSleepModeParams(
        ReflexMode mode,
        uint minimumIntervalUs = 0u,
        bool useMarkersToOptimize = false)
    {
        bool enabled = mode != ReflexMode.Off;
        return new NvSetSleepModeParamsV1
        {
            Version = NvSetSleepModeParamsV1.Version1,
            LowLatencyMode = enabled ? (byte)1 : (byte)0,
            LowLatencyBoost = mode == ReflexMode.Boost ? (byte)1 : (byte)0,
            MinimumIntervalUs = enabled ? minimumIntervalUs : 0u,
            UseMarkersToOptimize = (enabled && useMarkersToOptimize) ? (byte)1 : (byte)0,
            UseMinQueueTime = 0,
        };
    }

    internal static bool ShouldApplyMode(
        bool hasApplied,
        ReflexMode lastAppliedMode,
        uint lastAppliedIntervalUs,
        ReflexMode targetMode,
        uint targetIntervalUs) =>
        !hasApplied || lastAppliedMode != targetMode || lastAppliedIntervalUs != targetIntervalUs;

    internal static bool ShouldSleep(ReflexRuntimeState state, ReflexMode effectiveMode) =>
        state == ReflexRuntimeState.Active && effectiveMode != ReflexMode.Off;

    internal static string FormatTelemetryLabel(
        ReflexRuntimeState state,
        ReflexMode requested,
        ReflexMode effective)
    {
        if (state == ReflexRuntimeState.PermanentlyUnavailable) return "unavailable";
        if (state == ReflexRuntimeState.Unknown) return "uninit";
        if (effective == ReflexMode.Off) return "off";
        if (requested == ReflexMode.Off && effective == ReflexMode.On) return "on(fg)";
        return effective == ReflexMode.Boost ? "boost" : "on";
    }
}

/// <summary>
/// Latches permanent Reflex unavailability after any initialization or runtime error so callers
/// log at most once and never retry.
/// </summary>
internal sealed class ReflexAvailabilityLatch
{
    private bool failureLogged;

    internal ReflexRuntimeState State { get; private set; } = ReflexRuntimeState.Unknown;
    internal bool IsPermanentlyUnavailable => State == ReflexRuntimeState.PermanentlyUnavailable;
    internal bool CanAttemptInit => State == ReflexRuntimeState.Unknown;

    internal void MarkActive()
    {
        if (!IsPermanentlyUnavailable)
            State = ReflexRuntimeState.Active;
    }

    internal void MarkInactive()
    {
        if (!IsPermanentlyUnavailable)
            State = ReflexRuntimeState.Inactive;
    }

    internal void ResetIfRecoverable()
    {
        if (!IsPermanentlyUnavailable)
            State = ReflexRuntimeState.Unknown;
    }

    internal void LatchUnavailable()
    {
        State = ReflexRuntimeState.PermanentlyUnavailable;
    }

    internal bool TryConsumeFailureLog()
    {
        if (failureLogged) return false;
        failureLogged = true;
        return true;
    }
}
