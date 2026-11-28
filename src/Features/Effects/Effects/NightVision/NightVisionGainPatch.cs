using HarmonyLib;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Effects.NightVision
{
    [HarmonyPatch(typeof(global::NightVision), "UpdateGain")]
    internal static class NightVisionGainPatch
    {
        private static bool Prefix() => !NightVisionLink.OwnsGain;
    }
}
