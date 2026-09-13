using System;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Autopilot.Runtime;

namespace BoscaliSummer.Features.Autopilot.Patches
{
    [HarmonyPatch(typeof(ControlsFilter), nameof(ControlsFilter.SetFlightAssist))]
    internal static class FlightAssistReportPatch
    {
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
}
