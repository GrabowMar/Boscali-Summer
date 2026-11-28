using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Fire
{
    [HarmonyPatch]
    internal static class HostBuildingDestructPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "Destruct");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MapBuilding __instance)
        {
            try
            {
                if (__instance == null || RuinLedger.Instance == null || !GameAccess.IsServer()) return;
                BuildingFootprint.Measure(__instance, null, out GlobalPosition ruin, out Vector2 halfExtents, out _);
                RuinLedger.Instance.Record(ruin, halfExtents, false);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.HostBuildingDestruct", e);
            }
        }
    }
}
