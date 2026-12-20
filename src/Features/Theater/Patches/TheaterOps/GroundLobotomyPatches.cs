using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Jobs;
using NuclearOption.NetworkTransforms;
using Unity.Collections;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Cached zero-allocation reflection delegates used by ground lobotomy hot-path patches.
/// </summary>
internal static class GroundLobotomyState
{
    private static readonly AccessTools.FieldRef<object, bool> NetworkStationaryRef =
        Reflect.FieldRef<bool>(typeof(GroundVehicle), "networkStationary");
    private static readonly AccessTools.FieldRef<object, bool> HoldPositionRef =
        Reflect.FieldRef<bool>(typeof(GroundVehicle), "holdPosition");
    private static readonly AccessTools.FieldRef<object, bool> ResetStationaryRef =
        Reflect.FieldRef<bool>(typeof(GroundVehicle), "resetStationary");
    private static readonly AccessTools.FieldRef<object, bool> SlungRef =
        Reflect.FieldRef<bool>(typeof(GroundVehicle), "slung");
    private static readonly AccessTools.FieldRef<object, bool> CommandedDestinationRef =
        Reflect.FieldRef<bool>(typeof(GroundVehicle), "commandedDestination");
    private static readonly AccessTools.FieldRef<object, double> NetTransformNextUpdateRef =
        Reflect.FieldRef<double>(typeof(NuclearOption.NetworkTransforms.NetworkTransformBase), "nextUpdate");
    private static readonly AccessTools.FieldRef<object, GroundVehicle> MobileArtyVehicleRef =
        Reflect.FieldRef<GroundVehicle>(typeof(MobileArtilleryAI), "vehicle");
    private static readonly AccessTools.FieldRef<object, GroundVehicle> RearmAiVehicleRef =
        Reflect.FieldRef<GroundVehicle>(typeof(RearmVehicleAI), "vehicle");
    private static readonly AccessTools.FieldRef<object, Unit> WreckAttachedUnitRef =
        Reflect.FieldRef<Unit>(typeof(WreckCollector), "attachedUnit");

    private static readonly Action<GroundVehicle> UpdateObstaclesDelegate = BuildUpdateObstaclesDelegate();

    private static Action<GroundVehicle> BuildUpdateObstaclesDelegate()
    {
        MethodInfo m = GameRefs.GroundPathingRefs.GroundVehicleUpdateObstacles;
        if (m == null) return null;
        try
        {
            return (Action<GroundVehicle>)Delegate.CreateDelegate(typeof(Action<GroundVehicle>), m);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("GroundLobotomyState.UpdateObstaclesDelegate", ex);
            return null;
        }
    }

    internal static bool ReadNetworkStationary(GroundVehicle gv) =>
        gv != null && NetworkStationaryRef != null && NetworkStationaryRef(gv);

    internal static bool ReadHoldPosition(GroundVehicle gv) =>
        gv != null && (HoldPositionRef != null ? HoldPositionRef(gv) : gv.GetHoldPosition());

    internal static bool ReadResetStationary(GroundVehicle gv) =>
        gv != null && ResetStationaryRef != null && ResetStationaryRef(gv);

    internal static bool ReadSlung(GroundVehicle gv) =>
        gv != null && (SlungRef != null ? SlungRef(gv) : gv.IsSlung());

    internal static bool ReadCommandedDestination(GroundVehicle gv) =>
        gv != null && CommandedDestinationRef != null && CommandedDestinationRef(gv);

    internal static bool HasTurrets(Unit unit)
    {
        if (unit == null) return false;
        List<WeaponStation> stations = unit.weaponStations;
        if (stations == null) return false;
        int n = stations.Count;
        for (int i = 0; i < n; i++)
        {
            WeaponStation ws = stations[i];
            if (ws != null && ws.Turrets != null && ws.Turrets.Count > 0)
                return true;
        }
        return false;
    }

