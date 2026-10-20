using System;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Spooktober.Runtime;

namespace BoscaliSummer.Features.Spooktober.Patches
{
    [HarmonyPatch(typeof(UnitMapIcon), "GetColor")]
    internal static class HellMapColourPatch
    {
        private static void Postfix(UnitMapIcon __instance, ref Color __result, bool ___isSelected)
        {
            try
            {
                if (HellArmy.IsHell(__instance.unit))
                    __result = ___isSelected ? HellArmy.MapInkSelected : HellArmy.MapInk;
            }
            catch (Exception e) { PatchGuard.Report("Spooktober.HellMapColour", e); }
        }
    }

    [HarmonyPatch(typeof(AirbaseMapIcon), "GetColor")]
    internal static class HellAirbaseMapColourPatch
    {
        private static void Postfix(AirbaseMapIcon __instance, ref Color __result, bool ___isSelected)
        {
            try
            {
                if (__instance.airbase != null && HellSide.Side.Owns(__instance.airbase.CurrentHQ))
                    __result = ___isSelected ? HellArmy.MapInkSelected : HellArmy.MapInk;
            }
            catch (Exception e) { PatchGuard.Report("Spooktober.HellAirbaseMapColour", e); }
        }
    }
}
