using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Patches;

/// <summary>
/// Hides the stock sandbag ring of a gun position in a trench, including its colliders, when the building starts on a
/// client; its twin does the same on the host.
/// </summary>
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
