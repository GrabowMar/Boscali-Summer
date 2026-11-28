using HarmonyLib;
using BoscaliSummer.Features.CockpitControls.Runtime;

namespace BoscaliSummer.Features.CockpitControls.Patches
{
    [HarmonyPatch(typeof(RadialMenuMain))]
    internal static class RadialMenuLifecyclePatches
    {
        [HarmonyPatch("Update")]
        [HarmonyPrefix]
        private static bool Update_Prefix()
        {
            if (Presentation.AceRadialMenuUi.IsOpenNow) return false;
            Rewired.Player pad = Presentation.AceRadialMenuUi.OwnsRadialButton ? GameManager.playerInput : null;
            return pad == null || !pad.GetButton(AceRadialInputSource.PadPress);
        }
    }

    [HarmonyPatch(typeof(ExtraUiInput), "Update")]
    internal static class MenuCancelSwallowPatch
    {
        private static bool swallow;

        public static void Swallow() => swallow = true;

        [HarmonyPrefix]
        private static bool Prefix()
        {
            Rewired.Player p = GameManager.playerInput;
            if (p == null) return true;
            bool held = p.GetButton(AceRadialInputSource.PadCancel), up = p.GetButtonUp(AceRadialInputSource.PadCancel);
            if (Presentation.AceRadialMenuUi.IsOpenNow && held) swallow = true;
            if (!held && !up) swallow = false;
            return !(swallow && (held || up));
        }
    }
}
