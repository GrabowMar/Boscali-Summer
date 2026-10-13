using HarmonyLib;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Scenario.Patches
{
    [HarmonyPatch(typeof(MissionRunner), "RemoveActiveObjective")]
    internal static class StopObjectivePatch
    {
        [HarmonyPrefix]
        private static bool Before(MissionRunner __instance, Objective obj)
        {
            try
            {
                if (obj == null || obj.FactionHQ == null || __instance.activeByFaction.ContainsKey(obj.FactionHQ)) return true;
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
