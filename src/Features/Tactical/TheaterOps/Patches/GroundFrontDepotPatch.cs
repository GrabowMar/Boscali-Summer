using System;
using HarmonyLib;
using BoscaliSummer.Features.TheaterOps.Runtime;

namespace BoscaliSummer.Features.TheaterOps.Patches
{
    [HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.MoveFromDepot))]
    internal static class GroundFrontDepotPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GroundVehicle __instance)
        {
            try { if (GroundFrontService.Active != null) GroundFrontService.Active.Enroll(__instance, true); }
            catch (Exception error) { GroundFrontService.LogFault("depot enrolment", error); }
        }
    }
}
