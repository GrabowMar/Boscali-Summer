using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Patches;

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
            if (GameManager.gameState == GameState.Editor)
                return false;
            NetworkManagerNuclearOption network = NetworkManagerNuclearOption.i;
            if (network == null || !network.Server.Active ||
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
                PersistentID ownerId = owner.persistentID;
                if (UnitLobotomyRuntime.IsPossessedFast(ownerId))
                    return true;
                FactionHQ ownerHq = owner.NetworkHQ;
                if (ownerHq != null && currentTarget.NetworkHQ == ownerHq)
                    return true;

                // Never delay HoldFire transitions on Battle Group units.
                if (GroundControlBridge.HasAnyControl &&
                    GroundControlBridge.TryGetControl(ownerId, out GroundUnitControlEntry ctrl) &&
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

    private static bool Prepare() => TurretConeScanTargets.Any();

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() => TurretConeScanTargets.All();

    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached || __instance == null || __instance.manual)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || owner.disabled)
                return true;
            PersistentID ownerId = owner.persistentID;
            if (UnitLobotomyRuntime.IsPossessedFast(ownerId))
                return true;

            bool isFollower = false;
            bool isFar = false;
            if (GroundControlBridge.HasAnyControl &&
                GroundControlBridge.TryGetControl(ownerId, out GroundUnitControlEntry ctrl))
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
            FactionHQ ownerHq = owner.NetworkHQ;
            bool engaged = current != null && !current.disabled &&
                           (ownerHq == null || current.NetworkHQ != ownerHq);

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
/// A datalink or fire-support search ray casts every tracked target in the turret's cones for line of sight, and the pick
/// that follows drops whatever no weapon on the turret can reach. Those are no longer ray cast; the pick is the same.
/// </summary>
[HarmonyPatch]
internal static class TurretOutOfReachPatch
{
    private static bool Prepare() => TurretConeScanTargets.Any();

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() => TurretConeScanTargets.All();

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        MethodInfo game = GameRefs.TheaterAndAiRefs.FactionHqGetTargetsWithinCone;
        var codes = new List<CodeInstruction>(instructions);
        int at = game == null ? -1 : codes.FindIndex(code => code.Calls(game));
        if (at < 0)
        {
            ModLog.WarnOnce("TheaterOps.TurretOutOfReach." + original.Name,
                "Turret sight rays are left as the game casts them: " + original.Name + " changed.");
            return codes;
        }
        // The turret goes in as one more argument; jumps to the old call now land on the load before it.
        codes[at].opcode = OpCodes.Ldarg_0;
        codes[at].operand = null;
        codes.Insert(at + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TurretOutOfReachPatch), nameof(Targets))));
        return codes;
    }

    /// <summary>The faction's targets in the turret's cones as the game lists them, without those out of every station's
    /// reach.</summary>
    internal static List<Unit> Targets(FactionHQ hq, List<Unit> list, Transform from, FiringCone[] cones, bool lineOfSight,
        Turret turret)
    {
        // With no faction the game's own call throws, before anything is touched.
        if (hq == null) return list;
        if (!lineOfSight) return hq.GetTargetsWithinCone(list, from, cones, lineOfSight);
        try
        {
            list.Clear();
            GlobalPosition origin = from.GlobalPosition();
            bool hasSeat = false;
            Vector3 seat = default;
            WeaponStation[] stations = null;
            bool hasFromPos = false;
            Vector3 fromPos = default;
            foreach (KeyValuePair<PersistentID, TrackingInfo> item in hq.trackingDatabase)
            {
                TrackingInfo info = item.Value;
                GlobalPosition position = info.GetPosition();
                if (!FiringConeChecker.VectorWithinFiringCones(cones, position - origin, out _) || !info.TryGetUnit(out Unit unit) ||
                    !hq.IsTargetPositionAccurate(unit, 10f)) continue;
                // An aircraft and a dismounted pilot read the ray's hit later, so their ray is still cast.
                if (unit is not Aircraft && unit is not PilotDismounted)
                {
                    if (!hasSeat)
                    {
                        hasSeat = true;
                        seat = turret.transform.position;
                        stations = turret.weaponStations;
                    }
                    if (OutOfReach(stations, unit.transform.position - seat)) continue;
                }
                if (!hasFromPos)
                {
                    hasFromPos = true;
                    fromPos = from.position;
                }
                if (unit.LineOfSight(fromPos, 1000f)) list.Add(unit);
            }
            return list;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretOutOfReach", e);
            return hq.GetTargetsWithinCone(list, from, cones, lineOfSight);
        }
    }

    private const float ReachRatioSq = 0.7f * 0.7f;

    // The range test of Turret.AssessTargetPriority, which passes over a station before looking at anything else.
    private static bool OutOfReach(WeaponStation[] stations, Vector3 to)
    {
        if (stations == null) return true;
        float distSq = to.sqrMagnitude;
        if (!(distSq > 0f)) return false;
        float thresholdSq = distSq * ReachRatioSq;
        for (int i = 0; i < stations.Length; i++)
        {
            WeaponStation station = stations[i];
            if (station == null) continue;
            WeaponInfo info = station.WeaponInfo;
            if (info == null) continue;
            float maxRange = info.targetRequirements.maxRange;
            if (float.IsNaN(maxRange) || (maxRange >= 0f && maxRange * maxRange >= thresholdSq))
                return false;
        }
        return true;
    }
}

/// <summary>The two turret searches that walk the faction's tracked targets.</summary>
internal static class TurretConeScanTargets
{
    public static bool Any() => GameRefs.UnitControlRefs.TurretDatalinkTargetSearch != null ||
        GameRefs.LobotomyRefs.TurretFireSupportTargetSearch != null;

    public static IEnumerable<MethodBase> All()
    {
        if (GameRefs.UnitControlRefs.TurretDatalinkTargetSearch != null)
            yield return GameRefs.UnitControlRefs.TurretDatalinkTargetSearch;
        if (GameRefs.LobotomyRefs.TurretFireSupportTargetSearch != null)
            yield return GameRefs.LobotomyRefs.TurretFireSupportTargetSearch;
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