    internal static void WakeGroundVehicle(GroundVehicle gv)
    {
        if (gv == null) return;
        if (gv.JobFields.IsCreated)
        {
            ref GroundVehicleFields fields = ref gv.JobFields.Ref();
            if (!fields.monoBehaviourEnabled || fields.stationary)
            {
                fields.monoBehaviourEnabled = gv.enabled;
                fields.stationary = false;
                fields.stationaryTime = 0f;
            }
        }
        if (ResetStationaryRef != null)
            ResetStationaryRef(gv) = true;
    }

    internal static void InvokeUpdateObstacles(GroundVehicle gv)
    {
        if (gv != null && UpdateObstaclesDelegate != null)
            UpdateObstaclesDelegate(gv);
    }

    internal static void AddNetNextUpdate(NuclearOption.NetworkTransforms.NetworkTransformBase nt, double extraSeconds)
    {
        if (nt == null || NetTransformNextUpdateRef == null || extraSeconds <= 0.0) return;
        NetTransformNextUpdateRef(nt) += extraSeconds;
    }

    internal static GroundVehicle ReadMobileArtyVehicle(MobileArtilleryAI ai) =>
        ai != null && MobileArtyVehicleRef != null ? MobileArtyVehicleRef(ai) : null;

    internal static GroundVehicle ReadRearmAiVehicle(RearmVehicleAI ai) =>
        ai != null && RearmAiVehicleRef != null ? RearmAiVehicleRef(ai) : null;

    internal static Unit ReadWreckAttachedUnit(WreckCollector wc) =>
        wc != null && WreckAttachedUnitRef != null ? WreckAttachedUnitRef(wc) : null;

    internal static bool ShouldSuppressSidecar(Unit unit)
    {
        if (unit == null || unit.disabled || !UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached)
            return false;
        if (UnitLobotomyRuntime.IsPossessedFast(unit.persistentID))
            return false;
        if (!GroundControlBridge.HasAnyControl)
            return false;
        if (!GroundControlBridge.TryGetControl(unit.persistentID, out GroundUnitControlEntry entry))
            return false;
        return (entry.Flags & GroundLobotomyFlags.ManagedByWar) != 0 &&
               (entry.Flags & GroundLobotomyFlags.SuppressSidecar) != 0;
    }

    internal static void Reset()
    {
        // Stateless delegate cache; reserved for future per-scene scratch cleanup.
    }
}

