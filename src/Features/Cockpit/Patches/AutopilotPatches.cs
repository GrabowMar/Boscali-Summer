using System;
using HarmonyLib;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(PilotPlayerState), "FixedUpdateState")]
internal static class AutopilotLandInputPatch
{
    [HarmonyPrefix]
    private static bool Prefix(PilotPlayerState __instance, Pilot pilot)
    {
        AutopilotLandController land = AutopilotLandController.Active;
        if (!(land != null && land.TakeOver(pilot))) return true;
        // The skipped step also runs the G model: without it a grey-out stays frozen until the autoland ends.
        if (pilot.category == Pilot.Category.Living && __instance.gloc != null) __instance.gloc.SimulateGLOC(pilot.gForce);
        return false;
    }
}

/// <summary>
/// Lets autopilot holds act right after the player's stick and throttle are read, and stops the throttle lever overwriting
/// autoland's throttle and brake each frame.
/// </summary>
[HarmonyPatch(typeof(PilotPlayerState))]
internal static class PlayerAutopilotPatches
{
    // Autoland skips only the fixed step; the per-frame pass would still write the lever over its throttle and brake.
    [HarmonyPatch("UpdateState")]
    [HarmonyPrefix]
    private static void LeverPrefix(Pilot pilot, out (ControlInputs inputs, float throttle, float brake) __state)
    {
        __state = default;
        AutopilotLandController land = AutopilotLandController.Active;
        if (land == null || pilot == null || !land.IsEngagedOn(pilot.aircraft)) return;
        ControlInputs inputs = pilot.aircraft.GetInputs();
        __state = (inputs, inputs.throttle, inputs.brake);
    }

    [HarmonyPatch("UpdateState")]
    [HarmonyPostfix]
    private static void LeverPostfix((ControlInputs inputs, float throttle, float brake) __state)
    {
        if (__state.inputs == null) return;
        __state.inputs.throttle = __state.throttle;
        __state.inputs.brake = __state.brake;
    }

    [HarmonyPatch("PlayerAxisControls")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.High)]
    private static void AxisPostfix(PilotPlayerState __instance)
    {
        PlayerAutopilot ap = PlayerAutopilot.Active;
        if (ap == null || !ap.isActiveAndEnabled) return;
        try
        {
            ap.AfterAxisControls(__instance);
        }
        catch (Exception e)
        {
            ap.Fault(e);
        }
    }

    [HarmonyPatch("PlayerThrottleAxis1Controls")]
    [HarmonyPostfix]
    private static void ThrottlePostfix(PilotPlayerState __instance)
    {
        PlayerAutopilot ap = PlayerAutopilot.Active;
        if (ap == null || !ap.isActiveAndEnabled) return;
        try
        {
            ap.AfterThrottle(__instance);
        }
        catch (Exception e)
        {
            ap.Fault(e);
        }
    }
}

[HarmonyPatch(typeof(ControlsFilter), nameof(ControlsFilter.SetFlightAssist))]
internal static class FlightAssistReportPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Aircraft aircraft, bool enabled, ref Aircraft ___aircraft)
    {
        try
        {
            ___aircraft = aircraft;
            AutopilotLandController controller = AutopilotLandController.Active;
            return !(controller != null && controller.IsEngagedOn(aircraft)) ||
                aircraft.flightAssist != enabled;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.SetFlightAssist", e);
            return true;
        }
    }
}
