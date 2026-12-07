using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Jobs;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.Trenches;
using BoscaliSummer.Features.Theater.Visuals.Trenches;

namespace BoscaliSummer.Features.Theater.Patches.Trenches;

[HarmonyPatch]
internal static class TrenchNestClientPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        if (MissionProfile.AllowsModule("trenches")) TrenchNestVisual.Strip(__instance);
    }
}

[HarmonyPatch]
internal static class TrenchNestServerPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartServer;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        if (MissionProfile.AllowsModule("trenches")) TrenchNestVisual.Strip(__instance);
    }
}

[HarmonyPatch(typeof(DetectorManager), nameof(DetectorManager.RequestLoSCheck))]
internal static class TrenchWorksDetectionPatch
{
    private static bool Prefix(Unit target) =>
        !(MissionProfile.AllowsModule("trenches") &&
          target is Scenery scenery && scenery.UniqueName != null &&
          scenery.UniqueName.StartsWith(TrenchWorks.Prefix, StringComparison.Ordinal));
}
