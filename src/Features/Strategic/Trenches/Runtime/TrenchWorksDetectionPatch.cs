using System;
using HarmonyLib;
using NuclearOption.Jobs;

namespace BoscaliSummer.Modules.Trenches.Runtime
{
    [HarmonyPatch(typeof(DetectorManager), nameof(DetectorManager.RequestLoSCheck))]
    internal static class TrenchWorksDetectionPatch
    {
        private static bool Prefix(Unit target) =>
            !(target is Scenery scenery && scenery.UniqueName != null &&
              scenery.UniqueName.StartsWith(TrenchWorks.Prefix, StringComparison.Ordinal));
    }
}
