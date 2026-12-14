using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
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
            if (__instance == null || !GameAccess.IsServer()) return true;
            if (__instance.unit != null && !(__instance.unit is GroundVehicle)) return true;
            if (__instance.movingTarget != null) return true;
            if (__instance.nodes == null || __instance.nodes.Count != 0) return true;
            if (__instance.waypoints == null || __instance.waypoints.Count != 1) return true;
            if (speed < MinArrivalSpeedMps) return true;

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
/// Settles brigade-steered ground vehicles that trigger stuck-reverse right beside their
/// direct destination (6..30 m) so formations park cleanly instead of backing into each other.
/// Runs on main thread after the Burst vehicle job completes.
/// </summary>
[HarmonyPatch]
internal static class GroundVehicleBumpReverseSettlePatch
{
    private const float MinSettleDistSq = 6f * 6f;
    private const float MaxSettleDistSq = 30f * 30f;

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleApplyJobFields;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            if (__instance == null || __instance.disabled || !GameAccess.IsServer() ||
                !GroundControlBridge.HasAnyControl || !__instance.JobFields.IsCreated)
                return;

            if (!GroundControlBridge.TryGetDirectDest(__instance.persistentID, out Vector3 dest))
                return;

            ref GroundVehicleFields f = ref __instance.JobFields.Ref();
            if (f.reverseTimer <= 0f) return;

            GlobalPosition pos = __instance.GlobalPosition();
            float dx = pos.x - dest.x;
            float dz = pos.z - dest.z;
            float distSq = dx * dx + dz * dz;
            if (distSq < MinSettleDistSq || distSq > MaxSettleDistSq) return;

            f.reverseTimer = 0f;
            f.stuckTimer = 0f;
            f.inputs.throttle = 0f;
            f.inputs.steering = 0f;
            f.inputs.brake = 1f;
            f.steeringInfoNullable = null;

            if (__instance.pathfinder != null)
                __instance.pathfinder.ClearDestination();
            __instance.destination = pos;
            GroundControlBridge.ClearDirectDest(__instance.persistentID);
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.GroundVehicleBumpReverseSettle", e);
        }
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
            if (__instance == null || !GameAccess.IsServer() || !GroundControlBridge.HasManagedSupport)
                return true;

            Unit attached = __instance.attachedUnit;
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
