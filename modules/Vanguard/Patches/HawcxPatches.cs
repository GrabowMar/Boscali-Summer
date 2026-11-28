using HarmonyLib;
using BoscaliSummer.Modules.Vanguard.Runtime;

namespace BoscaliSummer.Modules.Vanguard.Patches
{
    [HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
    internal static class HawcxGlowPatch
    {
        private static bool Prefix(Unit target) =>
            VanguardFlight.HawcxGlowing.Count == 0 || !(target is Missile m) || !VanguardFlight.HawcxGlowing.Contains(m);
    }
}
