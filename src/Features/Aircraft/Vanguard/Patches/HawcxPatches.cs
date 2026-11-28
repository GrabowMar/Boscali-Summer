using HarmonyLib;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class HawcxGlowPatch
    {
        private static bool Prefix(Unit target) =>
            VanguardFlight.HawcxGlowing.Count == 0 || !(target is Missile m) || !VanguardFlight.HawcxGlowing.Contains(m);
    }
}
