using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.FireAndDestruction.Runtime;

namespace BoscaliSummer.Features.FireAndDestruction.Patches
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
                if (__instance.name.IndexOf("TreeRow", StringComparison.OrdinalIgnoreCase) >= 0) return;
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
