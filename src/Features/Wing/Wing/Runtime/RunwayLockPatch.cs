using HarmonyLib;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.IsAvailableForTakeoff))]
    internal static class RunwayLockPatch
    {
        private static void Postfix(Airbase.Runway __instance, Aircraft querier, ref bool __result)
        {
            if (__result && FieldRegistry.LockedAgainst(__instance, querier)) __result = false;
        }
    }
}
