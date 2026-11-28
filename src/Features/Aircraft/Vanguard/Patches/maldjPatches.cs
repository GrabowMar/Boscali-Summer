using HarmonyLib;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(Radar), nameof(Radar.CanSeeRadarReturn))]
    internal static class MaldjShadowPatch
    {
        private static bool Prefix(Radar __instance, IRadarReturn radarReturn, float dist, ref bool __result)
        {
            if (MaldjField.Jammers.Count == 0 || !(radarReturn is Aircraft aircraft) || !MaldjField.Hides(__instance, aircraft, dist)) return true;
            __result = false;
            return false;
        }
    }
}
