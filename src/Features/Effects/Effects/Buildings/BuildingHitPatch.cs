using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Effects.Buildings
{
    [HarmonyPatch]
    internal static class BuildingHitPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeShockwave");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(MapBuilding __instance, Vector3 origin, float blastEffectScale, float blastPower)
        {
            try
            {
                if (BuildingDamage.Active != null) BuildingDamage.Active.Shockwave(__instance, origin, blastEffectScale, blastPower);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Fire.BuildingHit", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class UnitBuildingHitPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(UnitPart), "ApplyDamage");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(UnitPart __instance, float netPierceDamage, float netBlastDamage, float netFireDamage, float netImpactDamage)
        {
            try
            {
                if (__instance == null || BuildingDamage.Active == null) return;
                if (!(__instance.parentUnit is Building building) || building.disabled) return;
                float total = netPierceDamage + netBlastDamage + netFireDamage + netImpactDamage;
                if (total <= 0.1f) return;
                Vector3 hitPos = __instance.xform != null ? __instance.xform.position : building.transform.position;
                BuildingDamage.Active.BuildingUnitHit(building, hitPos, total);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Effects.UnitBuildingHit", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class UnitBuildingDestructPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Building), "UnitDisabled");
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Building __instance, bool oldState, bool newState)
        {
            try
            {
                if (__instance == null || BuildingDamage.Active == null) return;
                if (!oldState && newState) BuildingDamage.Active.BuildingUnitDestroyed(__instance);
                else if (oldState && !newState) BuildingDamage.Active.BuildingUnitRepaired(__instance);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Effects.UnitBuildingDestruct", e);
            }
        }
    }
}
