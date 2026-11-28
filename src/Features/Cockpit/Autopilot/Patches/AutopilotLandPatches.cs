using BoscaliSummer.Modules.Autopilot.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Modules.Autopilot.Patches
{
    [HarmonyPatch(typeof(PilotPlayerState), "FixedUpdateState")]
    internal static class AutopilotLandInputPatch
    {
        private static bool Prefix(Pilot pilot) =>
            AutopilotLandController.Instance?.TakeOver(pilot) != true;
    }
}
