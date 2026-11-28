using BoscaliSummer.Modules.Comms.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Modules.Comms.Patches
{
    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    internal static class CommsMapControlsPatch
    {
        private static bool Prefix() => !CommsInput.HoldMapPan();
    }
}
