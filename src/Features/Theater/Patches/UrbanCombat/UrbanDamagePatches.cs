using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

namespace BoscaliSummer.Features.Theater.Patches.UrbanCombat;

[HarmonyPatch]
internal static class ShellDamagePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingTakeDamage;
    private static bool Prepare() => TargetMethod() != null && GameAccess.MapBuildingHitPointsAvailable;

    private static void Postfix(MapBuilding __instance)
    {
        if (__instance == null || !GameAccess.IsServer()) return;
        ZoneGarrisonManager.NoteShellDamage(__instance);
    }
}

[HarmonyPatch]
internal static class StrongpointClientGuardPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingTakeDamage;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(MapBuilding __instance)
    {
        if (GameAccess.IsServer()) return true;
        try
        {
            return !(__instance != null && NestRegistry.IsStrongpointShell(__instance));
        }
        catch (Exception e)
        {
            PatchGuard.Report("Garrisons.StrongpointClientGuard", e);
            return true;
        }
    }
}

/// <summary>
/// A joined pilot's rounds are live only on their own machine, which may not touch a garrisoned shell. The host's copy
/// of each round is visual only, so the host applies it itself: no damage value comes from the client.
/// </summary>
[HarmonyPatch]
internal static class JoinedGunfirePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletTrajectoryTrace;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(bool ___impacted, Vector3 ___velocity, GlobalPosition ___position, Transform muzzle,
        out (bool impacted, Vector3 from, float speedSq) __state) =>
        __state = (___impacted, muzzle != null ? muzzle.position : ___position.ToLocalPosition(), ___velocity.sqrMagnitude);

    private static void Postfix((bool impacted, Vector3 from, float speedSq) __state, bool ___impacted,
        GlobalPosition ___position, WeaponInfo info, Unit owner, bool visualOnly)
    {
        if (!visualOnly || __state.impacted || !___impacted || info == null || owner == null || !owner.remoteSim ||
            !GameAccess.IsServer()) return;
        try
        {
            Vector3 at = ___position.ToLocalPosition();
            if (!Physics.Linecast(__state.from, at + (at - __state.from).normalized * 0.5f, out RaycastHit hit,
                    ~(int)PhysicsLayers.ExclusionZonesMask) ||
                !hit.collider.TryGetComponent(out MapBuilding building) || !GarrisonOccupancy.IsOccupied(building.gameObject)) return;
            float kept = info.muzzleVelocity > 0f ? __state.speedSq / (info.muzzleVelocity * info.muzzleVelocity) : 1f;
            building.TakeDamage(info.pierceDamage * kept, info.blastDamage, 1f, 0f, 0f, PersistentID.None);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Garrisons.JoinedGunfire", e);
        }
    }
}

[HarmonyPatch]
internal static class DestroyCommandGuardPatch
{
    private static MethodBase TargetMethod() =>
        GameRefs.NativeCore.MapBuildingSetCmdDestroyBuilding;
    private static bool Prepare() =>
        TargetMethod() != null && GameAccess.MapBuildingSetBuildingsAvailable;

    private static bool Prefix(MapBuildingSet __instance, int index)
    {
        try
        {
            if (__instance != null &&
                GameAccess.TryGetMapBuilding(__instance, index, out MapBuilding building) &&
                GarrisonOccupancy.IsOccupied(building.gameObject))
                return false;
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Garrisons.DestroyCommandGuard", e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class ShellDestructPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingDestruct;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(MapBuilding __instance)
    {
        if (__instance == null) return;
        ZoneGarrisonManager.NoteShellDestroyed(__instance);
    }
}
