using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Patches;

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.MoveFromDepot))]
internal static class GroundFrontDepotPatch
{
    [HarmonyPostfix]
    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            if (__instance != null && !UnitControlState.IsUnitPossessed(__instance.persistentID) &&
                WarRegimentSteerer.Active != null)
                WarRegimentSteerer.Active.Enroll(__instance);
        }
        catch (Exception error) { ModLog.WarnOnce("WarRegimentSteerer.Depot", error); }
    }
}

/// <summary>
/// Sends AI ground vehicles where the war wants them instead of to the game's closest mission position; followers in a
/// battle group are left to their formation slot.
/// </summary>
[HarmonyPatch]
internal static class MissionPositionAdvancePriorityPatch
{
    [HarmonyTargetMethod]
    private static MethodBase Target() => GameRefs.TheaterAndAiRefs.MissionPositionTryGetClosestPosition;

    [HarmonyPrepare]
    private static bool Prepare() => Target() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit unit, ref GlobalPosition destination, ref bool __result)
    {
        if (!(unit is GroundVehicle vehicle) || vehicle == null || WarRegimentSteerer.Active == null ||
            UnitControlState.IsUnitPossessed(vehicle.persistentID)) return;
        try
        {
            // Leader-only steering: lobotomized Battle Group followers steer directly to formation slots.
            if (UnitLobotomyRuntime.GroundFollowerEnabled &&
                GroundControlBridge.HasAnyControl &&
                GroundControlBridge.TryGetControl(vehicle.persistentID, out GroundUnitControlEntry entry) &&
                (entry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0)
            {
                return;
            }

            if (!WarRegimentSteerer.Active.TryGetDestination(vehicle, out GlobalPosition warDestination)) return;
            destination = warDestination;
            __result = true;
        }
        catch (Exception error) { ModLog.WarnOnce("WarRegimentSteerer.Destination", error); }
    }
}

[HarmonyPatch]
internal static class MissionPositionDeliveryPriorityPatch
{
    [HarmonyTargetMethod]
    private static MethodBase Target() => GameRefs.TheaterAndAiRefs.MissionPositionTryGetClosestDistance;

    [HarmonyPrepare]
    private static bool Prepare() => Target() != null;

    [HarmonyPostfix]
    private static void Postfix(
        FactionHQ factionHQ, Transform transform, ref float distance, ref bool __result)
    {
        if (transform == null || WarSpineService.Active == null) return;
        try
        {
            if (WarSpineService.Active.TryGetActiveOffensiveTarget(factionHQ, out float ox, out float oz) &&
                transform.GetComponent<VehicleDepot>() != null)
            {
                distance = FastMath.Distance(new GlobalPosition(ox, 0f, oz), transform.GlobalPosition());
                __result = true;
            }
        }
        catch (Exception e) { PatchGuard.Report("TheaterOps.DeliveryPriority", e); }
    }
}
