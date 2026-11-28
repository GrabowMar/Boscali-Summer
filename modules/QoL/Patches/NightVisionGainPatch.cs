using BoscaliSummer.Core.Game;
using HarmonyLib;

namespace BoscaliSummer.Modules.QoL.Patches
{
    [HarmonyPatch(typeof(NightVision), "UpdateGain")]
    internal static class NightVisionGainPatch
    {
        private static bool Prefix() => !NightVisionLink.OwnsGain;
    }
}
