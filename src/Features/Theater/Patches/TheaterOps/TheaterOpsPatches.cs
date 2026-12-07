using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.MoveFromDepot))]
internal static class GroundFrontDepotPatch
{
    [HarmonyPostfix]
    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            if (WarRegimentSteerer.Active != null)
                WarRegimentSteerer.Active.Enroll(__instance);
        }
        catch (Exception error) { ModLog.WarnOnce("WarRegimentSteerer.Depot", error); }
    }
}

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
        if (!(unit is GroundVehicle vehicle) || WarRegimentSteerer.Active == null) return;
        try
        {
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
