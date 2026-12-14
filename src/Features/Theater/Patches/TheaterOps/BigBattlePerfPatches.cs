using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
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
/// In high-unit-count battles (180+ units), throttles redundant target rescans on turrets
/// that are already tracking a live enemy target, cutting target-scoring CPU churn in half.
/// </summary>
[HarmonyPatch]
internal static class TurretEngagedRescanThrottlePatch
{
    private const int BigBattleUnitThreshold = 180;
    private const float EngagedRescanIntervalS = 4f;

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.TurretOnCompleteScan;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (__instance == null || __instance.manual) return true;
            if (UnitRegistry.allUnits == null || UnitRegistry.allUnits.Count < BigBattleUnitThreshold)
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
                if (owner.NetworkHQ != null && currentTarget.NetworkHQ == owner.NetworkHQ)
                    return true;

                // Never delay HoldFire or FocusTarget switches on brigade-managed units.
                if (GroundControlBridge.HasAnyControl &&
                    GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
                {
                    if (ctrl.Stance == WarBrigadeStance.HoldFire)
                        return true;
                    if (ctrl.FocusTargetId.IsValid && currentTarget.persistentID != ctrl.FocusTargetId)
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
/// Server-side 1s deduplication on FactionHQ.RpcUpdateTrackingInfo for already-tracked units,
/// slashing Mirage reliable RPC spam in large battles without ever delaying initial discovery.
/// </summary>
[HarmonyPatch]
internal static class FactionHqTrackingDedupPatch
{
    private const float DedupWindowSeconds = 1f;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactionHqRpcUpdateTrackingInfo;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(FactionHQ __instance, PersistentID id)
    {
        try
        {
            if (__instance == null || !GameAccess.IsServer() || __instance.trackingDatabase == null)
                return true;

            // ONLY skip when tracking entry ALREADY exists — never delay initial discovery.
            if (__instance.trackingDatabase.TryGetValue(id, out TrackingInfo ti) && ti != null)
            {
                float age = Time.timeSinceLevelLoad - ti.lastSpottedTime;
                if (age >= 0f && age < DedupWindowSeconds)
                    return false;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.FactionHqTrackingDedup", e);
        }
        return true;
    }
}
