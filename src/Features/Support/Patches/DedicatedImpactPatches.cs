using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches;

// The effects module reports explosions to the FOBs, and a dedicated server does not run it: without these two,
// bombing or shelling an enemy FOB does nothing there. Same thresholds as the effects patches.
[HarmonyPatch]
[DedicatedServerOnlyPatch]
internal static class DedicatedMissileImpactPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Missile __instance, Unit relativeUnit, Vector3 pos, bool armed, float ___blastYield)
    {
        if (!Application.isBatchMode || !armed || ___blastYield < 10f || __instance == null || OpsService.Active == null) return;
        try
        {
            if (relativeUnit == null && Datum.origin == null) return;
            Vector3 world = relativeUnit != null ? relativeUnit.transform.TransformPoint(pos) : pos + Datum.origin.position;
            OpsService.Active.OnExplosiveImpact(world.ToGlobalPosition(), ___blastYield, __instance.ownerID);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Support.DedicatedMissileImpact", error);
        }
    }
}

[HarmonyPatch]
[DedicatedServerOnlyPatch]
internal static class DedicatedShellImpactPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletTrajectoryTrace;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(bool ___impacted, out bool __state) =>
        __state = OpsService.Active == null || ___impacted;

    private static void Postfix(bool __state, bool ___impacted, GlobalPosition ___position, WeaponInfo info, Unit owner)
    {
        if (!Application.isBatchMode || __state || !___impacted || info == null || info.blastDamage < 18f || OpsService.Active == null) return;
        try
        {
            OpsService.Active.OnExplosiveImpact(___position, info.blastDamage * 0.65f,
                owner != null ? owner.persistentID : PersistentID.None);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Support.DedicatedShellImpact", error);
        }
    }
}
