using System;
using System.Reflection;
using HarmonyLib;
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
