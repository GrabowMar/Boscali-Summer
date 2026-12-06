using System;
using HarmonyLib;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Autopilot;

[HarmonyPatch(typeof(PilotPlayerState), "FixedUpdateState")]
internal static class AutopilotLandInputPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Pilot pilot)
    {
        AutopilotLandController land = AutopilotLandController.Instance;
        return land == null || !land.TakeOver(pilot);
    }
}

[HarmonyPatch(typeof(PilotPlayerState))]
internal static class PlayerAutopilotPatches
{
    [HarmonyPatch("PlayerAxisControls")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.High)]
    private static void AxisPostfix(PilotPlayerState __instance)
    {
        PlayerAutopilot ap = PlayerAutopilot.Instance;
        if (ap == null) return;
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
        PlayerAutopilot ap = PlayerAutopilot.Instance;
        if (ap == null) return;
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
            AutopilotLandController controller = AutopilotLandController.Instance;
            return controller == null || !controller.IsEngagedOn(aircraft) ||
                aircraft.flightAssist != enabled;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.SetFlightAssist", e);
            return true;
        }
    }
}
