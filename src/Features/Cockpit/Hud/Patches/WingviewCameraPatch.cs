using System;
using BoscaliSummer.Modules.Hud.Presentation;
using BoscaliSummer.Core.Diagnostics;
using HarmonyLib;

namespace BoscaliSummer.Modules.Hud.Patches
{
    [HarmonyPatch(typeof(CameraOrbitState), nameof(CameraOrbitState.UpdateState))]
    internal static class WingviewCameraPatch
    {
        private static void Postfix(CameraOrbitState __instance, CameraStateManager cam,
            ref float ___panView, ref float ___tiltView, float ___viewDistAdjust, float ___lookAtTargetLerp)
        {
            try
            {
                if (cam.currentState != __instance) return;
                HudBoard.Instance?.TickWingview(cam, ref ___panView, ref ___tiltView, ___viewDistAdjust, ___lookAtTargetLerp);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.WingviewCamera", e);
            }
        }
    }
}
