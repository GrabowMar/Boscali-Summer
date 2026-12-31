using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Ui.Pure;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class CorePerfStabilityTests
{
    private sealed class CountingLogPayload
    {
        public int ToStringCalls;
        public override string ToString()
        {
            ToStringCalls++;
            return "payload";
        }
    }

    private sealed class TestPeer : INetworkPlayer
    {
        public bool IsHost { get; set; }
        public bool IsConnected { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public bool SceneIsReady { get; set; } = true;
        public bool HasCharacter { get; set; } = true;
        public void Send<T>(T message) { }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Core Perf & Stability Regressions");

        TestRunner.Run("NetHub.ScheduleJoinReplay deduplicates identical replays, preserves distinct delays, and enforces cap 256", () =>
        {
            var root = new GameObject("CorePerfNetReplayTest");
            var net = root.AddComponent<NetHub>();
            float savedTime = Time.unscaledTime;
            var savedOverride = GameAccess.NetworkManagerOverride;
            try
            {
                var server = new NetworkServer { Active = true, MessageHandler = new MessageHandler() };
                var client = new NetworkClient { Active = true, IsConnected = true, Player = new TestPeer { IsHost = true }, MessageHandler = new MessageHandler() };
                GameAccess.NetworkManagerOverride = new NetworkManagerNuclearOption { Server = server, Client = client };

                MethodInfo updateMethod = typeof(NetHub).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
                TestRunner.Assert(updateMethod != null, "NetHub.Update exists");

                var peer = new TestPeer();
                int hits = 0;
                Action<INetworkPlayer> send = _ => hits++;

                Time.unscaledTime = 10f;
                // Duplicate call with the same delegate & delays must dedupe while keeping both 3s and 9s entries.
                net.ScheduleJoinReplay(peer, send, firstDelayS: 3f, secondDelayS: 9f);
                net.ScheduleJoinReplay(peer, send, firstDelayS: 3f, secondDelayS: 9f);

                Time.unscaledTime = 13.1f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(1, hits, "duplicate 3s replay fired once");

                Time.unscaledTime = 19.1f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(2, hits, "duplicate 9s replay fired once");

                // Flood beyond cap 256 across distinct peers/delegates must stop growing at 256.
                int flooded = 0;
                Time.unscaledTime = 100f;
                for (int i = 0; i < 320; i++)
                {
                    int captured = i;
                    net.ScheduleJoinReplay(new TestPeer(), _ => flooded += (captured >= 0 ? 1 : 0), firstDelayS: 5f, secondDelayS: 0f);
                }

                FieldInfo queueField = typeof(NetHub).GetField("scheduledReplays", BindingFlags.Instance | BindingFlags.NonPublic);
                TestRunner.Assert(queueField != null, "NetHub.scheduledReplays field exists");
                var queueObj = queueField.GetValue(net) as System.Collections.ICollection;
                TestRunner.Assert(queueObj != null, "scheduledReplays is collection");
                TestRunner.AssertEqual(256, queueObj.Count, "scheduledReplays capped at 256");

                Time.unscaledTime = 106f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(256, flooded, "exactly 256 capped replays executed");
            }
            finally
            {
                GameAccess.NetworkManagerOverride = savedOverride;
                Time.unscaledTime = savedTime;
                UnityEngine.Object.DestroyImmediate(root);
            }
        });

        TestRunner.Run("NetHub.PruneDisconnectedPeers notifies once for peer tracked in both connectedPeers and Modded", () =>
        {
            var root = new GameObject("CorePerfNetDisconnectTest");
            var net = root.AddComponent<NetHub>();
            float savedTime = Time.unscaledTime;
            var savedOverride = GameAccess.NetworkManagerOverride;
            try
            {
                var server = new NetworkServer { Active = true, MessageHandler = new MessageHandler() };
                var client = new NetworkClient { Active = true, IsConnected = true, Player = new TestPeer { IsHost = true }, MessageHandler = new MessageHandler() };
                GameAccess.NetworkManagerOverride = new NetworkManagerNuclearOption { Server = server, Client = client };

                MethodInfo updateMethod = typeof(NetHub).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
                TestRunner.Assert(updateMethod != null, "NetHub.Update exists");

                var peer = new TestPeer();
                var disconnected = new List<INetworkPlayer>();
                net.PeerDisconnected += p => disconnected.Add(p);

                Time.unscaledTime = 50f;
                net.MarkModded(peer);
                peer.IsConnected = false;

                Time.unscaledTime = 51f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(1, disconnected.Count, "disconnected peer reported exactly once");
                TestRunner.Assert(ReferenceEquals(peer, disconnected[0]), "reported peer matches");
            }
            finally
            {
                GameAccess.NetworkManagerOverride = savedOverride;
                Time.unscaledTime = savedTime;
                UnityEngine.Object.DestroyImmediate(root);
            }
        });

        TestRunner.Run("Core source contracts enforce leak, allocation, race, and caching fixes", () =>
        {
            string forest = Read("src", "Core", "Game", "ForestIndex.cs");
            AssertNotContains(forest, "keys.Clone()", "ForestIndex no longer clones keys");
            AssertContains(forest, "if (sharedScene == sceneKey && (idx.Ready || sharedBuilding))", "ForestIndex skips re-scanning treeless scenes");
            AssertContains(forest, "Array.Sort(keys, points, 0, count);", "ForestIndex sorts points once");

            string postFx = Read("src", "Core", "Effects", "PostFx", "PostFxService.cs");
            AssertContains(postFx, "if (!dirty && !liveImpulse", "PostFxService skips Apply when nothing changed");
            string cinematicPost = Read("src", "Core", "Effects", "PostFx", "CinematicPost.cs");
            AssertContains(cinematicPost, "if (component != null) Object.Destroy(component);", "CinematicPost destroys its volume components");
            AssertContains(cinematicPost, "Object.Destroy(profile);", "CinematicPost destroys its volume profile");

            string lights = Read("src", "Core", "Effects", "Immersion", "LightPointsAndCityLights.cs");
            AssertContains(lights, "if (dotTexture != null) Object.Destroy(dotTexture);", "LightPoints destroys dot texture");
            AssertContains(lights, "c.MarkDirty = () => c.Dirty = true;", "CityLights shares one handler per chunk");
            AssertContains(lights, "if (!indexed || dayHidden) return;", "CityLights stops walking chunks in daylight");

            string immPatches = Read("src", "Core", "Effects", "Immersion", "ImmersionPatches.cs");
            string effectsModules = Read("src", "Core", "Effects", "CoreEffectsModules.cs");
            AssertContains(immPatches, "internal static void Release()", "SoftTones exposes Release()");
            AssertContains(immPatches, "createdClips.Add(soft);", "SoftTones tracks only created clips");
            AssertContains(immPatches, "finally\r\n        {\r\n            navLightsScratch.Clear();\r\n        }", "ParkedAircraft clears scratch in finally", normalizeNewlines: true);
            AssertContains(effectsModules, "SoftTones.Release);", "Immersion teardown clears SoftTones");

            string sunGlare = Read("src", "Core", "Effects", "Immersion", "SunGlare.cs");
            string immersionSvc = Read("src", "Core", "Effects", "Immersion", "CockpitImmersionService.cs");
            AssertContains(sunGlare, "data.Generation = requestGeneration;", "SunGlare captures per-request generation");
            AssertContains(sunGlare, "if (requestGeneration != generation) return;\n                pending = false;", "SunGlare checks captured generation before clearing pending", normalizeNewlines: true);
            AssertContains(sunGlare, "rayPixels.GetAwaiter().GetResult()", "SunGlare guards RayPixels completion");
            AssertNotContains(sunGlare, "rayPixels.Result", "SunGlare avoids unguarded rayPixels.Result");
            AssertContains(immersionSvc, "SunGlare.ReleaseData();", "CockpitImmersionService releases SunGlare data in Dispose");
            AssertContains(immersionSvc, "value.HeadMotionEnabled.SettingChanged += OnSettingChanged;", "CockpitImmersionService caches hot settings");

            string feedCam = Read("src", "Core", "Effects", "Fx", "FeedCamera.cs");
            AssertContains(feedCam, "FogDisabledBy", "FeedCamera tracks fog ownership per lens");
            AssertNotContains(feedCam, "fogDisabledForLens", "FeedCamera dropped single bool fog flag");

            string pilotRig = Read("src", "Core", "Effects", "Immersion", "CockpitPilotRig.cs");
            AssertContains(pilotRig, "AssetBundle art = AssetStore.Bundle(ModelsResource, ModelsLimit);\n        if (art == null) return null;", "CockpitPilotRig null-checks bundle", normalizeNewlines: true);

            string nvgOverlay = Read("src", "Core", "Effects", "PostFx", "NvgOverlay.cs");
            string nvgPass = Read("src", "Core", "Effects", "PostFx", "NvgPass.cs");
            AssertContains(nvgOverlay, "else if (lidsShown)", "NvgOverlay skips idle lid RectTransform writes");
            AssertContains(nvgPass, "cmd.RequestAsyncReadback(meter, meterTickets.Rent(meterGeneration));", "NvgPass captures per-request generation");
            AssertContains(nvgPass, "meter.Release();", "NvgPass releases meter RT before Destroy");
            AssertContains(nvgPass, "if (generation != meterGeneration) return;\n        pending = false;", "NvgPass checks captured generation before clearing pending", normalizeNewlines: true);

            string bldgSvc = Read("src", "Core", "Effects", "Buildings", "BuildingDamageService.cs");
            string bldgDebris = Read("src", "Core", "Effects", "Buildings", "BuildingDebrisRenderer.cs");
            string bldgCollapse = Read("src", "Core", "Effects", "Buildings", "BuildingCollapse.cs");
            AssertContains(bldgSvc, "records[state.Record].OwnerId == state.OwnerId", "BuildingDamageService validates OwnerId before ClearRecord");
            AssertContains(bldgSvc, "debris.Tick(dt);", "BuildingDamageService passes dt to debris.Tick");
            AssertContains(bldgSvc, "private bool AnyWounded() => woundedCount > 0;", "BuildingDamageService tracks woundedCount");
            AssertContains(bldgSvc, "private bool AnyBurning() => burningCount > 0;", "BuildingDamageService tracks burningCount");
            AssertContains(bldgDebris, "if (rubbleActiveCount == 0 && debrisActiveCount == 0 && transientGlowCount == 0 && glowQuadCount == 0 && lightCount == 0)", "BuildingDebrisRenderer skips idle DrawAndApplyLights");
            AssertContains(bldgCollapse, "renderer.GetSharedMaterials(candidate.Materials);", "BuildingCollapse avoids sharedMaterials array alloc");

            string fireSvc = Read("src", "Core", "Effects", "Fire", "WorldFireService.cs");
            string smokePool = Read("src", "Core", "Effects", "Fire", "FuelDepotSmokePool.cs");
            AssertContains(fireSvc, "if (cellCooldowns.Count < 256 || now < nextCooldownPrune) return;", "WorldFireService gates cell cooldown pruning");
            AssertNotContains(fireSvc, "if (vehicleCooldowns.Count >= 128) vehicleCooldowns.Clear();", "WorldFireService prunes expired vehicle cooldowns instead of wiping all");
            AssertContains(fireSvc, "expiredVehicleCooldowns.Clear();", "WorldFireService reuses expiredVehicleCooldowns list");
            AssertContains(smokePool, "if (template == null || template.Prefab == null)", "FuelDepotSmokePool retains valid template across Clear");

            string dlssSvc = Read("src", "Core", "Effects", "Dlss", "DlssService.cs");
            string dlssPatches = Read("src", "Core", "Effects", "Dlss", "DlssPatches.cs");
            AssertContains(dlssSvc, "cachedMode != DlssMode.Off", "DlssService caches DlssMode");
            AssertContains(dlssPatches, "CompileFieldAssign", "DlssPatches compiles zero-boxing field setters");
            AssertContains(dlssPatches, "Reflect.FieldRef<UniversalCameraData, int>", "DlssPatches uses FieldRef for pixel size fallback");
            AssertContains(dlssPatches, "DepthFormatField.FieldType == typeof(UnityEngine.Experimental.Rendering.GraphicsFormat)", "DlssPatches guards DepthFormatRef by field type");

            string worldFx = Read("src", "Core", "Effects", "Immersion", "WorldFx.cs");
            string pilot = Read("src", "Core", "Effects", "Immersion", "CockpitPilot.cs");
            string nvgLook = Read("src", "Core", "Effects", "PostFx", "NightVisionLook.cs");
            AssertContains(worldFx, "value.MissileBoomEnabled.SettingChanged += OnSettingChanged;", "WorldFx caches settings");
            AssertContains(pilot, "value.PilotControlMotionEnabled.SettingChanged += OnSettingChanged;", "CockpitPilot caches settings");
            AssertContains(nvgLook, "settings.NightVisionLook.SettingChanged += OnLookChanged;", "NightVisionLook caches NightVisionLook");

            string aiEvasion = Read("src", "Core", "Game", "AiEvasion.cs");
            string pilotTier = Read("src", "Core", "State", "PilotTierState.cs");
            AssertContains(aiEvasion, "LowHeightCooldown", "AiEvasion throttles LowHeight raycasts");
            AssertContains(pilotTier, "public float NextLowHeightAt;", "TierPilot carries NextLowHeightAt");

            string netChannels = Read("src", "Core", "Net", "NetChannels.cs");
            AssertContains(netChannels, "if (minIntervalS > 0f)\n            {\n                float now = Time.unscaledTime;\n                throttle.Prune(now);", "NetChannels skips throttle.Prune when unthrottled", normalizeNewlines: true);
        });

        TestRunner.Run("FrameTimeRing computes 1% low FPS across wraparound and ignores invalid samples", () =>
        {
            var ring = new FrameTimeRing(100);
            TestRunner.AssertEqual(0.0, ring.OnePercentLowFps(), "empty ring returns 0");
            ring.Push(double.NaN);
            ring.Push(double.PositiveInfinity);
            ring.Push(0.0);
            ring.Push(-5.0);
            TestRunner.AssertEqual(0, ring.Count, "invalid samples ignored");

            for (int i = 0; i < 99; i++) ring.Push(10.0);
            ring.Push(50.0);
            TestRunner.AssertEqual(100, ring.Count, "ring full at 100");
            TestRunner.Assert(System.Math.Abs(ring.OnePercentLowFps() - 20.0) < 0.001, "1% worst of 100 frames at 50ms gives 20 FPS");

            // Wrapping overwrites oldest 10ms sample with 100ms, leaving two worst frames -> ceil(100*0.01)=1 worst = 100ms -> 10 FPS.
            ring.Push(100.0);
            TestRunner.AssertEqual(100, ring.Count, "ring wraps without growing");
            TestRunner.Assert(System.Math.Abs(ring.OnePercentLowFps() - 10.0) < 0.001, "wrapped worst frame gives 10 FPS");

            ring.Reset();
            TestRunner.AssertEqual(0, ring.Count, "Reset clears count");
            TestRunner.AssertEqual(0.0, ring.OnePercentLowFps(), "Reset returns 0 FPS");
        });

        TestRunner.Run("PerfTelemetrySnapshot and PerfTelemetryFormat handle thresholds, missing data, and StringBuilder reuse", () =>
        {
            ulong gib = 1024UL * 1024UL * 1024UL;
            var ok = new PerfTelemetrySnapshot(8.24, 6.56, (ulong)(4.0 * gib), (ulong)(6.0 * gib), 58.4);
            var sb = new StringBuilder(96);
            PerfTelemetryFormat.Append(sb, in ok);
            TestRunner.AssertEqual("CPU 8.2 ms \u00b7 GPU 6.6 ms \u00b7 VRAM 4.0/6.0 GB (67%) \u00b7 1% low 58 FPS", sb.ToString(), "formats full telemetry line");
            TestRunner.Assert(!ok.IsVramHigh, "67% VRAM is not amber");

            var at85 = new PerfTelemetrySnapshot(8.0, 6.0, 85UL, 100UL, 60.0);
            var over85 = new PerfTelemetrySnapshot(8.0, 6.0, 86UL, 100UL, 60.0);
            TestRunner.Assert(!at85.IsVramHigh, "exact 85% VRAM stays below amber threshold");
            TestRunner.Assert(over85.IsVramHigh, "86% VRAM triggers amber threshold");

            var noVram = new PerfTelemetrySnapshot(double.NaN, 0.0, 0UL, 0UL, 0.0);
            PerfTelemetryFormat.Append(sb, in noVram);
            TestRunner.AssertEqual("CPU -- ms \u00b7 GPU -- ms \u00b7 1% low -- FPS", sb.ToString(), "omits VRAM and shows dashes when unavailable");

            var close = new PerfTelemetrySnapshot(8.21, 6.59, (ulong)(4.01 * gib), (ulong)(6.0 * gib), 58.2);
            var shifted = new PerfTelemetrySnapshot(8.4, 6.59, (ulong)(4.01 * gib), (ulong)(6.0 * gib), 58.2);
            TestRunner.Assert(ok.RoughlyEquals(in close), "RoughlyEquals ignores sub-0.1 rounding noise");
            TestRunner.Assert(!ok.RoughlyEquals(in shifted), "RoughlyEquals detects 0.2ms change");
        });

        TestRunner.Run("Wave 2 Core telemetry, DXGI safety, RenderGraph, and UI source contracts hold", () =>
        {
            string probe = Read("src", "Core", "Diagnostics", "GpuVramProbe.cs");
            AssertContains(probe, "645967a4-1392-4310-a798-8053ce3e93fd", "GpuVramProbe uses IDXGIAdapter3 IID");
            AssertContains(probe, "if (adapter3 != IntPtr.Zero) Marshal.Release(adapter3);", "GpuVramProbe releases adapter3 in finally");
            AssertContains(probe, "if (chosenAdapter != IntPtr.Zero) Marshal.Release(chosenAdapter);", "GpuVramProbe releases adapter1 in finally");
            AssertContains(probe, "if (factory != IntPtr.Zero) Marshal.Release(factory);", "GpuVramProbe releases factory in finally");
            AssertContains(probe, "catch (DllNotFoundException)", "GpuVramProbe falls back cleanly when dxgi.dll absent");
            AssertContains(probe, "Application.isBatchMode", "GpuVramProbe skips headless mode");

            string perfPanel = Read("src", "Core", "Ui", "SettingsMfdPanel.Client.cs");
            AssertContains(perfPanel, "new PerfTelemetrySampler()", "Performance tab wires live telemetry sampler");
            AssertContains(perfPanel, "ZString.CreateStringBuilder(", "Performance tab uses zero-alloc ZString builder");
            AssertContains(perfPanel, "AppendTelemetry(", "Performance tab formats telemetry via AppendTelemetry");
            AssertContains(perfPanel, "telemetryNote.Set(ref sb,", "Performance tab submits telemetry without string alloc");
            AssertContains(perfPanel, "snap.IsVramHigh ? AvState.Caution : AvState.Info", "Performance tab tints high VRAM amber");
            AssertContains(perfPanel, "flow.Ticker.Add(page, AvTickRate.Slow, RefreshTelemetry);", "Performance tab refreshes telemetry only on Slow tick when visible");

            string avNote = Read("src", "Core", "Ui", "Fui", "AvNote.cs");
            AssertContains(avNote, "text.SetCharArray(textBuffer, 0, len);", "AvNote supports StringBuilder SetCharArray without string alloc");

            string mapLayer = Read("src", "Core", "Ui", "TacticalMapLayerBase.cs");
            AssertNotContains(mapLayer, "AvText.Fit(label, false);", "TacticalMapLayerBase callouts avoid volatile AutoSize");
            AssertContains(mapLayer, "if (hostChanged || childCount != lastSiblingCount)", "TacticalMapLayerBase gates sibling reordering");

            string dlssPasses = Read("src", "Core", "Effects", "Dlss", "DlssRenderPasses.cs");
            AssertContains(dlssPasses, "builder.SetRenderFunc(static (", "DlssRenderPasses uses static RenderGraph lambdas");
            AssertNotContains(dlssPasses, "builder.SetRenderFunc((", "DlssRenderPasses has no non-static capturing RenderGraph lambdas");
        });

        TestRunner.Run("Wave 3 Core cleanup, MFD reset, UploadMeshData, RT Release, Readback tickets, and ConfigEntry cache contracts hold", () =>
        {
            string mfdHost = Read("src", "Core", "Game", "MfdHost.cs");
            AssertContains(mfdHost, "internal static void ClearSharedMfd()", "MfdPanelInstaller exposes ClearSharedMfd");
            AssertContains(mfdHost, "sharedMfd = null;", "ClearSharedMfd clears cached VirtualMFD");
            AssertContains(mfdHost, "nextScan = 0f;", "ClearSharedMfd resets scan throttle");

            string kneeboard = Read("src", "Core", "Effects", "Immersion", "Kneeboard.cs");
            AssertContains(kneeboard, "built.UploadMeshData(true);", "Kneeboard static mesh marks non-readable");

            string chaff = Read("src", "Core", "Effects", "Fx", "ChaffVisuals.cs");
            AssertContains(chaff, "sharedStrip.UploadMeshData(true);", "ChaffVisuals static strip mesh marks non-readable");

            string rtPool = Read("src", "Core", "Effects", "Fx", "FxRtPool.cs");
            AssertContains(rtPool, "target.Release();\n                UnityEngine.Object.Destroy(target);", "FxRtPool.ReleaseAll calls Release before Destroy", normalizeNewlines: true);

            string unsafePass = Read("src", "Core", "Effects", "Fx", "UnsafeFxPass.cs");
            AssertContains(unsafePass, "internal sealed class AsyncReadbackTickets", "UnsafeFxPass defines AsyncReadbackTickets pool");
            AssertContains(unsafePass, "Owner.Return(this);\n            Owner.handler(request, gen);", "AsyncReadbackTickets returns ticket before invoking handler", normalizeNewlines: true);

            string sunGlare = Read("src", "Core", "Effects", "Immersion", "SunGlare.cs");
            AssertNotContains(sunGlare, "request => OnReadback(request, requestGeneration)", "SunGlare removes per-probe closure allocation");
            AssertContains(sunGlare, "data.Tickets.Rent(data.Generation)", "SunGlare rents pooled readback ticket in Execute");
            AssertContains(sunGlare, "target.Release();\n                    UnityEngine.Object.Destroy(target);", "SunGlare.SlotPass releases RT before Destroy", normalizeNewlines: true);

            string nvgPass = Read("src", "Core", "Effects", "PostFx", "NvgPass.cs");
            AssertNotContains(nvgPass, "request => OnMeter(request, generation)", "NvgPass removes per-meter closure allocation");
            AssertContains(nvgPass, "meterTickets.Rent(meterGeneration)", "NvgPass rents pooled readback ticket");

            string fireSettings = Read("src", "Core", "Effects", "Fire", "FireAndDestructionSettings.cs");
            AssertContains(fireSettings, "FiresEnabled.SettingChanged += OnSettingChanged;", "FireAndDestructionSettings caches FiresEnabled with named handler");
            AssertContains(fireSettings, "internal void Unsubscribe()", "FireAndDestructionSettings exposes Unsubscribe");
            AssertContains(fireSettings, "public bool DemolishUnoccupied => demolishUnoccupiedCached;", "FireAndDestructionSettings exposes cached DemolishUnoccupied");

            string coreEffectsModules = Read("src", "Core", "Effects", "CoreEffectsModules.cs");
            AssertContains(coreEffectsModules, "ctx.OnTeardown(settings.Unsubscribe);", "FireDestructionCoreModule unsubscribes FireAndDestructionSettings on teardown");

            string worldFire = Read("src", "Core", "Effects", "Fire", "WorldFireService.cs");
            AssertNotContains(worldFire, "Fire.FiresEnabled.Value", "WorldFireService avoids per-impact FiresEnabled.Value");
            AssertNotContains(worldFire, "Fire.DemolishUnoccupiedBuildings.Value", "WorldFireService avoids DemolishUnoccupiedBuildings.Value");

            string immersionPatches = Read("src", "Core", "Effects", "Immersion", "ImmersionPatches.cs");
            AssertContains(immersionPatches, "internal static bool On => onCached;", "SoftTones.On reads cached flags");

            string externalStores = Read("src", "Core", "Game", "ExternalStores.cs");
            AssertNotContains(externalStores, "w.hardpoint?.bayDoors", "ExternalStores avoids ?. on Unity hardpoint");
            AssertContains(externalStores, "w.hardpoint == null || w.hardpoint.bayDoors == null", "ExternalStores uses Unity-safe null check");
            AssertContains(externalStores, "a.Owner != sender", "ExternalStores verifies aircraft ownership matches sender");
            AssertContains(externalStores, "throttle.Prune(now);", "ExternalStores prunes SenderThrottle");
            AssertContains(externalStores, "internal static void OnPeerDisconnected(INetworkPlayer peer)", "ExternalStores exposes disconnect eviction");
            AssertContains(externalStores, "internal static void Clear() => throttle.Clear();", "ExternalStores exposes Clear");

            string autosave = Read("src", "Core", "Game", "BattleAutosave.cs");
            AssertNotContains(autosave, "minutes?.Value", "BattleAutosave avoids per-tick ConfigEntry.Value");
            AssertContains(autosave, "int every = configuredMinutes;", "BattleAutosave reads cached minutes");

            string dlssService = Read("src", "Core", "Effects", "Dlss", "DlssService.cs");
            AssertContains(dlssService, "if (wantsAny)\n        {\n            DlssNativeLoader.BeginPreload();", "DlssService defers native preload until a DLSS feature is enabled", normalizeNewlines: true);
            AssertContains(dlssService, "Off (loads when enabled)", "DlssService reports clear status while deferred");
        });

        TestRunner.Run("Wave 4B CoreLoop list snapshot, EMA, live ProfileTicks toggle, ModLog skip, and FastCodec >1MiB pool work", () =>
        {
            // 1. CoreLoop list SnapshotJobs + rolling EmaMs + pre-split phase dispatch.
            var loopRoot = new GameObject("Wave4BCoreLoopTest");
            var loop = loopRoot.AddComponent<CoreLoop>();
            try
            {
                int frameHits = 0, lateHits = 0, fixedHits = 0;
                loop.RegisterEveryFrame("w4b", () => frameHits++, TickPhase.Update, label: "FrameOnly");
                loop.RegisterEveryFrame("w4b", () => lateHits++, TickPhase.LateUpdate, label: "LateOnly");
                loop.RegisterEveryFrame("w4b", () => fixedHits++, TickPhase.FixedUpdate, label: "FixedOnly");
                loop.ProfileTicks = true;

                loop.StepUpdate(0.016f, 1f, 1f);
                loop.StepLateUpdate(0.016f);
                loop.StepFixedUpdate(0.02f);
                TestRunner.AssertEqual(1, frameHits, "FrameOnly ran once");
                TestRunner.AssertEqual(1, lateHits, "LateOnly ran once");
                TestRunner.AssertEqual(1, fixedHits, "FixedOnly ran once");

                var list = new List<CoreLoopJobSnapshot>(8);
                loop.SnapshotJobs(list, resetStats: true);
                TestRunner.AssertEqual(3, list.Count, "list overload returns all 3 jobs");
                for (int i = 0; i < list.Count; i++)
                {
                    TestRunner.AssertEqual(1L, list[i].Calls, "job recorded 1 call");
                    TestRunner.Assert(list[i].EmaMs >= 0.0, "EmaMs non-negative");
                }

                loop.SnapshotJobs(list, resetStats: false);
                TestRunner.AssertEqual(3, list.Count, "reused list keeps exact count");
                for (int i = 0; i < list.Count; i++)
                {
                    TestRunner.AssertEqual(0L, list[i].Calls, "resetStats cleared Calls");
                    TestRunner.AssertEqual(0.0, list[i].EmaMs, "resetStats cleared EmaMs");
                }
            }
            finally
            {
                loop.ClearAll();
                UnityEngine.Object.DestroyImmediate(loopRoot);
            }

            // 2. BoscaliMod subscribes CoreLoop.ProfileTicks to VerboseLogging.SettingChanged.
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_w4b_" + Guid.NewGuid().ToString("N") + ".cfg");
            BoscaliMod mod = null;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var log = new ManualLogSource("Wave4BModTest");
                mod = BoscaliMod.Start(log, settings, _ => Array.Empty<FeatureModule>());
                TestRunner.Assert(!mod.Loop.ProfileTicks, "ProfileTicks starts false by default");
                settings.Diagnostics.VerboseLogging.Value = true;
                TestRunner.Assert(mod.Loop.ProfileTicks, "ProfileTicks enables live on VerboseLogging.SettingChanged");
                settings.Diagnostics.VerboseLogging.Value = false;
                TestRunner.Assert(!mod.Loop.ProfileTicks, "ProfileTicks disables live on VerboseLogging.SettingChanged");
            }
            finally
            {
                mod?.Dispose();
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }

            // 3. ModLog.For skips formatting when root has no listener, and forwards when a direct subscriber is attached.
            var silentRoot = new ManualLogSource("Wave4BSilentRoot");
            ManualLogSource child = ModLog.For(silentRoot, "sub");
            var payload = new CountingLogPayload();
            child.LogInfo(payload);
            TestRunner.AssertEqual(0, payload.ToStringCalls, "ModLog.For skips ToString when root has no listener");

            var received = new List<string>(2);
            EventHandler<LogEventArgs> onLog = (_, e) => received.Add(e.Data as string);
            silentRoot.LogEvent += onLog;
            try
            {
                child.LogInfo(payload);
                child.LogInfo("hello");
                TestRunner.AssertEqual(1, payload.ToStringCalls, "ModLog.For formats payload when listener attached");
                TestRunner.AssertEqual(2, received.Count, "listener received both forwarded messages");
                TestRunner.AssertEqual("[sub] payload", received[0], "object payload tagged properly");
                TestRunner.AssertEqual("[sub] hello", received[1], "string payload tagged properly");
            }
            finally
            {
                silentRoot.LogEvent -= onLog;
            }

            // 4. FastCodec handles > 1 MiB payloads through bounded LargePool cleanly.
            const int bigLen = 1_200_000;
            var big = new byte[bigLen];
            for (int i = 0; i < bigLen; i++) big[i] = (byte)((i * 31 + (i >> 9)) & 0xFF);
            byte[] packed = FastCodec.EncodeLz4(big);
            TestRunner.Assert(FastCodec.IsLz4(packed), "large encode emits BSL4 header");
            TestRunner.Assert(FastCodec.TryDecodeLz4(packed, bigLen, out byte[] decoded), "large decode succeeds");
            TestRunner.AssertEqual(bigLen, decoded.Length, "large decode length matches");
            TestRunner.AssertEqual(big[0], decoded[0], "large decode first byte");
            TestRunner.AssertEqual(big[bigLen - 1], decoded[bigLen - 1], "large decode last byte");
        });

        TestRunner.Run("Wave 4B Core source contracts hold", () =>
        {
            string tuning = Read("src", "Features", "Cockpit", "Runtime", "BaseGameTuning.cs");
            AssertContains(tuning, "if (now >= nextCapHoldAt)", "BaseGameTuning polls caps at ~1 Hz");
            AssertContains(tuning, "HoldShadowCap();", "BaseGameTuning holds shadow cap");
            AssertContains(tuning, "if (!dlssActive) HoldScaleCap();", "BaseGameTuning holds scale cap");
            AssertContains(tuning, "if (lastResetFrame == frame && !dirty) return;", "BaseGameTuning deduplicates same-frame ResetForScene");
            AssertContains(tuning, "QualitySettings.asyncUploadBufferSize", "BaseGameTuning raises asyncUploadBufferSize");
            AssertContains(tuning, "QualitySettings.asyncUploadPersistentBuffer = true;", "BaseGameTuning enables asyncUploadPersistentBuffer");
            AssertContains(tuning, "audioVoicesConfigured = true;", "BaseGameTuning latches EnsureAudioVirtualVoices one-shot");
            AssertContains(tuning, "LogMemoryPressure(", "BaseGameTuning logs memory pressure transitions with VRAM");
            AssertContains(tuning, "EvaluateUnit(unit, now)", "DistantAudioCuller hoists float now out of loop");

            string mod = Read("src", "Core", "BoscaliMod.cs");
            AssertContains(mod, "verboseLogging.SettingChanged += OnVerboseLoggingChanged;", "BoscaliMod subscribes ProfileTicks to VerboseLogging");
            AssertContains(mod, "verboseLogging.SettingChanged -= OnVerboseLoggingChanged;", "BoscaliMod unsubscribes ProfileTicks in Dispose");
            AssertContains(mod, "Boot phases (ms):", "BoscaliMod logs bootPhases breakdown");

            string coreLoop = Read("src", "Core", "Lifecycle", "CoreLoop.cs");
            AssertContains(coreLoop, "private Job[] frameJobs", "CoreLoop pre-splits frameJobs");
            AssertContains(coreLoop, "private Job[] lateJobs", "CoreLoop pre-splits lateJobs");
            AssertContains(coreLoop, "private Job[] fixedJobs", "CoreLoop pre-splits fixedJobs");
            AssertContains(coreLoop, "SnapshotJobs(List<CoreLoopJobSnapshot> dest", "CoreLoop provides list SnapshotJobs overload");
            AssertContains(coreLoop, "public readonly double EmaMs;", "CoreLoopJobSnapshot exposes rolling EmaMs");

            string fxBus = Read("src", "Core", "Effects", "Fx", "FxBus.cs");
            AssertContains(fxBus, "state[\"fxEmaMs.\" + pair.Key]", "FxBus reports EMA timing");
            AssertContains(fxBus, "state[\"fxMaxMs.\" + pair.Key]", "FxBus reports max timing");

            string fastCodec = Read("src", "Core", "Assets", "FastCodec.cs");
            AssertContains(fastCodec, "ArrayPool<byte>.Create(LargePoolMaxBytes, 2)", "FastCodec pools >1 MiB encodes");

            string contentPack = Read("src", "Core", "Game", "ContentPack.cs");
            AssertNotContains(contentPack, "Resources.FindObjectsOfTypeAll(typeof(Object))", "ContentPack never scans typeof(Object)");
            AssertContains(contentPack, "Resources.FindObjectsOfTypeAll(needed)", "ContentPack scans per needed type");
            AssertContains(contentPack, "entrySet", "ContentPack.Unlist uses HashSet + reverse for");

            string gameRefsNet = Read("src", "Core", "Game", "GameRefs.Net.cs");
            AssertNotContains(gameRefsNet, "CompileStaticFieldGetter", "GameRefs.Net drops dup static Expression.Compile getter");
            AssertNotContains(gameRefsNet, "CompileObjectFieldGetter", "GameRefs.Net drops dup object Expression.Compile getter");

            string fxHelpers = Read("src", "Core", "Effects", "Fx", "FxHelpers.cs");
            AssertContains(fxHelpers, "GameRefs.UrpRefs.CameraDataCachedVolumeStacksRef", "FxHelpers uses FieldRef");
            AssertNotContains(fxHelpers, "ReadCachedVolumeStacks", "FxHelpers drops removed ReadCachedVolumeStacks");

            string settingsReg = Read("src", "Core", "Settings", "SettingsRegistry.cs");
            AssertContains(settingsReg, "new Dictionary<string, string>(map.Count, StringComparer.Ordinal)", "SettingsRegistry.WithTheaterOff uses Ordinal comparer");

            string threatPic = Read("src", "Core", "Ai", "Strategic", "ThreatPictureService.cs");
            AssertContains(threatPic, "Interlocked.Exchange(ref buildInFlight, 0);\n                    throw;", "ThreatPictureService resets buildInFlight if Task.Run throws", normalizeNewlines: true);

            string batchRay = Read("src", "Core", "Game", "BatchRaycastService.cs");
            AssertContains(batchRay, "finally\n        {\n            hasPending = false;\n            pendingCount = 0;\n        }", "BatchRaycastService clears pending state in finally", normalizeNewlines: true);
        });

        TestRunner.EndSuite();
    }

    private static string Read(params string[] parts) => File.ReadAllText(TestRepo.Path(parts));

    private static void AssertContains(string text, string expected, string label, bool normalizeNewlines = false)
    {
        string haystack = normalizeNewlines ? text.Replace("\r\n", "\n") : text;
        string needle = normalizeNewlines ? expected.Replace("\r\n", "\n") : expected;
        TestRunner.Assert(haystack.Contains(needle, StringComparison.Ordinal), label);
    }

    private static void AssertNotContains(string text, string forbidden, string label)
    {
        TestRunner.Assert(!text.Contains(forbidden, StringComparison.Ordinal), label);
    }
}
