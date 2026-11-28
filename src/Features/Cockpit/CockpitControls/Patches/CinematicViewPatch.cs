using System;
using BepInEx.Configuration;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.CockpitControls.Patches
{
    [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SwitchState))]
    internal static class CinematicViewPatch
    {
        internal static ConfigEntry<bool> Setting;

        private static bool Prefix(CameraStateManager __instance, ref CameraBaseState state)
        {
            try
            {
                if (Setting == null || Setting.Value || state != __instance.TVState || __instance.currentState != __instance.orbitState) return true;
                if (__instance.followingUnit == null || __instance.followingUnit.cockpitViewPoint == null) return false;
                state = __instance.cockpitState;
                return true;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Autopilot.CinematicView", e);
                return true;
            }
        }
    }
}
