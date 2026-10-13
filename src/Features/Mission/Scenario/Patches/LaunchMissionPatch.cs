using System;
using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Scenario.Patches
{
    [HarmonyPatch(typeof(CommandLineArgParser), nameof(CommandLineArgParser.LoadMission))]
    internal static class LaunchMissionPatch
    {
        private const string Scheme = "scenario:";

        internal static Func<string, Mission> Resolve;

        [HarmonyPrefix]
        private static bool Before(string missionName, ref Mission __result)
        {
            if (Resolve == null || missionName == null || !missionName.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                Mission mission = Resolve(missionName.Substring(Scheme.Length));
                if (mission == null) return true;
                __result = mission;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("ScenarioLaunch", e);
                return true;
            }
        }
    }
}
