using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Fixes vanilla Capture.Update using wall-clock Time.realtimeSinceStartup, which let bases
/// capture while paused and caused large capture spikes on unpause.
/// </summary>
[HarmonyPatch]
internal static class CaptureScaledTimePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.CaptureUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Capture __instance)
    {
        try
        {
            if (__instance == null) return true;
            if (GameManager.gameState == GameState.Editor ||
                NetworkManagerNuclearOption.i == null ||
                !NetworkManagerNuclearOption.i.Server.Active ||
                __instance.target == null ||
                __instance.target.gridSquares == null)
            {
                return false;
            }

            float now = Time.timeSinceLevelLoad;
            if (__instance.lastCaptureCheck > now)
                __instance.lastCaptureCheck = now;

            if (Time.timeScale > 0f && now - __instance.lastCaptureCheck > __instance.checkInterval)
            {
                float dt = __instance.lastCaptureCheck <= 0f
                    ? __instance.checkInterval
                    : Mathf.Min(now - __instance.lastCaptureCheck, __instance.checkInterval * 4f);
                __instance.lastCaptureCheck = now;
                if (__instance.capturable && !__instance.target.disabled)
                {
                    if (now < 10f)
                        dt *= 100f;
                    __instance.CheckForCapture(dt);
                }
            }

            if (PlayerSettings.debugVis)
                __instance.debugVis();

            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.CaptureScaledTime", e);
            return true;
        }
    }
}

/// <summary>
/// In large battles (configurable via UnitLobotomySettings.TurretThrottleMinUnits, default 80),
/// throttles redundant target rescans on turrets already tracking a live enemy target.
/// </summary>
[HarmonyPatch]
internal static class TurretEngagedRescanThrottlePatch
{
    private const float EngagedRescanIntervalS = 4f;

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.TurretOnCompleteScan;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (__instance == null || __instance.manual) return true;
            int minUnits = UnitLobotomyRuntime.Enabled ? UnitLobotomyRuntime.TurretThrottleMinUnits : 180;
            if (UnitRegistry.allUnits == null || UnitRegistry.allUnits.Count < minUnits)
                return true;

            Unit currentTarget = __instance.target;
            if (currentTarget == null || currentTarget.disabled)
                return true;

            float elapsed = Time.timeSinceLevelLoad - __instance.lastTargetAssessment;
            if (elapsed < 0f || elapsed >= EngagedRescanIntervalS)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner != null)
            {
                if (UnitLobotomyRuntime.IsPossessedFast(owner.persistentID))
                    return true;
                if (owner.NetworkHQ != null && currentTarget.NetworkHQ == owner.NetworkHQ)
                    return true;

                // Never delay HoldFire transitions on Battle Group units.
                if (GroundControlBridge.HasAnyControl &&
                    GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl) &&
                    ctrl.GroupStance == WarGroupStance.HoldFire)
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretEngagedRescanThrottle", e);
            return true;
        }
    }
}

/// <summary>
/// L6: Throttles Turret.DatalinkTargetSearch and Turret.FireSupportTargetSearch cone scans
/// (which iterate the entire FactionHQ.trackingDatabase + sync Physics.Linecast) above
/// TurretThrottleMinUnits or for lobotomized group followers.
/// </summary>
[HarmonyPatch]
internal static class TurretConeScanThrottlePatch
{
    private const float NearIntervalS = 3.0f;
    private const float FarIntervalS = 6.0f;
    private const float UnengagedIntervalS = 1.5f;
    private const int PruneFrom = 1024;

    private static readonly Dictionary<int, float> nextScanAt = new Dictionary<int, float>(PruneFrom);
    private static readonly List<int> expired = new List<int>(PruneFrom);
    private static int pruneAt = PruneFrom;
    private static float lastNow;

    internal static void Reset()
    {
        nextScanAt.Clear();
        pruneAt = PruneFrom;
        lastNow = 0f;
    }

    // An entry whose time has come says the same as no entry. The dead never renew theirs, so this is where they go.
    private static void Prune(float now)
    {
        expired.Clear();
        foreach (KeyValuePair<int, float> kv in nextScanAt)
            if (kv.Value <= now) expired.Add(kv.Key);
        for (int i = 0; i < expired.Count; i++) nextScanAt.Remove(expired[i]);
        pruneAt = Math.Max(PruneFrom, nextScanAt.Count * 2);
    }

