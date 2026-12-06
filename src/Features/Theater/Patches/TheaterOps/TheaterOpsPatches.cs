using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.MoveFromDepot))]
internal static class GroundFrontDepotPatch
{
    [HarmonyPostfix]
    private static void Postfix(GroundVehicle __instance)
    {
        try { if (GroundFrontService.Active != null) GroundFrontService.Active.Enroll(__instance, true); }
        catch (Exception error) { GroundFrontService.LogFault("depot enrolment", error); }
    }
}

internal static class MissionPositionPriorityQuery
{
    internal static bool TryGetDirective(
        TheaterPriorityService service, FactionHQ hq, out PriorityDirective directive)
    {
        directive = default;
        return service != null && hq != null && hq.faction != null &&
               service.TryGetDirective(hq.faction.factionName, out directive);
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
        if (!(unit is GroundVehicle vehicle)) return;
        if (!(GroundFrontService.Active is { } front)) return;

        try
        {
            if (!front.TryGetDestination(vehicle, out GlobalPosition frontDestination)) return;
            destination = frontDestination;
            __result = true;
        }
        catch (Exception error) { GroundFrontService.LogFault("destination query", error); }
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
        TheaterPriorityService service = TheaterPriorityService.Active;
        if (transform == null ||
            !MissionPositionPriorityQuery.TryGetDirective(service, factionHQ, out PriorityDirective directive))
            return;

        if (transform.GetComponent<VehicleDepot>() == null) return;

        distance = FastMath.Distance(
            new GlobalPosition(directive.X, directive.Y, directive.Z), transform.GlobalPosition());
        __result = true;
    }
}
