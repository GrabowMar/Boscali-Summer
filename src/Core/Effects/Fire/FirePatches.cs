using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Fire;

[HarmonyPatch(typeof(BulletSim.Bullet), "TrajectoryTrace")]
internal static class BulletImpactPatch
{
    private static bool Prepare() => GameRefs.NativeCore.BulletTrajectoryTrace != null;

    private static void Prefix(bool ___impacted, out bool __state)
    {
        if (WorldFireService.Active == null) { __state = true; return; }
        __state = ___impacted;
    }

    private static void Postfix(
        bool __state,
        bool ___impacted,
        GlobalPosition ___position,
        WeaponInfo info)
    {
        if (__state || !___impacted || info == null) return;
        WorldFireService active = WorldFireService.Active;
        if (active == null) return;
        try
        {
            // Visual-only rounds too: on the host that is all a joined pilot's gunfire is, and only the host ignites.
            int salt = Mathf.RoundToInt(info.muzzleVelocity) ^ Mathf.RoundToInt(info.pierceDamage * 0.1f);
            active.SubmitImpact(___position, false, salt);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.BulletImpact", e);
        }
    }
}

[HarmonyPatch]
internal static class MissileImpactPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;

    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(
        Missile __instance,
        Unit relativeUnit,
        Vector3 pos,
        bool armed,
        float ___blastYield)
    {
        if (!armed) return;
        WorldFireService active = WorldFireService.Active;
        if (active == null) return;
        if (__instance != null && __instance.UniqueName != null &&
            __instance.UniqueName.StartsWith("BoscaliSummer:Support:", StringComparison.Ordinal)) return;

        try
        {
            Vector3 world;
            if (relativeUnit != null) world = relativeUnit.transform.TransformPoint(pos);
            else if (Datum.origin != null) world = pos + Datum.origin.position;
            else return;
            GlobalPosition worldPosition = world.ToGlobalPosition();
            active.SubmitImpact(worldPosition, true, Mathf.RoundToInt(___blastYield));
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.MissileImpact", e);
        }
    }
}

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.UnitDisabled))]
internal static class GroundVehicleDestructionPatch
{
    private static bool Prepare() => GameRefs.NativeCore.GroundVehicleUnitDisabled != null;

    private static void Postfix(GroundVehicle __instance, bool oldState, bool newState)
    {
        try
        {
            if (!oldState && newState && __instance != null)
            {
                GlobalPosition at = __instance.transform.position.ToGlobalPosition();
                int id = __instance.GetInstanceID();
                if (WorldFireService.Active != null) WorldFireService.Active.SubmitVehicleExplosion(at, id);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.GroundVehicleDestruction", e);
        }
    }
}

[HarmonyPatch]
internal static class HostBuildingDestructPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MapBuildingDestruct;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(MapBuilding __instance)
    {
        try
        {
            if (__instance == null || RuinLedger.Active == null || !GameAccess.IsServer()) return;
            if (__instance.name.IndexOf("TreeRow", StringComparison.OrdinalIgnoreCase) >= 0) return;
            BuildingFootprint.Measure(__instance, null, out GlobalPosition ruin, out Vector2 halfExtents, out _);
            RuinLedger.Active.Record(ruin, halfExtents, false);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Fire.HostBuildingDestruct", e);
        }
    }
}

/// <summary>
/// Keeps the wreck of a crashed or shot-down aircraft on the map for minutes, not the game's 30 seconds, unless its cockpit
/// is gone or is an escape capsule.
/// </summary>
[HarmonyPatch(typeof(Aircraft), "UnitDisabled")]
internal static class AircraftWreckPersistencePatch
{
    internal const float ExtendedDelaySeconds = 180f;

    private static bool Prepare() => GameRefs.AircraftRefs.AircraftUnitDisabled != null;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);

        for (int i = 0; i < codes.Count - 1; i++)
        {
            bool isThirtyLiteral = codes[i].opcode == OpCodes.Ldc_R4
                && codes[i].operand is float f
                && f == 30f;

            bool nextCallsWaitRemoveAircraft = (codes[i + 1].opcode == OpCodes.Call || codes[i + 1].opcode == OpCodes.Callvirt)
                && codes[i + 1].operand is MethodInfo mi
                && mi.Name == "WaitRemoveAircraft";

            if (isThirtyLiteral && nextCallsWaitRemoveAircraft)
            {
                // Rewritten in place so the instruction keeps its labels: ldarg.0, call WreckDelay.
                codes[i].opcode = OpCodes.Ldarg_0;
                codes[i].operand = null;
                codes.Insert(++i, new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(AircraftWreckPersistencePatch), nameof(WreckDelay))));
            }
        }

        return codes;
    }

    // A landed escape capsule destroys the cockpit part, and a wreck outliving it throws in Aircraft.FixedUpdate.
    private static float WreckDelay(Aircraft aircraft) =>
        aircraft.cockpit == null || aircraft.cockpit.GetComponent<EscapeCapsule>() != null ? 30f : ExtendedDelaySeconds;
}
