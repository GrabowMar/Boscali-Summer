using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Buildings;

[HarmonyPatch]
internal static class BuildingDestructPatch
{
    private static readonly MethodInfo SpawnRubble = AccessTools.Method(typeof(MapBuilding), "SpawnDestroyedPrefab");

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "Destruct");
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(MapBuilding __instance, out BuildingDamageService.DestructState __state)
    {
        __state = default;
        try
        {
            if (__instance == null) return;
            bool early = Time.timeSinceLevelLoad <= 10f;
            bool replay = early || (ReplayScope.Hooked && ReplayScope.Depth > 0);
            if (early && __instance.destroyedPrefab != null && SpawnRubble != null) SpawnRubble.Invoke(__instance, null);
            if (BuildingDamageService.Active != null) __state = BuildingDamageService.Active.BeforeDestruct(__instance, !replay);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Effects.BuildingDestruct", e);
        }
    }

    private static void Postfix(BuildingDamageService.DestructState __state)
    {
        try
        {
            if (__state.Valid && BuildingDamageService.Active != null) BuildingDamageService.Active.AfterDestruct(__state);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Effects.BuildingDestruct", e);
        }
    }

    [HarmonyPatch]
    internal static class ReplayScope
    {
        internal static int Depth;
        internal static bool Hooked;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuildingSet), "OnStartClient");

        private static bool Prepare()
        {
            Hooked = TargetMethod() != null;
            return Hooked;
        }

        private static void Prefix() => Depth++;

        private static Exception Finalizer(Exception __exception)
        {
            if (Depth > 0) Depth--;
            return __exception;
        }
    }
}

[HarmonyPatch]
internal static class BuildingHitPatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "TakeShockwave");
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(MapBuilding __instance, Vector3 origin, float blastEffectScale, float blastPower)
    {
        try
        {
            if (BuildingDamageService.Active != null) BuildingDamageService.Active.Shockwave(__instance, origin, blastEffectScale, blastPower);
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
            if (__instance == null || BuildingDamageService.Active == null) return;
            if (!(__instance.parentUnit is Building building) || building.disabled) return;
            float total = netPierceDamage + netBlastDamage + netFireDamage + netImpactDamage;
            if (total <= 0.1f) return;
            Vector3 hitPos = __instance.xform != null ? __instance.xform.position : building.transform.position;
            BuildingDamageService.Active.BuildingUnitHit(building, hitPos, total);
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
            if (__instance == null || BuildingDamageService.Active == null) return;
            if (!oldState && newState) BuildingDamageService.Active.BuildingUnitDestroyed(__instance);
            else if (oldState && !newState) BuildingDamageService.Active.BuildingUnitRepaired(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Effects.UnitBuildingDestruct", e);
        }
    }
}

[HarmonyPatch]
internal static class BulletHitMarkPatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(BulletSim.Bullet), "TrajectoryTrace");
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(bool ___impacted, out bool __state) => __state = ___impacted;

    private static void Postfix(bool __state, bool ___impacted, GlobalPosition ___position, WeaponInfo info)
    {
        try
        {
            if (!__state && ___impacted && info != null && BuildingDamageService.Active != null)
            {
                if (info.blastDamage >= 5f || info.pierceDamage >= 60f)
                    BuildingDamageService.Active.ShellImpact(___position, info.blastDamage, info.pierceDamage);
                else
                    BuildingDamageService.Active.Gun(___position);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.BulletHitMark", e);
        }
    }
}

[HarmonyPatch]
internal static class MissileScorchPatch
{
    private static MethodBase TargetMethod() =>
        NativeRpc.Find(typeof(Missile), "UserCode_RpcDetonate_");

    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Missile __instance, Unit relativeUnit, Vector3 pos, bool armed, float ___blastYield)
    {
        if (!armed || ___blastYield <= 200f || BuildingDamageService.Active == null) return;
        if (__instance != null && __instance.UniqueName != null &&
            __instance.UniqueName.StartsWith("BoscaliSummer:Support:", StringComparison.Ordinal)) return;

        try
        {
            Vector3 world;
            if (relativeUnit != null) world = relativeUnit.transform.TransformPoint(pos);
            else if (Datum.origin != null) world = pos + Datum.origin.position;
            else return;
            BuildingDamageService.Active.Blast(world.ToGlobalPosition(), ___blastYield);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.MissileScorch", e);
        }
    }
}