/// <summary>
/// L2: Lobotomized ground Battle Group followers steer directly to their precomputed formation
/// slot target (or leader column trail on bridges), skipping RoadPathfinder.TryPathfind and
/// vanilla's 4-second synchronous 2x Physics.Raycast water checks.
/// </summary>
[HarmonyPatch]
internal static class GroundFollowerSteeringPatch
{
    private const float SlotArriveDistSq = 14f * 14f;
    private const float SlotSlowTurnDistSq = 32f * 32f;

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.PathfindingAgentGetSteerpoint;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(
        PathfindingAgent __instance,
        GlobalPosition position,
        Vector3 forward,
        float speed,
        ref SteeringInfo? __result)
    {
        try
        {
            if (!UnitLobotomyRuntime.GroundFollowerEnabled || !UnitLobotomyRuntime.IsServerCached ||
                __instance == null || !GroundControlBridge.HasAnyControl)
                return true;

            if (__instance.movingTarget != null) return true;
            if (!(__instance.unit is GroundVehicle gv) || gv == null || gv.disabled) return true;
            if (UnitLobotomyRuntime.IsPossessedFast(gv.persistentID)) return true;

            // Never override an explicit player right-click move order on a group follower.
            if (GroundLobotomyState.ReadCommandedDestination(gv))
                return true;

            if (!GroundControlBridge.TryGetControl(gv.persistentID, out GroundUnitControlEntry entry) ||
                (entry.Flags & GroundLobotomyFlags.IsGroupFollower) == 0)
                return true;

            // Honor Hold Position and SettledHold immediately so holding followers decelerate cleanly and sleep.
            if (GroundLobotomyState.ReadHoldPosition(gv) || (entry.Flags & GroundLobotomyFlags.SettledHold) != 0)
            {
                __result = SteeringInfo.None;
                return false;
            }

            if (entry.SlotUpdatedAt <= 0f)
                return true;

            // If this follower itself is mid-bridge on existing road waypoints, finish the crossing cleanly.
            if (__instance.IsOnBridge() && __instance.waypoints != null && __instance.waypoints.Count > 0)
                return true;

            GlobalPosition target = new GlobalPosition(entry.SlotWorldTarget);

            // Bridge drowning guard (#13, #78): when WarRegimentSteerer already set IsOnBridgeOrRoad,
            // entry.SlotWorldTarget holds this follower's distinct per-rank breadcrumb along the road/bridge.
            // Only during the sub-1.5s transient before the next group sync sees the leader enter a bridge,
            // project onto the bridge centerline while preserving each follower's longitudinal spacing.
            if (!entry.IsOnBridgeOrRoad &&
                entry.LeaderId.IsValid &&
                UnitRegistry.TryGetUnit(entry.LeaderId, out Unit leaderUnit) &&
                leaderUnit is GroundVehicle leaderGv && leaderGv != null && !leaderGv.disabled &&
                leaderGv.pathfinder != null && leaderGv.pathfinder.IsOnBridge())
            {
                GlobalPosition leaderPos = leaderGv.GlobalPosition();
                Vector3 lf = leaderGv.transform.forward;
                lf.y = 0f;
                float lMag = lf.magnitude;
                if (lMag > 0.01f)
                    lf /= lMag;
                else
                {
                    Vector3 toLeader = leaderPos - position;
                    toLeader.y = 0f;
                    float d = toLeader.magnitude;
                    lf = d > 0.01f ? toLeader / d : Vector3.forward;
                }
                Vector3 behindVec = leaderPos - position;
                behindVec.y = 0f;
                float curBehind = Vector3.Dot(behindVec, lf);
                float trailM = UnitLobotomyPolicy.ComputeBridgeCenterlineTrailMeters(curBehind);
                target = leaderPos - lf * trailM;
            }

            Vector3 dir = target - position;
            dir.y = 0f;
            float distSq = dir.x * dir.x + dir.z * dir.z;
            if (!float.IsFinite(distSq)) return true;

            if (distSq <= SlotArriveDistSq)
            {
                __result = SteeringInfo.None;
                return false;
            }

            float turnAngle = speed > 4f && distSq < SlotSlowTurnDistSq ? 60f : 0f;
            __result = new SteeringInfo(dir, turnAngle);
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundFollowerSteering", ex);
            return true;
        }
    }
}

/// <summary>
/// L2: Suppresses vanilla GroundVehicle.CheckObstacles autonomous 4s repathing
/// (MissionPosition + TryGetNearestGroundEnemy + UnitCommand.SetDestination) for War-managed vehicles,
/// preserving local UpdateObstacles() only for moving near-camera Battle Group leaders.
/// </summary>
[HarmonyPatch]
internal static class GroundCheckObstaclesLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleCheckObstacles;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(GroundVehicle __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.GroundFollowerEnabled || !UnitLobotomyRuntime.IsServerCached ||
                __instance == null || __instance.disabled || !GroundControlBridge.HasAnyControl)
                return true;

            if (UnitLobotomyRuntime.IsPossessedFast(__instance.persistentID))
                return true;

            if (!GroundControlBridge.TryGetControl(__instance.persistentID, out GroundUnitControlEntry entry) ||
                (entry.Flags & GroundLobotomyFlags.ManagedByWar) == 0)
                return true;

            bool isNearMovingLeader =
                (entry.Flags & (GroundLobotomyFlags.IsGroupFollower | GroundLobotomyFlags.SettledHold | GroundLobotomyFlags.FarLod)) == 0 &&
                __instance.speed > 1f &&
                !UnitLobotomyRuntime.IsGroundFarLod(__instance.GlobalPosition());

            if (isNearMovingLeader)
                GroundLobotomyState.InvokeUpdateObstacles(__instance);

            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundCheckObstaclesLobotomy", ex);
            return true;
        }
    }
}

