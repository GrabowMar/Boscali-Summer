using System;
using System.IO;
using System.Runtime.InteropServices;
using BoscaliSummer.Core.Effects.Dlss;

namespace BoscaliSummer.Tests.Suites;

internal static class ReflexPolicyTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Reflex Policy & NVAPI ABI");

        TestRunner.Run("NV_SET_SLEEP_MODE_PARAMS_V1 matches Windows x64 ABI layout and version macro", () =>
        {
            TestRunner.AssertEqual(44, Marshal.SizeOf<NvSetSleepModeParamsV1>(), "struct size == 44 bytes");
            TestRunner.AssertEqual(0, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.Version)).ToInt32(), "Version offset");
            TestRunner.AssertEqual(4, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.LowLatencyMode)).ToInt32(), "LowLatencyMode offset");
            TestRunner.AssertEqual(5, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.LowLatencyBoost)).ToInt32(), "LowLatencyBoost offset");
            TestRunner.AssertEqual(8, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.MinimumIntervalUs)).ToInt32(), "MinimumIntervalUs offset");
            TestRunner.AssertEqual(12, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.UseMarkersToOptimize)).ToInt32(), "UseMarkersToOptimize offset");
            TestRunner.AssertEqual(13, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.UseMinQueueTime)).ToInt32(), "UseMinQueueTime offset");
            TestRunner.AssertEqual(14, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.Rsvd0)).ToInt32(), "Rsvd0 offset");
            TestRunner.AssertEqual(16, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.Rsvd1)).ToInt32(), "Rsvd1 offset");
            TestRunner.AssertEqual(40, Marshal.OffsetOf<NvSetSleepModeParamsV1>(nameof(NvSetSleepModeParamsV1.Rsvd7)).ToInt32(), "Rsvd7 offset");

            uint expectedVer = 0x0001002Cu;
            TestRunner.AssertEqual(expectedVer, NvApiIds.MakeNvApiVersion(44, 1), "MAKE_NVAPI_VERSION(44, 1)");
            TestRunner.AssertEqual(expectedVer, NvSetSleepModeParamsV1.Version1, "NvSetSleepModeParamsV1.Version1");
        });

        TestRunner.Run("NVAPI function IDs and COM vtable constants match verified specs", () =>
        {
            TestRunner.AssertEqual(0x0150E828u, NvApiIds.Initialize, "NvAPI_Initialize");
            TestRunner.AssertEqual(0xD22BDD7Eu, NvApiIds.Unload, "NvAPI_Unload");
            TestRunner.AssertEqual(0xAC1CA9E0u, NvApiIds.D3DSetSleepMode, "NvAPI_D3D_SetSleepMode");
            TestRunner.AssertEqual(0x852CD1D2u, NvApiIds.D3DSleep, "NvAPI_D3D_Sleep");
            TestRunner.AssertEqual(0xAEF96CA1u, NvApiIds.D3DGetSleepStatus, "NvAPI_D3D_GetSleepStatus");
            TestRunner.AssertEqual(7, NvApiIds.D3D12DeviceChildGetDeviceVtblIndex, "ID3D12DeviceChild::GetDevice vtable index");
            TestRunner.AssertEqual(3, NvApiIds.D3D11DeviceChildGetDeviceVtblIndex, "ID3D11DeviceChild::GetDevice vtable index");
            TestRunner.AssertEqual(new Guid("189819f1-1db6-4b57-be54-1821339b85f7"), NvApiIds.IidId3D12Device, "IID_ID3D12Device");
            TestRunner.AssertEqual(new Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), NvApiIds.IidId3D11Device, "IID_ID3D11Device");
            TestRunner.AssertEqual(0x00000800u, NvApiIds.LoadLibrarySearchSystem32, "LOAD_LIBRARY_SEARCH_SYSTEM32");
        });

        TestRunner.Run("ReflexPolicy builds sleep mode params, handles FG override, and computes intervals", () =>
        {
            TestRunner.AssertEqual(ReflexMode.Off, ReflexPolicy.ResolveEffectiveMode(ReflexMode.Off, frameGenActive: false), "Off stays Off without FG");
            TestRunner.AssertEqual(ReflexMode.On, ReflexPolicy.ResolveEffectiveMode(ReflexMode.Off, frameGenActive: true), "Off auto-enables On with FG");
            TestRunner.AssertEqual(ReflexMode.On, ReflexPolicy.ResolveEffectiveMode(ReflexMode.On, frameGenActive: true), "On stays On with FG");
            TestRunner.AssertEqual(ReflexMode.Boost, ReflexPolicy.ResolveEffectiveMode(ReflexMode.Boost, frameGenActive: true), "Boost stays Boost with FG");

            TestRunner.AssertEqual(0u, ReflexPolicy.ComputeMinimumIntervalUs(0), "0 FPS => uncapped");
            TestRunner.AssertEqual(0u, ReflexPolicy.ComputeMinimumIntervalUs(-60), "negative FPS => uncapped");
            TestRunner.AssertEqual(16667u, ReflexPolicy.ComputeMinimumIntervalUs(60), "60 FPS => 16667 us");
            TestRunner.AssertEqual(8333u, ReflexPolicy.ComputeMinimumIntervalUs(120), "120 FPS => 8333 us");
            TestRunner.AssertEqual(6944u, ReflexPolicy.ComputeMinimumIntervalUs(144), "144 FPS => 6944 us");
            TestRunner.AssertEqual(1u, ReflexPolicy.ComputeMinimumIntervalUs(2_000_000), "clamps to >= 1 us");

            NvSetSleepModeParamsV1 off = ReflexPolicy.BuildSleepModeParams(ReflexMode.Off, 16667u, useMarkersToOptimize: true);
            TestRunner.AssertEqual(NvSetSleepModeParamsV1.Version1, off.Version, "Off version");
            TestRunner.AssertEqual((byte)0, off.LowLatencyMode, "Off disables low latency");
            TestRunner.AssertEqual((byte)0, off.LowLatencyBoost, "Off disables boost");
            TestRunner.AssertEqual(0u, off.MinimumIntervalUs, "Off zeroes interval");
            TestRunner.AssertEqual((byte)0, off.UseMarkersToOptimize, "Off zeroes markers flag");
            TestRunner.AssertEqual((byte)0, off.UseMinQueueTime, "Off zeroes queue flag");
            TestRunner.AssertEqual(0u, off.Rsvd1 | off.Rsvd2 | off.Rsvd3 | off.Rsvd4 | off.Rsvd5 | off.Rsvd6 | off.Rsvd7, "Off zeroes reserved fields");

            NvSetSleepModeParamsV1 on = ReflexPolicy.BuildSleepModeParams(ReflexMode.On, 8333u);
            TestRunner.AssertEqual((byte)1, on.LowLatencyMode, "On enables low latency");
            TestRunner.AssertEqual((byte)0, on.LowLatencyBoost, "On keeps boost off");
            TestRunner.AssertEqual(8333u, on.MinimumIntervalUs, "On sets interval");
            TestRunner.AssertEqual((byte)0, on.UseMarkersToOptimize, "On defaults markers off");
            TestRunner.AssertEqual((byte)0, on.UseMinQueueTime, "On keeps queue flag 0");

            NvSetSleepModeParamsV1 boost = ReflexPolicy.BuildSleepModeParams(ReflexMode.Boost, 0u);
            TestRunner.AssertEqual((byte)1, boost.LowLatencyMode, "Boost enables low latency");
            TestRunner.AssertEqual((byte)1, boost.LowLatencyBoost, "Boost enables boost");
            TestRunner.AssertEqual(0u, boost.MinimumIntervalUs, "Boost uncapped");
        });

        TestRunner.Run("ReflexPolicy mode transition guards, Sleep gating, latch, and telemetry labels hold", () =>
        {
            TestRunner.Assert(ReflexPolicy.ShouldApplyMode(false, ReflexMode.Off, 0u, ReflexMode.Off, 0u), "initial apply allowed");
            TestRunner.Assert(!ReflexPolicy.ShouldApplyMode(true, ReflexMode.On, 0u, ReflexMode.On, 0u), "identical mode/interval skipped");
            TestRunner.Assert(ReflexPolicy.ShouldApplyMode(true, ReflexMode.On, 0u, ReflexMode.Boost, 0u), "mode change applies");
            TestRunner.Assert(ReflexPolicy.ShouldApplyMode(true, ReflexMode.On, 0u, ReflexMode.On, 8333u), "interval change applies");

            TestRunner.Assert(!ReflexPolicy.ShouldSleep(ReflexRuntimeState.Unknown, ReflexMode.On), "no Sleep before init");
            TestRunner.Assert(!ReflexPolicy.ShouldSleep(ReflexRuntimeState.Inactive, ReflexMode.On), "no Sleep when inactive");
            TestRunner.Assert(!ReflexPolicy.ShouldSleep(ReflexRuntimeState.Active, ReflexMode.Off), "no Sleep when Off");
            TestRunner.Assert(!ReflexPolicy.ShouldSleep(ReflexRuntimeState.PermanentlyUnavailable, ReflexMode.Boost), "no Sleep when unavailable");
            TestRunner.Assert(ReflexPolicy.ShouldSleep(ReflexRuntimeState.Active, ReflexMode.On), "Sleep when Active + On");
            TestRunner.Assert(ReflexPolicy.ShouldSleep(ReflexRuntimeState.Active, ReflexMode.Boost), "Sleep when Active + Boost");

            var latch = new ReflexAvailabilityLatch();
            TestRunner.AssertEqual(ReflexRuntimeState.Unknown, latch.State, "starts Unknown");
            TestRunner.Assert(latch.CanAttemptInit, "allows initial attempt");
            TestRunner.AssertEqual("uninit", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.Off, ReflexMode.Off), "uninit label");

            latch.MarkActive();
            TestRunner.AssertEqual(ReflexRuntimeState.Active, latch.State, "marks Active");
            TestRunner.AssertEqual("on(fg)", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.Off, ReflexMode.On), "on(fg) label");
            TestRunner.AssertEqual("boost", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.Boost, ReflexMode.Boost), "boost label");
            TestRunner.AssertEqual("on", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.On, ReflexMode.On), "on label");

            latch.MarkInactive();
            TestRunner.AssertEqual("off", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.Off, ReflexMode.Off), "off label");

            latch.ResetIfRecoverable();
            TestRunner.AssertEqual(ReflexRuntimeState.Unknown, latch.State, "recoverable shutdown resets to Unknown");

            latch.LatchUnavailable();
            TestRunner.Assert(latch.IsPermanentlyUnavailable, "latched unavailable");
            TestRunner.Assert(!latch.CanAttemptInit, "blocks retry");
            latch.MarkActive();
            latch.ResetIfRecoverable();
            TestRunner.AssertEqual(ReflexRuntimeState.PermanentlyUnavailable, latch.State, "never unlatches");
            TestRunner.AssertEqual("unavailable", ReflexPolicy.FormatTelemetryLabel(latch.State, ReflexMode.On, ReflexMode.On), "unavailable label");
            TestRunner.Assert(latch.TryConsumeFailureLog(), "logs failure once");
            TestRunner.Assert(!latch.TryConsumeFailureLog(), "suppresses repeated failure logs");
        });

        TestRunner.Run("Reflex wiring source contracts enforce System32 load, zero DlssNativeLoader coupling, and conditional UI", () =>
        {
            string native = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Dlss", "ReflexNative.cs"));
            TestRunner.Assert(native.Contains("LoadLibraryExW(\"nvapi64.dll\", IntPtr.Zero, NvApiIds.LoadLibrarySearchSystem32)", StringComparison.Ordinal), "loads system nvapi64.dll only");
            TestRunner.Assert(!native.Contains("DlssNativeLoader", StringComparison.Ordinal), "ReflexNative never touches DlssNativeLoader");
            TestRunner.Assert(native.Contains("Marshal.Release(device)", StringComparison.Ordinal), "releases cached D3D device COM ref");
            TestRunner.Assert(native.Contains("probe != null", StringComparison.Ordinal), "Unity-safe null check on probe texture");

            string settings = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "PostFx", "EffectsSettings.cs"));
            TestRunner.Assert(settings.Contains("dlss.ClientChoice(\"ReflexMode\"", StringComparison.Ordinal), "registers literal Dlss.ReflexMode key");
            TestRunner.Assert(settings.Contains("visible: () => ReflexNative.IsAvailable", StringComparison.Ordinal), "hides Reflex row when unavailable");

            string service = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Dlss", "DlssService.cs"));
            TestRunner.Assert(service.Contains("ReflexNative.ApplyAndSleep(cachedReflexMode, ShouldRunFg);", StringComparison.Ordinal), "DlssService drives Reflex independently of Dlss.Mode");
            TestRunner.Assert(service.Contains("ReflexNative.Shutdown();", StringComparison.Ordinal), "DlssService shuts down Reflex on Dispose");

            string tuning = File.ReadAllText(TestRepo.Path("src", "Features", "Cockpit", "Runtime", "BaseGameTuning.cs"));
            TestRunner.Assert(tuning.Contains("reflex={ReflexNative.DiagnosticState}", StringComparison.Ordinal), "BaseGameTuning logs reflex state");
        });

        TestRunner.EndSuite();
    }
}
