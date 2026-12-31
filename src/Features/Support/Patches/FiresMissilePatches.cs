using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Visuals;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Patches;

[HarmonyPatch]
internal static class FiresMissileStartPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileStartMissile;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Missile __instance)
    {
        if (__instance == null || FiresOpsHandler.Active == null) return;
        try
        {
            string unique = __instance.UniqueName;
            if (string.IsNullOrEmpty(unique) || unique.StartsWith(FiresOpsHandler.ChargePrefix, StringComparison.Ordinal)) return;
            if (unique.StartsWith(FiresOpsHandler.RodPrefix, StringComparison.Ordinal))
                FiresVisuals.AttachRodDescent(__instance);
            else if (unique.StartsWith(FiresOpsHandler.BarragePrefix, StringComparison.Ordinal))
                FiresVisuals.AttachShellTrail(__instance, isSmokeShell: false);
            else if (unique.StartsWith(FiresOpsHandler.SmokeEmpPrefix, StringComparison.Ordinal))
                FiresVisuals.AttachShellTrail(__instance, isSmokeShell: true);
            else return;
            // The round starts above the gun; every machine sees it leave, not only the host.
            FiresVisuals.TriggerBatteryFire(__instance.transform.position - Vector3.up * FiresOpsHandler.MuzzleUpM, __instance.transform.forward);
        }
        catch (Exception e) { PatchGuard.Report("Support.FiresMissileStart", e); }
    }
}
[HarmonyPatch]
internal static class FiresMissileRpcDetonatePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyAfter("com.marci.boscalisummer.module.fire-and-destruction", "com.marci.boscalisummer.module.effects")]
    private static bool Prefix(Missile __instance, Unit relativeUnit, Vector3 pos, ref bool armed)
    {
        if (__instance == null || FiresOpsHandler.Active == null) return true;
        try
        {
            string unique = __instance.UniqueName;
            if (string.IsNullOrEmpty(unique)) return true;
            bool isRod = unique.StartsWith(FiresOpsHandler.RodPrefix, StringComparison.Ordinal);
            bool isBarrage = !isRod && unique.StartsWith(FiresOpsHandler.BarragePrefix, StringComparison.Ordinal);
            bool isSmoke = !isRod && !isBarrage && unique.StartsWith(FiresOpsHandler.SmokeEmpPrefix, StringComparison.Ordinal);
            if (!isRod && !isBarrage && !isSmoke) return true;
            if (relativeUnit == null && Datum.origin == null) return true;

            Vector3 world = relativeUnit != null ? relativeUnit.transform.TransformPoint(pos) : pos + Datum.origin.position;
            FiresVisuals.MarkDetonated(__instance);
            if (isRod) { armed = false; FiresVisuals.TriggerRodImpact(world); }
            else if (isSmoke)
            {
                armed = false;
                FiresOpsHandler.ParseSmoke(unique, out float seconds, out float radiusM);
                FiresVisuals.TriggerSmokeEmp(world, __instance.NetworkHQ, radiusM, seconds);
                if (!GameAccess.IsServer()) FiresOpsHandler.Active?.RememberScreen(__instance.NetworkHQ, world.ToGlobalPosition(), radiusM, seconds);
            }
            else FiresVisuals.TriggerBarrageImpact(world);
        }
        catch (Exception e) { PatchGuard.Report("Support.FiresRpcDetonate", e); }
        return true;
    }
}
[HarmonyPatch]
internal static class FiresMissileAuthorityPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileDetonate;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(Missile __instance, out byte __state)
    {
        __state = 0;
        if (FiresOpsHandler.Active == null || __instance == null || __instance.disabled || !GameAccess.IsServer()) return;
        string unique = __instance.UniqueName;
        if (string.IsNullOrEmpty(unique)) return;
        if (unique.StartsWith(FiresOpsHandler.RodPrefix, StringComparison.Ordinal)) __state = 1;
        else if (unique.StartsWith(FiresOpsHandler.BarragePrefix, StringComparison.Ordinal)) __state = 2;
        else if (unique.StartsWith(FiresOpsHandler.SmokeEmpPrefix, StringComparison.Ordinal)) __state = 3;
    }

    private static void Postfix(Missile __instance, byte __state)
    {
        if (__state == 0 || __instance == null || !__instance.disabled) return;
        try
        {
            Vector3 at = __instance.transform.position;
            if (__state == 3)
            {
                FiresOpsHandler.ParseSmoke(__instance.UniqueName, out float seconds, out float radiusM);
                FiresOpsHandler.Active?.RememberScreen(__instance.NetworkHQ, at.ToGlobalPosition(), radiusM, seconds);
                return;
            }
            OpsService ops = OpsService.Active;
            Func<Unit, float> scale = ops != null ? ops.ShellBlastScale : null;
            if (__state == 2) FiresBlast.Apply(at, __instance.ownerID, 1800f, 35f, 95f, scale); // its own warhead does the FOB's share
            else
            {
                FiresBlast.Apply(at, __instance.ownerID, 14000f, 85f, 280f, scale);
                if (ops != null) ops.DamageFobs(at.ToGlobalPosition(), 1000f, __instance.ownerID, opsRound: true, minFortify: 0);
            }
        }
        catch (Exception e) { PatchGuard.Report("Support.FiresDetonateAuthority", e); }
    }
}
[HarmonyPatch]
internal static class FiresSensorDegradePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.TargetDetectorDetectTarget;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(TargetDetector __instance, Unit target)
    {
        FiresOpsHandler handler = FiresOpsHandler.Active;
        if (handler == null) return true;
        try { return handler.EvaluateSensorDegradation(__instance, target); }
        catch (Exception e) { PatchGuard.Report("Support.FiresSensorDegrade", e); return true; }
    }
}
[HarmonyPatch]
internal static class FiresSmokeRadarRangePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.RadarGetRadarRange;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static void Postfix(Radar __instance, ref float __result)
    {
        FiresOpsHandler handler = FiresOpsHandler.Active;
        if (handler == null) return;
        try { __result = handler.GetEffectiveRadarRange(__instance, __result); }
        catch (Exception e) { PatchGuard.Report("Support.FiresSmokeRadarRange", e); }
    }
}
/// <summary>
/// Deals the area damage and push of OPS shells, guided rounds and Tungsten Rods to everything in the radius, falling off
/// with distance; host only, with no visuals.
/// </summary>
internal static class FiresBlast
{
    private static readonly Collider[] hits = new Collider[4096];
    private static readonly HashSet<IDamageable> damaged = new HashSet<IDamageable>();
    private static readonly HashSet<Rigidbody> pushed = new HashSet<Rigidbody>();