/// <summary>
/// L2: Skips GroundVehicle.UpdateJobFields_Obstacles main-thread obstacle copy for sleeping,
/// settled-hold, and Far-LOD group follower vehicles.
/// </summary>
[HarmonyPatch]
internal static class GroundObstaclesJobLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleUpdateJobFieldsObstacles;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(GroundVehicle __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.IsServerCached || !UnitLobotomyRuntime.Enabled || __instance == null)
                return true;

            if (__instance.JobFields.IsCreated)
            {
                ref GroundVehicleFields fields = ref __instance.JobFields.Ref();
                if (!fields.monoBehaviourEnabled || (fields.stationary && !fields.steeringInfoNullable.HasValue))
                    return false;
            }

            if (__instance.disabled || !GroundControlBridge.HasAnyControl)
                return true;

            if (UnitLobotomyRuntime.IsPossessedFast(__instance.persistentID))
                return true;

            if (!GroundControlBridge.TryGetControl(__instance.persistentID, out GroundUnitControlEntry entry))
                return true;

            if ((entry.Flags & GroundLobotomyFlags.SettledHold) != 0)
                return false;

            if (UnitLobotomyRuntime.GroundFollowerEnabled &&
                (entry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0 &&
                ((entry.Flags & GroundLobotomyFlags.FarLod) != 0 || UnitLobotomyRuntime.IsGroundFarLod(__instance.GlobalPosition())))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundObstaclesJobLobotomy", ex);
        }
        return true;
    }
}

/// <summary>
/// L3: Batched single-Prefix ground vehicle Burst sleep on GroundVehicleJobSettings.SetArgs_Update
/// (1 Harmony call per FixedUpdate). Evaluates sleep BEFORE GroundVehicle.UpdateJobFields() runs so
/// sleeping stationary kinematic vehicles skip UpdateJobFields' 2x PhysX velocity P/Invokes,
/// UpdateJobFields_Pathfinder, UpdateJobFields_Obstacles, 10 Hz wheel RaycastCommands, ProcessRayCasts,
/// Math2 suspension, and ApplyJobFields — while keeping turrets, damage, and Mirage sync 100% live.
/// </summary>
[HarmonyPatch]
internal static class GroundVehicleSleepPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleJobSettingsSetArgsUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(GroundVehicleJobSettings __instance, Ptr<JobSharedFields> shared)
    {
        try
        {
            if (!UnitLobotomyRuntime.IsServerCached || !UnitLobotomyRuntime.GroundSettledSleep ||
                __instance == null || !shared.IsCreated)
                return true;

            int count = __instance.countInJob;
            GroundVehicle[] parts = __instance.partsInJob;
            NativeArray<Ptr<GroundVehicleFields>> fieldsArr = __instance.fields;
            if (count <= 0 || parts == null || !fieldsArr.IsCreated)
                return false;

            int limit = Math.Min(count, Math.Min(parts.Length, fieldsArr.Length));
            bool isHost = UnitLobotomyRuntime.IsHostCached;
            int frameCount = Time.frameCount;

            // Pass 1: UpdateJobFields for awake vehicles only; put/keep settled stationary kinematic vehicles asleep.
            for (int i = 0; i < limit; i++)
            {
                GroundVehicle gv = parts[i];
                if (gv == null)
                    continue;

                Ptr<GroundVehicleFields> ptr = fieldsArr[i];
                if (ptr.IsCreated)
                {
                    ref GroundVehicleFields fields = ref ptr.Ref();
                    if (fields.stationary && !fields.unitDisabled && !gv.disabled &&
                        GroundLobotomyState.ReadNetworkStationary(gv) &&
                        !GroundLobotomyState.ReadResetStationary(gv) &&
                        !GroundLobotomyState.ReadSlung(gv) &&
                        Mathf.Abs(gv.speed) < UnitLobotomyPolicy.SleepMaxSpeedMps &&
                        !UnitLobotomyRuntime.IsPossessedFast(gv.persistentID) &&
                        (isHost || (gv.rb != null && gv.rb.isKinematic)) &&
                        gv.enabled)
                    {
                        bool holdOrImmobile = !fields.mobile || GroundLobotomyState.ReadHoldPosition(gv);
                        bool idleMobileReadyToSleep = !holdOrImmobile &&
                            !fields.steeringInfoNullable.HasValue &&
                            !UnitLobotomyPolicy.ShouldRunIdleMobileWakeWindow(gv.GetInstanceID(), frameCount);

                        if (holdOrImmobile || idleMobileReadyToSleep)
                        {
                            fields.monoBehaviourEnabled = false;
                            continue;
                        }
                    }
                }

                gv.UpdateJobFields();
            }

            // Pass 2 & 3: Pathfinder and Obstacles ONLY for awake vehicles (skips all ~350-450 sleeping units).
            int tickOffset = shared.Ref().tickOffset;
            for (int j = 0; j < limit; j++)
            {
                if (!GroundVehicleJobSettings.ShouldRunInputs(j, tickOffset))
                    continue;
                Ptr<GroundVehicleFields> ptr = fieldsArr[j];
                if (!ptr.IsCreated || !ptr.Ref().monoBehaviourEnabled)
                    continue;
                GroundVehicle gv = parts[j];
                if (gv != null)
                    gv.UpdateJobFields_Pathfinder();
            }

            for (int k = 0; k < limit; k++)
            {
                if (!GroundVehicleJobSettings.ShouldRunInputs(k, tickOffset))
                    continue;
                Ptr<GroundVehicleFields> ptr = fieldsArr[k];
                if (!ptr.IsCreated || !ptr.Ref().monoBehaviourEnabled)
                    continue;
                GroundVehicle gv = parts[k];
                if (gv != null)
                    gv.UpdateJobFields_Obstacles();
            }

            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundVehicleSleep", ex);
            return true;
        }
    }
}

