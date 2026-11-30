using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Weather.Runtime;

namespace BoscaliSummer.Features.Weather.Patches
{
    [HarmonyPatch(typeof(IRSeeker), "IRLockCheck")]
    internal static class CloudSeekerPatch
    {
        internal const float BreakChancePerCheck = 0.12f;

        [HarmonyPostfix]
        private static void Postfix(IRSeeker __instance, Missile ___missile, Unit ___targetUnit, ref bool __result)
        {
            if (!__result || ___missile == null || !___missile.IsServer || !___missile.LocalSim ||
                !(___targetUnit is Aircraft aircraft) || aircraft.disabled) return;
            WeatherManager weather = WeatherManager.Live;
            if (weather == null || !weather.CloudBetween(___missile.GlobalPosition(), aircraft.GlobalPosition()) ||
                Random.value >= BreakChancePerCheck) return;
            __instance.LoseLock();
            __result = false;
        }
    }
}