    public static void Apply(Vector3 point, PersistentID owner, float peakDamage, float coreRadius, float maxRadius, Func<Unit, float> damageScale = null)
    {
        if (!GameAccess.IsServer()) return;
        int count = Physics.OverlapSphereNonAlloc(point, maxRadius, hits);
        try
        {
            for (int i = 0; i < count; i++)
            {
                Collider hit = hits[i];
                if (hit == null) continue;
                IDamageable damageable = hit.GetComponentInParent<IDamageable>();
                Unit unit = damageable != null ? damageable.GetUnit() : null;
                if (unit != null && unit.disabled) continue;
                Rigidbody body = hit.attachedRigidbody;
                if (damageable == null && (body == null || body.isKinematic)) continue;

                Vector3 closest = hit is BoxCollider || hit is SphereCollider || hit is CapsuleCollider || (hit is MeshCollider mesh && mesh.convex)
                    ? hit.ClosestPoint(point) : hit.bounds.ClosestPoint(point);
                float dist = Vector3.Distance(closest, point);
                if (float.IsNaN(dist) || dist >= maxRadius) continue;

                float scale = damageScale != null && unit != null ? damageScale(unit) : 1f;
                float dmg = (dist <= coreRadius ? peakDamage : peakDamage * Mathf.Pow((maxRadius - dist) / Mathf.Max(1f, maxRadius - coreRadius), 3f)) * scale;
                if (dmg <= 0f) continue;

                if (damageable != null && damaged.Add(damageable))
                {
                    if (unit is Building building) building.RegisterRecentExplosion(point.ToGlobalPosition(), dmg / 12000f * 25000f);
                    damageable.TakeDamage(dmg, dmg * 0.2f, 0.9f, 1000f * scale, dmg, owner);
                }
                if (body != null && !body.isKinematic && pushed.Add(body))
                    body.AddExplosionForce(Mathf.Min(120000f, dmg * 10f), point, maxRadius, 6f, ForceMode.Impulse);
            }
        }
        finally { Array.Clear(hits, 0, count); damaged.Clear(); pushed.Clear(); }
    }
}
