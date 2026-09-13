using HarmonyLib;
using BoscaliSummer.Features.Autopilot.Runtime;

namespace BoscaliSummer.Features.Autopilot.Patches
{
    [HarmonyPatch(typeof(PilotPlayerState), "FixedUpdateState")]
    internal static class AutopilotLandInputPatch
    {
        private static bool Prefix(Pilot pilot)
        {
            AutopilotLandController land = AutopilotLandController.Instance;
            return land == null || !land.TakeOver(pilot);
        }
    }
}
