using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Runtime;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Support.Patches
{
    [HarmonyPatch]
    internal static class SpaceHeliFobClientPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Airbase), "OnStartClientOnly");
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
}
