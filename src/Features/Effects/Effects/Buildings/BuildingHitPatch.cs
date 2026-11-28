using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Modules.Effects.Buildings
{
    [HarmonyPatch]
    internal static class BuildingHitPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeShockwave");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(MapBuilding __instance, Vector3 origin, float blastPower)
        {
            try
            {
                BuildingHitLedger.Instance?.SubmitShockwave(__instance, origin, blastPower);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.BuildingHit", e);
            }
        }
    }
}