/// <summary>
/// L3 & L10 damage wake: immediately wakes ANY sleeping ground vehicle (War-managed or garrison/SAM/radar,
/// clearing SettledHold in GroundControlBridge) AND wakes LobotomizedFollow AI aircraft when hit by guns/AAA/flak.
/// Does NOT alter AI aircraft simplePhysics (vanilla UnitPart.TakeDamage already breaks parts cleanly).
/// </summary>
[HarmonyPatch]
internal static class GroundVehicleDamageWakePatch
{
    private const float AirDamageWakeDurationS = 15f;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartApplyDamage;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(UnitPart __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.IsServerCached || !UnitLobotomyRuntime.Enabled ||
                __instance == null || __instance.parentUnit == null)
                return;

            Unit parent = __instance.parentUnit;
            if (parent is GroundVehicle gv && gv != null)
            {
                GroundLobotomyState.WakeGroundVehicle(gv);
                if (GroundControlBridge.HasAnyControl)
                    GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: false);
                return;
            }

            if (UnitLobotomyRuntime.AirWingmanEnabled &&
                parent is Aircraft ac && ac != null && !ac.disabled &&
                AirLobotomyBridge.HasAny &&
                AirLobotomyBridge.TryGet(ac.persistentID, out AirUnitLobotomyEntry aEntry) &&
                aEntry.Mode == AirWingmanMode.LobotomizedFollow)
            {
                AirLobotomyBridge.WakeToEngage(ac.persistentID, AirDamageWakeDurationS, Time.timeSinceLevelLoad);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundVehicleDamageWake", ex);
        }
    }
}

