using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [HarmonyPatch(typeof(AIPilotCombatModes), "UseMissiles")]
    internal static class WingShotDisciplinePatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(AIPilotCombatModes), "UseMissiles") != null;

        private static void Prefix(AIPilotCombatModes __instance, bool checkMode)
        {
            if (checkMode) return;
            try
            {
                WingService.HoldLongShot(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Wing.HoldLongShot", e);
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), "FlyToTarget")]
    internal static class WingFlyOffNosePatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(AIPilotCombatModes), "FlyToTarget") != null;

        private static void Postfix(AIPilotCombatModes __instance, bool checkMode)
        {
            if (!checkMode) return;
            try
            {
                WingService.FlyOffNose(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Wing.FlyOffNose", e);
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotCombatModes), "RunEvadeMode")]
    internal static class WingLastDitchPatch
    {
        private static bool Prepare() => AccessTools.Method(typeof(AIPilotCombatModes), "RunEvadeMode") != null;

        private static void Postfix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
        {
            try
            {
                WingService.LastDitch(__instance, ref evadeDestination);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Wing.LastDitch", e);
            }
        }
    }
}
