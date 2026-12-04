using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Maps.Runtime;

namespace BoscaliSummer.Features.Maps.Patches
{
    // AIPilotTaxiState.EjectCheck (every 5 s) abandons a taxiing aircraft the moment its wings are banked past 2.87°. It is
    // meant for an aircraft tipped over on the ground, but our baked airfields have small steps (hangar sills, apron and
    // terrain seams) that roll a taxiing aircraft 3-5° for under a second, and the AI then gives up on a healthy plane.
    // On our maps it bails only when the bank is past 5.7° on two checks in a row; vanilla maps keep the game's check.
    [HarmonyPatch]
    internal static class MapTaxiTiltPatch
    {
        private const float TippedDot = 0.1f; // |dot(right, up)| = sin(bank): 5.7°

        private static readonly ConditionalWeakTable<AIPilotTaxiState, StrongBox<int>> Strikes = new ConditionalWeakTable<AIPilotTaxiState, StrongBox<int>>();

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AIPilotTaxiState), "EjectCheck");
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(AIPilotTaxiState __instance)
        {
            try
            {
                if (MapCatalog.Loaded() == null) return true;
                Aircraft aircraft = __instance.aircraft;
                if (aircraft == null || aircraft.cockpit == null || aircraft.cockpit.xform == null) return true;
                StrongBox<int> strikes = Strikes.GetValue(__instance, _ => new StrongBox<int>());
                bool tipped = Mathf.Abs(Vector3.Dot(aircraft.cockpit.xform.right, Vector3.up)) > TippedDot;
                strikes.Value = tipped ? strikes.Value + 1 : 0;
                if (strikes.Value >= 2) __instance.disembarking = true;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Maps.TaxiTilt", e);
                return true;
            }
        }
    }

    [HarmonyPatch]
    internal static class MapTaxiRunwayExitPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AIPilotTaxiState), "SearchForAirbase");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(AIPilotTaxiState __instance)
        {
            try
            {
                Airbase airbase = __instance.airbase;
                Transform exit = __instance.exitTaxiPoint;
                if (airbase == null || exit == null || __instance.pathfinder == null || MapCatalog.Loaded() == null) return;
                Transform pad = airbase.transform.parent;
                if (pad == null || !pad.name.StartsWith("strip_", StringComparison.Ordinal)) return;
                // The initial rollout is along the runway to the selected exit. The game switches to taxi-network
                // routing there. Its call with a null network clears the path without setting a direct waypoint.
                __instance.pathfinder.Shortcut(exit.GlobalPosition());
            }
            catch (Exception e) { PatchGuard.Report("Maps.TaxiRunwayExit", e); }
        }
    }
}
