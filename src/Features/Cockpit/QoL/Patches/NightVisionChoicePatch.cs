using HarmonyLib;

namespace BoscaliSummer.Modules.QoL.Patches
{
    [HarmonyPatch(typeof(NightVision), "NightVis_OnSwitchCam")]
    internal static class NightVisionChoicePatch
    {
        private static bool Prefix() => false;
    }
}
