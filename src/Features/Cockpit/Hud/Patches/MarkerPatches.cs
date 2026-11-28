using HarmonyLib;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Hud.Patches
{
    [HarmonyPatch(typeof(CombatHUD), "UpdateMarkers")]
    internal static class MarkerUpdatePatch
    {
        private static void Prefix() => HudLayer.InNativeMarkers = true;

        private static void Finalizer() => HudLayer.InNativeMarkers = false;
    }

    [HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdatePosition))]
    internal static class MarkerPositionPatch
    {
        private static bool Prefix() => !ThirdPersonHudCenter.OwnsMarkers;
    }

    [HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.JammingDistortion))]
    internal static class MarkerJammingPatch
    {
        private static bool Prefix() => !ThirdPersonHudCenter.OwnsMarkers;
    }

    [HarmonyPatch(typeof(HUDUnitMarker), "UpdateColor")]
    internal static class MarkerColorPatch
    {
        [HarmonyPriority(Priority.Last)]
        [HarmonyAfter("com.marci.boscalisummer.module.wing")]
        private static void Postfix(HUDUnitMarker __instance) => MarkerInk.Capture(__instance);
    }
}
