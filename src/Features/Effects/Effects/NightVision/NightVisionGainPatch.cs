using BoscaliSummer.Core.Game;
using HarmonyLib;

namespace BoscaliSummer.Modules.Effects.NightVision
{
    [HarmonyPatch(typeof(global::NightVision), "UpdateGain")]
    internal static class NightVisionGainPatch
    {
        private static bool Prefix() => !NightVisionLink.OwnsGain;
    }
}
