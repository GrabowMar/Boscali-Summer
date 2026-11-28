using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.CockpitControls.Runtime;

namespace BoscaliSummer.Features.CockpitControls.Patches
{
    [HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.NextCountermeasure))]
    internal static class ChaffNextPatch
    {
        private static bool Prefix(CountermeasureManager __instance)
        {
            try
            {
                ChaffDispenser chaff = ChaffDispenser.Instance;
                return chaff == null || !chaff.TakeNext(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Autopilot.ChaffNext", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.Countermeasures))]
    internal static class ChaffTriggerPatch
    {
        private static bool Prefix(Aircraft __instance, bool active)
        {
            try
            {
                ChaffDispenser chaff = ChaffDispenser.Instance;
                return chaff == null || !chaff.TakeTrigger(__instance, active);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Autopilot.ChaffTrigger", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(IRFlare), nameof(IRFlare.LaunchFlare))]
    internal static class FlareLookPatch
    {
        private static readonly AccessTools.FieldRef<IRFlare, UnityEngine.ParticleSystem> Core =
            AccessTools.FieldRefAccess<IRFlare, UnityEngine.ParticleSystem>("flareParticles");

        private static void Postfix(IRFlare __instance)
        {
            try { ChaffVisuals.BrightenFlare(Core(__instance)); }
            catch (Exception e) { PatchGuard.Report("Autopilot.FlareLook", e); }
        }
    }

    [HarmonyPatch(typeof(CountermeasureManager), nameof(CountermeasureManager.GetActiveCountermeasure))]
    internal static class ChaffActivePatch
    {
        private static void Postfix(CountermeasureManager __instance, ref Countermeasure __result)
        {
            ChaffDispenser dispenser = ChaffDispenser.Instance;
            Countermeasure chaff = dispenser != null ? dispenser.SelectedFor(__instance) : null;
            if (chaff != null) __result = chaff;
        }
    }
}
