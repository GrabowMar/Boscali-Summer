using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// Hooks ControlsFilter.FlyByWire.Filter for the local player's AOA-equipped aircraft to enforce
// carefree AoA protection, momentary/latched FCS Paddle Override post-stall authority, and smooth
// auto-recovery on release while leaving AI and stock aircraft completely untouched.
[HarmonyPatch]
internal static class AoaFlyByWirePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFlyByWireFilter;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(
        ControlsFilter.FlyByWire __instance,
        Aircraft aircraft,
        ControlInputs inputs,
        Vector3 localAngularVelocity,
        ref bool stabilityAssist,
        out AoaLimiterController.FbwPatchState __state)
    {
        __state = default;
        try
        {
            AoaLimiterController controller = AoaLimiterController.Live;
            if (controller == null) return;
            controller.OnFlyByWirePrefix(__instance, aircraft, inputs, localAngularVelocity, ref stabilityAssist, out __state);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("AoaLimiter.FbwPrefix", ex);
        }
    }

    private static void Postfix(ControlsFilter.FlyByWire __instance, AoaLimiterController.FbwPatchState __state)
    {
        if (!__state.Active || __instance == null) return;
        try
        {
            __instance.alphaLimiter = __state.RestoreAlphaLimiter;
            __instance.alphaLimiterStrength = __state.RestoreAlphaStrength;
            __instance.maxPitchAngularVel = __state.RestoreMaxPitchVel;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("AoaLimiter.FbwPostfix", ex);
        }
    }
}
