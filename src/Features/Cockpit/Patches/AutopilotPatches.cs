using System;
using HarmonyLib;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(PilotPlayerState), "FixedUpdateState")]
internal static class AutopilotLandInputPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Pilot pilot)
    {
        return !(ModuleServices.TryGet(out AutopilotLandController land) && land != null &&
            land.isActiveAndEnabled && land.TakeOver(pilot));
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
        if (!ModuleServices.TryGet(out PlayerAutopilot ap) || ap == null || !ap.isActiveAndEnabled) return;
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
        if (!ModuleServices.TryGet(out PlayerAutopilot ap) || ap == null || !ap.isActiveAndEnabled) return;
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
            return !(ModuleServices.TryGet(out AutopilotLandController controller) && controller != null &&
                controller.isActiveAndEnabled && controller.IsEngagedOn(aircraft)) ||
                aircraft.flightAssist != enabled;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Autopilot.SetFlightAssist", e);
            return true;
        }
    }
}