/// <summary>
/// L4: Staggers GroundVehicle.UpdateJobFields_Pathfinder for Far-LOD group followers (5 Hz -> 1.25 Hz)
/// and skips it cleanly for sleeping/settled vehicles while guaranteeing zero extra delay on idle-mobile wake windows.
/// </summary>
[HarmonyPatch]
internal static class GroundFarLodPathfinderPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleUpdateJobFieldsPathfinder;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(GroundVehicle __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.IsServerCached || !UnitLobotomyRuntime.Enabled || __instance == null)
                return true;

            bool inIdleMobileWakeWindow = false;
            if (__instance.JobFields.IsCreated)
            {
                ref GroundVehicleFields fields = ref __instance.JobFields.Ref();
                if (!fields.monoBehaviourEnabled)
                    return false;
                if (fields.stationary)
                {
                    if (!fields.mobile || GroundLobotomyState.ReadHoldPosition(__instance))
                        return false;
                    // Never intersect 1-in-4 Far-LOD stagger with the 1-in-16 idle-mobile wake window (#78 #13).
                    if (UnitLobotomyPolicy.ShouldRunIdleMobileWakeWindow(__instance.GetInstanceID(), Time.frameCount))
                        inIdleMobileWakeWindow = true;
                }
            }

            if (inIdleMobileWakeWindow || __instance.disabled || !GroundControlBridge.HasAnyControl)
                return true;

            PersistentID pid = __instance.persistentID;
            if (UnitLobotomyRuntime.IsPossessedFast(pid))
                return true;

            if (!GroundControlBridge.TryGetControl(pid, out GroundUnitControlEntry entry))
                return true;

            if ((entry.Flags & GroundLobotomyFlags.SettledHold) != 0 &&
                GroundLobotomyState.ReadNetworkStationary(__instance))
                return false;

            if (UnitLobotomyRuntime.GroundFollowerEnabled &&
                (entry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0 &&
                ((entry.Flags & GroundLobotomyFlags.FarLod) != 0 || UnitLobotomyRuntime.IsGroundFarLod(__instance.GlobalPosition())))
            {
                return UnitLobotomyPolicy.ShouldRunFarPathfinderTick(__instance.GetInstanceID(), Time.frameCount);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundFarLodPathfinder", ex);
        }
        return true;
    }
}

/// <summary>
/// L4: Server-only Mirage transform cadence LOD for distant moving ground vehicles.
/// Stretches GroundVehicleNetworkTransform nextUpdate (+0.35s at 3.5-8 km, +0.75s at >8 km)
/// without ever mutating client SyncInterval or interpolation buffers.
/// </summary>
[HarmonyPatch]
internal static class GroundFarLodNetSyncPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.NetworkTransformTimeToUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(NuclearOption.NetworkTransforms.NetworkTransformBase __instance, ref bool __result)
    {
        try
        {
            if (!__result || !UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached || __instance == null)
                return;

            if (!(__instance is GroundVehicleNetworkTransform gvnt))
                return;

            GroundVehicle gv = gvnt.GroundVehicle;
            if (gv == null || gv.disabled || UnitLobotomyRuntime.IsPossessedFast(gv.persistentID))
                return;

            float minDist = UnitLobotomyRuntime.MinDistanceToPlayerMeters(gv.GlobalPosition());
            int tier = UnitLobotomyPolicy.GetGroundFarLodTier(minDist, UnitLobotomyRuntime.GroundFarLodMeters);
            if (tier > 0)
                GroundLobotomyState.AddNetNextUpdate(__instance, UnitLobotomyPolicy.ExtraNetIntervalSeconds(tier));
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroundFarLodNetSync", ex);
        }
    }
}

