using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Jobs;
using Unity.Collections;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Prevents fast ground vehicles from endlessly orbiting their final waypoint
/// when their turning radius exceeds vanilla's 5 m snap threshold.
/// </summary>
[HarmonyPatch]
internal static class PathfindingAbeamArrivalPatch
{
    private const float MinArrivalSpeedMps = 4f;
    private const float AbeamArrivalRadiusM = 24f;
    private const float AbeamDotThreshold = 0.707f; // cos(45 deg)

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
            // Fast-exit on cheap value checks BEFORE touching dictionaries or bridge lookups.
            if (speed < MinArrivalSpeedMps || !UnitLobotomyRuntime.IsServerCached || __instance == null)
                return true;
            if (__instance.movingTarget != null) return true;
            if (__instance.nodes == null || __instance.nodes.Count != 0) return true;
            if (__instance.waypoints == null || __instance.waypoints.Count != 1) return true;

            if (__instance.unit != null)
            {
                if (!(__instance.unit is GroundVehicle) || UnitLobotomyRuntime.IsPossessedFast(__instance.unit.persistentID))
                    return true;
                // Group followers are steered directly by GroundFollowerSteeringPatch.
                if (UnitLobotomyRuntime.GroundFollowerEnabled &&
                    GroundControlBridge.HasAnyControl &&
                    GroundControlBridge.TryGetControl(__instance.unit.persistentID, out GroundUnitControlEntry entry) &&
                    (entry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0)
                {
                    return true;
                }
            }

            GlobalPosition wp = __instance.waypoints[0];
            float dx = wp.x - position.x;
            float dz = wp.z - position.z;
            float distSq = dx * dx + dz * dz;
            if (distSq >= AbeamArrivalRadiusM * AbeamArrivalRadiusM) return true;

            float dist = Mathf.Sqrt(distSq);
            Vector3 fwdFlat = new Vector3(forward.x, 0f, forward.z);
            float fwdMag = fwdFlat.magnitude;
            if (dist < 0.01f || (fwdMag > 0.01f && Vector3.Dot(new Vector3(dx / dist, 0f, dz / dist), fwdFlat / fwdMag) < AbeamDotThreshold))
            {
                __instance.waypoints.Clear();
                __instance.currentRoad = null;
                __result = null;
                return false;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.PathfindingAbeamArrival", e);
        }
        return true;
    }
}

/// <summary>
/// Batched single-Prefix replacement for GroundVehicleJobSettings.FinishJob (1 Harmony call per
/// FixedUpdate instead of 585x GroundVehicle.ApplyJobFields Postfix trampolines):
/// 1. Skips ApplyJobFields() completely for sleeping vehicles (!f.monoBehaviourEnabled).
/// 2. Settles reversing Battle Group vehicles right beside their direct destination (6..30 m)
///    inline without 384k per-vehicle Harmony + PhysX isKinematic P/Invokes.
/// </summary>
[HarmonyPatch]
internal static class GroundVehicleBumpReverseSettlePatch
{
    private const float MinSettleDistSq = 6f * 6f;
    private const float MaxSettleDistSq = 30f * 30f;

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleJobSettingsFinishJob;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(GroundVehicleJobSettings __instance)
    {
        if (__instance == null)
            return true;

        int count = __instance.countInJob;
        if (count <= 0)
            return false;

        GroundVehicle[] parts = __instance.partsInJob;
        NativeArray<Ptr<GroundVehicleFields>> fieldsArr = __instance.fields;
        if (parts == null || !fieldsArr.IsCreated)
            return true;

        int limit = Math.Min(count, Math.Min(parts.Length, fieldsArr.Length));
        bool checkBumpReverse = UnitLobotomyRuntime.IsServerCached && GroundControlBridge.HasAnyControl;

        JobPerf.GetTimestamp();
        __instance.handle_math2.Complete();
        Ptr<GroundVehicleFields>.JobRunningSafety = false;

        try
        {
            for (int i = 0; i < limit; i++)
            {
                Ptr<GroundVehicleFields> ptr = fieldsArr[i];
                if (!ptr.IsCreated)
                    continue;

                ref GroundVehicleFields f = ref ptr.Ref();
                if (!f.monoBehaviourEnabled)
                    continue;

                GroundVehicle gv = parts[i];
                if (gv == null)
                    continue;

                gv.ApplyJobFields();

                if (!checkBumpReverse || f.reverseTimer <= 0f || gv.disabled)
                    continue;

                if (GroundLobotomyState.ReadNetworkStationary(gv) ||
                    UnitLobotomyRuntime.IsPossessedFast(gv.persistentID))
                    continue;

                if (!GroundControlBridge.TryGetDirectDest(gv.persistentID, out Vector3 dest))
                    continue;

                GlobalPosition pos = gv.GlobalPosition();
                float dx = pos.x - dest.x;
                float dz = pos.z - dest.z;
                float distSq = dx * dx + dz * dz;
                if (distSq < MinSettleDistSq || distSq > MaxSettleDistSq)
                    continue;

                f.reverseTimer = 0f;
                f.stuckTimer = 0f;
                f.inputs.throttle = 0f;
                f.inputs.steering = 0f;
                f.inputs.brake = 1f;
                f.steeringInfoNullable = null;

                if (gv.pathfinder != null)
                    gv.pathfinder.ClearDestination();
                gv.destination = pos;
                GroundControlBridge.ClearDirectDest(gv.persistentID);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            PatchGuard.Report("TheaterOps.GroundVehicleBumpReverseSettle", e);
        }

        return false;
    }
}

/// <summary>
/// Prevents vanilla Repairer autonomous pathing from hijacking repair/engineer trucks
/// that belong to an active War brigade or convoy.
/// </summary>
[HarmonyPatch]
internal static class RepairerAntiHijackPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.RepairerSearchForRepair;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Repairer __instance)
    {
        try
        {
            if (__instance == null || !UnitLobotomyRuntime.IsServerCached)
                return true;

            Unit attached = __instance.attachedUnit;
            if (attached != null && UnitLobotomyRuntime.IsPossessedFast(attached.persistentID))
                return false;
            if (!GroundControlBridge.HasManagedSupport)
                return true;
            if (attached != null && GroundControlBridge.IsManagedSupport(attached.persistentID))
                return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.RepairerAntiHijack", e);
        }
        return true;
    }
}
