using System;
using System.IO;

namespace BoscaliSummer.Tests.Suites;

internal static class SupportWingPerfTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Support & Wing Performance, Lifecycle & MP Stability");

        TestRunner.Run("WmcPanel.Activate avoids resetting an already-installed screen while still allowing retry after failure", () =>
        {
            string wmc = Read("src/Features/Wing/Presentation/WmcPanel.cs");
            TestRunner.Assert(
                wmc.Contains("if (Screen == null && (Root != null || Failed)) Reset();", StringComparison.Ordinal),
                "WmcPanel.Activate must guard Reset() so MfdPageHost does not tear down and reinstall WMC");
            TestRunner.Assert(
                wmc.Contains("public void Deactivate()", StringComparison.Ordinal) &&
                wmc.Contains("map.onMapChanged -= overlay.Dirty;\r\n        Reset();", StringComparison.Ordinal) ||
                wmc.Contains("map.onMapChanged -= overlay.Dirty;\n        Reset();", StringComparison.Ordinal),
                "WmcPanel.Deactivate must continue calling Reset() unconditionally");
        });

        TestRunner.Run("Support handlers, caches, visuals, and patches preserve clean scene resets and hot-path guards", () =>
        {
            string cyber = Read("src/Features/Support/Runtime/CyberOpsHandler.cs");
            TestRunner.Assert(
                cyber.Contains("if (activeAdNetDown.Count == 0 || owner == null", StringComparison.Ordinal) &&
                cyber.Contains("if (activeBlackouts.Count == 0 || detector == null", StringComparison.Ordinal),
                "CyberOpsHandler must early-exit when no zone ops are active");

            string detectPatch = Read("src/Features/Support/Patches/CyberDetectScopePatch.cs");
            TestRunner.Assert(
                detectPatch.Contains("out (bool Saved, Unit Prev) __state", StringComparison.Ordinal) &&
                detectPatch.Contains("if (__state.Saved)", StringComparison.Ordinal),
                "CyberDetectScopePatch Finalizer must restore DetectingUnit iff Prefix saved it");

            string space = Read("src/Features/Support/Runtime/SpaceOpsHandler.cs");
            TestRunner.Assert(
                space.Contains("internal static void ClearStaticRefs() => Active = null;", StringComparison.Ordinal) &&
                space.Contains("OpsDefinitions.TryGetAction(pad.ActiveAction, out OpsActionDef stock))", StringComparison.Ordinal),
                "SpaceOpsHandler must expose ClearStaticRefs() and guard TryGetAction result");

            string fires = Read("src/Features/Support/Runtime/FiresOpsHandler.cs");
            TestRunner.Assert(
                fires.Contains("internal static void ClearStaticRefs() => Active = null;", StringComparison.Ordinal) &&
                !fires.Contains("smokeZones.RemoveAll(", StringComparison.Ordinal) &&
                fires.Contains("if (missile == null || missile.disabled || !GameAccess.IsServer()) { enabled = false; return; }", StringComparison.Ordinal),
                "FiresOpsHandler must expose ClearStaticRefs(), avoid closure RemoveAll, and self-disable dead rounds");

            string terrain = Read("src/Features/Support/Runtime/OpsTerrain.cs");
            TestRunner.Assert(
                terrain.Contains("internal static void ClearCache()", StringComparison.Ordinal) &&
                terrain.Contains("lastHit = null;", StringComparison.Ordinal),
                "OpsTerrain must expose ClearCache() to release previous-scene Collider refs");

            string ops = Read("src/Features/Support/Runtime/OpsService.cs");
            TestRunner.Assert(
                ops.Contains("ClearClientLases();", StringComparison.Ordinal) &&
                ops.Contains("OpsTerrain.ClearCache();", StringComparison.Ordinal) &&
                ops.Contains("SpaceOpsHandler.ClearStaticRefs();", StringComparison.Ordinal) &&
                ops.Contains("FiresOpsHandler.ClearStaticRefs();", StringComparison.Ordinal) &&
                ops.Contains("enabledEntry.SettingChanged += OnEnabledChanged;", StringComparison.Ordinal) &&
                ops.Contains("enabledEntry.SettingChanged -= OnEnabledChanged;", StringComparison.Ordinal) &&
                ops.Contains("bypassEntry.SettingChanged += OnBypassChanged;", StringComparison.Ordinal) &&
                ops.Contains("bypassEntry.SettingChanged -= OnBypassChanged;", StringComparison.Ordinal),
                "OpsService must cache hot config entries, unsubscribe on teardown, clear client lases and terrain/handler static refs");

            string baseVis = Read("src/Features/Support/Visuals/OpsBaseVisual.cs");
            TestRunner.Assert(
                baseVis.Contains("StopAllCoroutines();", StringComparison.Ordinal),
                "OpsBaseVisual.ResetForScene must stop in-flight Cookoff coroutines");

            string spaceVis = Read("src/Features/Support/Visuals/SpaceVisuals.cs");
            TestRunner.Assert(
                spaceVis.Contains("if ((orbiters.Count == 0 && flashes.Count == 0) || cam == null || cam != MainCamera()) return;", StringComparison.Ordinal) &&
                spaceVis.Contains("glintMesh.UploadMeshData(true);", StringComparison.Ordinal),
                "SpaceVisuals must early-exit camera callback when idle and drop CPU copy of static glintMesh");

            string callKey = Read("src/Features/Support/Presentation/OpsCallKey.cs");
            TestRunner.Assert(
                callKey.Contains("key.SettingChanged += OnKeyChanged;", StringComparison.Ordinal) &&
                callKey.Contains("key.SettingChanged -= OnKeyChanged;", StringComparison.Ordinal) &&
                callKey.Contains("if ((uint)shown >= (uint)quotes.Count) return;", StringComparison.Ordinal) &&
                callKey.Contains("if ((uint)best >= (uint)radioQuotes.Count || !radioQuotes[best].Ready) return 0;", StringComparison.Ordinal),
                "OpsCallKey must cache keybind via SettingChanged and bounds-check quote lookups");

            string growth = Read("src/Features/Support/Presentation/OpsSitesPanel.Growth.cs");
            TestRunner.Assert(
                growth.Contains("if (changed && lastSlot.W > 0f) Place(lastSlot);", StringComparison.Ordinal),
                "FobHeroOverview.SetHeader must skip Place() when header content is unchanged");
        });

        TestRunner.Run("Support and Wing networking enforce server-peer, silent-server, module, throttle, and disconnect guards", () =>
        {
            string opsNet = Read("src/Features/Support/Runtime/OpsNet.cs");
            TestRunner.Assert(
                Count(opsNet, "!MissionProfile.AllowsModule(\"support\")") >= 4,
                "OpsNet must gate all 4 receive handlers on MissionProfile.AllowsModule(\"support\")");

            string progNet = Read("src/Features/Wing/Runtime/ProgressionNet.cs");
            TestRunner.Assert(
                Count(progNet, "NetHub.IsCurrentServerPeer(sender)") >= 3 &&
                Count(progNet, "NetHub.CanSendToServer(client)") >= 2 &&
                Count(progNet, "!sender.IsConnected") >= 3 &&
                progNet.Contains("PruneStaleTunes();", StringComparison.Ordinal),
                "ProgressionNet must check IsCurrentServerPeer, CanSendToServer, sender.IsConnected, and prune stale tunes instead of wiping active entries");

            string squadNet = Read("src/Features/Wing/Runtime/SquadNet.cs");
            TestRunner.Assert(
                squadNet.Contains("NetHub.CanSendToServer(client)", StringComparison.Ordinal),
                "SquadNet.Request must gate on NetHub.CanSendToServer(client)");

            string ucNet = Read("src/Features/Wing/Runtime/UnitControlNet.cs");
            TestRunner.Assert(
                Count(ucNet, "!MissionProfile.AllowsModule(\"unit-control\")") >= 3 &&
                Count(ucNet, "NetChannels.SenderKey(sender, player)") >= 2,
                "UnitControlNet must gate on unit-control module (allowing ResetAll) and use NetChannels.SenderKey");

            string wingNet = Read("src/Features/Wing/Runtime/WingNet.cs");
            TestRunner.Assert(
                wingNet.Contains("clientThrottle.Remove(NetChannels.PeerKey(p));", StringComparison.Ordinal) &&
                wingNet.Contains("NetChannels.SenderKey(player, p)", StringComparison.Ordinal) &&
                wingNet.Contains("clientThrottle.Prune(Time.unscaledTime);", StringComparison.Ordinal),
                "WingNet must evict disconnected peers from clientThrottle, use NetChannels.SenderKey, and prune on snapshot cadence");
        });

        TestRunner.Run("Wing hot patches, markers, portraits, TailPaint, and UnitControl guards avoid wasted work and leaks", () =>
        {
            string wingPatches = Read("src/Features/Wing/Patches/WingPatches.cs");
            string progressionMgr = Read("src/Features/Wing/Runtime/ProgressionManager.cs");
            TestRunner.Assert(
                wingPatches.Contains("if (manager == null || !manager.HasTunes || __instance == null) return;", StringComparison.Ordinal) &&
                progressionMgr.Contains("internal bool IsActive => cachedProgressionEnabled && cachedModuleAllowed;", StringComparison.Ordinal) &&
                progressionMgr.Contains("MissionProfile.Changed += OnProfileChanged;", StringComparison.Ordinal),
                "AircraftEngineMapPatch must bail on null/empty tunes using ProgressionManager's cached IsActive");
            TestRunner.Assert(
                Count(wingPatches, "if (!WingSurvivalPerks.AnyActive) return;") >= 3,
                "WingLuckPatch, WingFlareReflexPatch, and WingEcmSpecialistPatch must bail early when no survival perks are active");

            string hud = Read("src/Features/Wing/Presentation/WingHudAndMarkers.cs");
            TestRunner.Assert(
                hud.Contains("if (marks.Count == 0 || unit == null) { element = 0; number = 0; return Role.None; }", StringComparison.Ordinal) &&
                hud.Contains("WingSettings.Instance != null ? WingSettings.Instance.MapMarkers.Value : HighlightMode.Off", StringComparison.Ordinal),
                "WingMarkers.RoleOf must fast-exit when empty and MapMarkers reads must null-guard WingSettings.Instance");

            string personnel = Read("src/Features/Wing/Runtime/WingPersonnelRuntime.cs");
            TestRunner.Assert(
                personnel.Contains("staleAces.Add(kv.Key);", StringComparison.Ordinal) &&
                personnel.Contains("if (activeSet) RenderTexture.active = was;", StringComparison.Ordinal),
                "WingSurvivalPerks.RegisterAce must prune destroyed aces and PilotPortrait.ToPortraitPng must restore RenderTexture.active in finally");

            string tailPaint = Read("src/Features/Wing/Visuals/TailPaint.cs");
            TestRunner.Assert(
                tailPaint.Contains("material.HasProperty(LiveryId)", StringComparison.Ordinal) &&
                !tailPaint.Contains("FindPropertyIndex(\"_Livery\")", StringComparison.Ordinal) &&
                tailPaint.Contains("if (art.Drawing.Status != TaskStatus.RanToCompletion) { arts.Remove(art); return null; }", StringComparison.Ordinal),
                "TailPaint must use cached LiveryId and evict faulted/canceled background tasks");

            string turret = Read("src/Features/Wing/Runtime/TurretWeaponController.cs");
            TestRunner.Assert(
                turret.Contains("if (states.Count == 0 || turret == null) return false;", StringComparison.Ordinal) &&
                turret.Contains("if (states.Count == 0 || fc == null) return false;", StringComparison.Ordinal) &&
                turret.Contains("if (states.Count == 0 || internalStationFire ||", StringComparison.Ordinal),
                "TurretWeaponController hot Harmony gates must bail immediately when no surface unit is possessed");

            string ucService = Read("src/Features/Wing/Runtime/UnitControlService.cs");
            TestRunner.Assert(
                ucService.Contains("settings.Enabled.SettingChanged += OnHotSettingChanged;", StringComparison.Ordinal) &&
                ucService.Contains("settings.Enabled.SettingChanged -= OnHotSettingChanged;", StringComparison.Ordinal) &&
                ucService.Contains("bool lead = ballisticLeadCached;", StringComparison.Ordinal),
                "UnitControlService must cache and unsubscribe hot settings");
        });

        TestRunner.EndSuite();
    }

    private static int Count(string text, string needle)
    {
        int count = 0, index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static string Read(string relativePath) => File.ReadAllText(TestRepo.Path(relativePath));
}