/// <summary>
/// L5: Safe sensor suppression. Skips TargetDetector.VisualCheck ONLY on unarmed non-sensor-lead
/// support ground followers and non-turret fixed-wing LobotomizedFollow wingmen.
/// NEVER suppresses VisualCheck on turret-armed ground vehicles (MBTs/IFVs/APCs/ATGMs/UGVs) or
/// turret-armed aircraft, because vanilla assignedTargetDetectors / parentUnitTargetDetector turrets
/// acquire targets strictly via TargetDetector.onDetectTarget and never read FactionHQ.trackingDatabase.
/// </summary>
[HarmonyPatch]
internal static class GroupSharedSensorPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.TargetDetectorVisualCheck;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(TargetDetector __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached || __instance == null)
                return true;

            Unit attached = __instance.GetAttachedUnit();
            if (attached == null || attached.disabled)
                return true;

            bool isPossessed = UnitLobotomyRuntime.IsPossessedFast(attached.persistentID);
            if (isPossessed)
                return true;

            bool isUnarmedGroundFollower = false;
            bool isNonTurretAirWingman = false;

            if (UnitLobotomyRuntime.GroundFollowerEnabled &&
                attached is GroundVehicle &&
                GroundControlBridge.HasAnyControl &&
                GroundControlBridge.TryGetControl(attached.persistentID, out GroundUnitControlEntry gEntry))
            {
                if ((gEntry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0 &&
                    (gEntry.Flags & GroundLobotomyFlags.IsSensorLead) == 0)
                {
                    isUnarmedGroundFollower = true;
                }
            }
            else if (UnitLobotomyRuntime.AirWingmanEnabled &&
                attached is Aircraft ac &&
                AirLobotomyBridge.HasAny &&
                AirLobotomyBridge.TryGet(ac.persistentID, out AirUnitLobotomyEntry aEntry) &&
                aEntry.Mode == AirWingmanMode.LobotomizedFollow &&
                !AirLobotomyGuard.IsExcluded(ac))
            {
                isNonTurretAirWingman = true;
            }

            if (!isUnarmedGroundFollower && !isNonTurretAirWingman)
                return true;

            bool hasTurrets = GroundLobotomyState.HasTurrets(attached);
            if (UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                    lobotomyEnabled: true,
                    isServer: true,
                    isPossessed: false,
                    hasTurrets: hasTurrets,
                    isUnarmedGroundFollower: isUnarmedGroundFollower,
                    isNonTurretAirWingman: isNonTurretAirWingman))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.GroupSharedSensor", ex);
        }
        return true;
    }
}

/// <summary>
/// L7: Suppresses MobileArtilleryAI autonomous DriveToDestination hijacks on War-managed units
/// while leaving TargetSearch and Attack fully enabled so FireSupport groups still fire barrages.
/// </summary>
[HarmonyPatch]
internal static class MobileArtilleryDriveLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.MobileArtilleryDriveToDestination;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(MobileArtilleryAI __instance, ref UniTask __result)
    {
        try
        {
            GroundVehicle gv = GroundLobotomyState.ReadMobileArtyVehicle(__instance);
            if (GroundLobotomyState.ShouldSuppressSidecar(gv))
            {
                __result = default;
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.MobileArtilleryDriveLobotomy", ex);
        }
        return true;
    }
}

/// <summary>
/// L7: Suppresses RearmVehicleAI autonomous DriveRearmMission hijacks on War-managed units.
/// </summary>
[HarmonyPatch]
internal static class RearmVehicleDriveLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.RearmVehicleAiDriveMission;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(RearmVehicleAI __instance, ref UniTask __result)
    {
        try
        {
            GroundVehicle gv = GroundLobotomyState.ReadRearmAiVehicle(__instance);
            if (GroundLobotomyState.ShouldSuppressSidecar(gv))
            {
                __result = default;
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.RearmVehicleDriveLobotomy", ex);
        }
        return true;
    }
}

/// <summary>
/// L7: Suppresses WreckCollector.FindWreck autonomous roaming on War-managed vehicles.
/// </summary>
[HarmonyPatch]
internal static class WreckCollectorFindWreckLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.WreckCollectorFindWreck;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(WreckCollector __instance)
    {
        try
        {
            Unit attached = GroundLobotomyState.ReadWreckAttachedUnit(__instance);
            if (GroundLobotomyState.ShouldSuppressSidecar(attached))
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.WreckCollectorFindWreckLobotomy", ex);
        }
        return true;
    }
}

/// <summary>
/// L7: Suppresses WreckCollector.FindDepot autonomous roaming on War-managed vehicles.
/// </summary>
[HarmonyPatch]
internal static class WreckCollectorFindDepotLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.WreckCollectorFindDepot;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(WreckCollector __instance)
    {
        try
        {
            Unit attached = GroundLobotomyState.ReadWreckAttachedUnit(__instance);
            if (GroundLobotomyState.ShouldSuppressSidecar(attached))
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.WreckCollectorFindDepotLobotomy", ex);
        }
        return true;
    }
}
