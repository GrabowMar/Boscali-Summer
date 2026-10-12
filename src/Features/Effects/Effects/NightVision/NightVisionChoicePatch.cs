using HarmonyLib;

namespace BoscaliSummer.Features.Effects.NightVision
{
    [HarmonyPatch(typeof(global::NightVision), "NightVis_OnSwitchCam")]
    internal static class NightVisionChoicePatch
    {
        private static bool Prefix() => false;
    }
}
