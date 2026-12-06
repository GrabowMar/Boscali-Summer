using System.Collections.Generic;
using System.Reflection;
using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Visuals;
using BoscaliSummer.Features.Support.Runtime;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Support.Patches;

[HarmonyPatch]
internal static class LaunchPadArtPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        try { LaunchPadArt.Attach(__instance); }
        catch (Exception e) { PatchGuard.Report("Support.LaunchPadArt", e); }
    }
}

[HarmonyPatch]
internal static class SpaceHeliFobClientPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AirbaseOnStartClientOnly;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Airbase __instance, out (List<SavedAirbase> List, SavedAirbase Data) __state)
    {
        __state = default;
        try
        {
            if (__instance.IsServer || MissionManager.CurrentMission == null) return;
            SavedAirbase data = SpaceHeliFob.ClientData(__instance.NetworknetworkUniqueName);
            if (data == null) return;
            var airbases = MissionManager.CurrentMission.airbases;
            // Native setup only needs the entry during OnStartClientOnly.
            airbases.Add(data);
            __state = (airbases, data);
        }
        catch (Exception e) { PatchGuard.Report("Support.SpaceHeliFobClient", e); }
    }

    private static void Finalizer((List<SavedAirbase> List, SavedAirbase Data) __state)
    {
        if (__state.Data != null) __state.List.Remove(__state.Data);
    }
}
