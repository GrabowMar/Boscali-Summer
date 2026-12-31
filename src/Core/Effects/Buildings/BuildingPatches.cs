using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// Hooks the destruction of a map building to start its collapse, rubble and scar, and shows only the finished ruin when
/// the game replays old destruction at mission load or join.
/// </summary>
[HarmonyPatch]
internal static class BuildingDestructPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingDestruct;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(MapBuilding __instance, out BuildingDamageService.DestructState __state)
    {
        __state = default;
        try
        {
            if (__instance == null) return;
            bool early = Time.timeSinceLevelLoad <= 10f;
            bool replay = early || (ReplayScope.Hooked && ReplayScope.Depth > 0);
            if (early && __instance.destroyedPrefab != null)
                GameRefs.NativeCore.MapBuildingSpawnDestroyedPrefabFn?.Invoke(__instance);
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

        private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingSetOnStartClient;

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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingTakeShockwave;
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartApplyDamage;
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingUnitDisabled;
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletTrajectoryTrace;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(bool ___impacted, out bool __state)
    {
        if (BuildingDamageService.Active == null) { __state = true; return; }
        __state = ___impacted;
    }

    private static void Postfix(bool __state, bool ___impacted, GlobalPosition ___position, WeaponInfo info, Unit owner)
    {
        if (__state || !___impacted || info == null) return;
        BuildingDamageService active = BuildingDamageService.Active;
        if (active == null) return;
        try
        {
            if (info.blastDamage >= 5f || info.pierceDamage >= 60f)
                active.ShellImpact(___position, info.blastDamage, info.pierceDamage,
                    owner != null ? owner.persistentID : PersistentID.None);
            else
                active.Gun(___position);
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;

    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Missile __instance, Unit relativeUnit, Vector3 pos, bool armed, float ___blastYield)
    {
        if (!armed || ___blastYield < 10f || __instance == null) return;

        try
        {
            Vector3 world;
            if (relativeUnit != null) world = relativeUnit.transform.TransformPoint(pos);
            else if (Datum.origin != null) world = pos + Datum.origin.position;
            else return;
            GlobalPosition global = world.ToGlobalPosition();
            if (___blastYield <= 200f || BuildingDamageService.Active == null)
            {
                BuildingDamageService.NotifyExplosiveImpact(global, ___blastYield, __instance.ownerID);
                return;
            }
            if (__instance.UniqueName != null &&
                __instance.UniqueName.StartsWith("BoscaliSummer:Support:", StringComparison.Ordinal))
            {
                BuildingDamageService.NotifyExplosiveImpact(global, ___blastYield, __instance.ownerID);
                return;
            }
            BuildingDamageService.Active.Blast(global, ___blastYield, __instance.ownerID);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.MissileScorch", e);
        }
    }
}
