using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches;

[HarmonyPatch]
internal static class SofGroundUnitDisabledPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.GroundVehicleUnitDisabled;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(GroundVehicle __instance)
    {
        if (!GameAccess.IsServer() || __instance == null) return;
        try
        {
            SofOpsHandler.NotifyTrackedUnitDisabled(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.SofGroundDisabled", e);
        }
    }
}

[HarmonyPatch]
internal static class SofAircraftDisabledPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftUnitDisabled;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Aircraft __instance)
    {
        if (!GameAccess.IsServer() || __instance == null) return;
        try
        {
            SofOpsHandler.NotifyTrackedUnitDisabled(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.SofAircraftDisabled", e);
        }
    }
}

[HarmonyPatch]
internal static class SofHeliWaypointPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.MissionPositionTryGetClosestPosition;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Unit unit, out GlobalPosition destination, ref bool __result)
    {
        destination = default;
        if (!GameAccess.IsServer() || !SofOpsHandler.HasActiveHeliWaypoints || unit == null) return true;
        try
        {
            if (SofOpsHandler.TryGetHeliWaypoint(unit, out GlobalPosition wp))
            {
                destination = wp;
                __result = true;
                return false;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Support.SofHeliWaypoint", e);
        }
        return true;
    }
}
