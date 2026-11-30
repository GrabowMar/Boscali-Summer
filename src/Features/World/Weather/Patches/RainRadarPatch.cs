using HarmonyLib;
using BoscaliSummer.Features.Weather.Runtime;

namespace BoscaliSummer.Features.Weather.Patches
{
    // Rain between a radar and its target weakens the return. The game's signal falls as range / distance, so a longer distance is a shorter range.
    [HarmonyPatch(typeof(Radar), nameof(Radar.CanSeeRadarReturn))]
    internal static class RainRadarPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Radar __instance, IRadarReturn radarReturn, ref float dist)
        {
            WeatherManager weather = WeatherManager.Live;
            if (weather == null || !(radarReturn is Unit target) || target == null) return;
            dist /= weather.RadarRange(__instance.transform.GlobalPosition(), target.GlobalPosition());
        }
    }
}
