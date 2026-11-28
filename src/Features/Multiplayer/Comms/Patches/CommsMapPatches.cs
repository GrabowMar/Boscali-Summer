using HarmonyLib;
using BoscaliSummer.Features.Comms.Runtime;

namespace BoscaliSummer.Features.Comms.Patches
{
    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    internal static class CommsMapControlsPatch
    {
        private static bool Prefix() => !CommsInput.HoldMapPan();
    }
}
