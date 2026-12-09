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
