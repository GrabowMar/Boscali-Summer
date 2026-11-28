using System;
using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Progression.Domain;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression.Patches
{
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class AircraftEngineMapPatch
    {
        private static void Postfix(Aircraft __instance)
        {
            try
            {
                ProgressionManager manager = ProgressionRuntime.Active;
                if (manager == null || !manager.HasTunes || __instance == null) return;
                float limit = PlaneEngineMap.ThrottleCeiling(manager.TuneFor(__instance));
                if (limit >= 1f) return;
                ControlInputs inputs = __instance.GetInputs();
                if (inputs != null && inputs.throttle > limit) inputs.throttle = limit;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Progression.EngineMap", e);
            }
        }
    }
}
