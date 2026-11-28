using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Scenario.Patches
{
    [HarmonyPatch(typeof(MissionRunner), "RemoveActiveObjective")]
    internal static class StopObjectivePatch
    {
        private static readonly AccessTools.FieldRef<MissionRunner, Dictionary<FactionHQ, List<Objective>>> ByFaction =
            AccessTools.FieldRefAccess<MissionRunner, Dictionary<FactionHQ, List<Objective>>>("activeByFaction");

        [HarmonyPrefix]
        private static bool Before(MissionRunner __instance, Objective obj)
        {
            try
            {
                if (obj == null || obj.FactionHQ == null || ByFaction(__instance).ContainsKey(obj.FactionHQ)) return true;
                __instance.ActiveObjectives.Remove(obj);
                return false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Report("StopObjective", e);
                return true;
            }
        }
    }
}