    private static bool Prepare() =>
        GameRefs.UnitControlRefs.TurretDatalinkTargetSearch != null ||
        GameRefs.LobotomyRefs.TurretFireSupportTargetSearch != null;

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.UnitControlRefs.TurretDatalinkTargetSearch != null)
            yield return GameRefs.UnitControlRefs.TurretDatalinkTargetSearch;
        if (GameRefs.LobotomyRefs.TurretFireSupportTargetSearch != null)
            yield return GameRefs.LobotomyRefs.TurretFireSupportTargetSearch;
    }

    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached || __instance == null || __instance.manual)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || owner.disabled || UnitLobotomyRuntime.IsPossessedFast(owner.persistentID))
                return true;

            bool isFollower = false;
            bool isFar = false;
            if (GroundControlBridge.HasAnyControl &&
                GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
            {
                if (ctrl.GroupStance == WarGroupStance.HoldFire)
                    return false;
                isFollower = (ctrl.Flags & GroundLobotomyFlags.IsGroupFollower) != 0;
                isFar = (ctrl.Flags & GroundLobotomyFlags.FarLod) != 0;
            }

            bool aboveThreshold = UnitRegistry.allUnits != null &&
                                  UnitRegistry.allUnits.Count >= UnitLobotomyRuntime.TurretThrottleMinUnits;
            if (!aboveThreshold && !isFollower)
                return true;

            if (!isFar)
                isFar = UnitLobotomyRuntime.IsGroundFarLod(owner.GlobalPosition());

            float now = Time.timeSinceLevelLoad;
            if (now < lastNow) nextScanAt.Clear();
            else if (nextScanAt.Count >= pruneAt) Prune(now);
            lastNow = now;

            int key = __instance.GetInstanceID();
            if (nextScanAt.TryGetValue(key, out float allowedAt) && now < allowedAt)
                return false;

            Unit current = __instance.target;
            bool engaged = current != null && !current.disabled &&
                           (owner.NetworkHQ == null || current.NetworkHQ != owner.NetworkHQ);

            float interval = isFar
                ? FarIntervalS
                : (engaged || isFollower ? NearIntervalS : UnengagedIntervalS);
            nextScanAt[key] = now + interval;
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretConeScanThrottle", e);
            return true;
        }
    }
}

/// <summary>
/// L8: Suppresses vanilla ThreatTracker.CheckThreats(), which runs every frame per FactionHQ
/// because lastCheck is never updated and compares otherUnit != trackingInfo against itself
/// (dead O(trackingDatabase) burn every frame on host and clients).
/// </summary>
[HarmonyPatch]
internal static class ThreatTrackerDeadLoopPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.ThreatTrackerCheckThreats;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix() => !UnitLobotomyRuntime.Enabled;
}

/// <summary>
/// Server-side 1s deduplication on FactionHQ.RpcUpdateTrackingInfo for already-tracked units,
/// slashing Mirage reliable RPC spam in large battles without ever delaying initial discovery.
/// </summary>
[HarmonyPatch]
internal static class FactionHqTrackingDedupPatch
{
    private const float DedupWindowSeconds = 1f;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactionHqRpcUpdateTrackingInfo;
    private static bool Prepare() => TargetMethod() != null;

    internal static bool ShouldSkip(FactionHQ hq, PersistentID id)
    {
        if (hq == null || !UnitLobotomyRuntime.IsServerCached || hq.trackingDatabase == null)
            return false;

        // ONLY skip when tracking entry ALREADY exists; never delay initial discovery.
        if (hq.trackingDatabase.TryGetValue(id, out TrackingInfo ti) && ti != null)
        {
            float age = Time.timeSinceLevelLoad - ti.lastSpottedTime;
            if (age >= 0f && age < DedupWindowSeconds)
                return true;
        }
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(FactionHQ __instance, PersistentID id)
    {
        try
        {
            return !ShouldSkip(__instance, id);
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.FactionHqTrackingDedup", e);
            return true;
        }
    }
}
