using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Runtime;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// Donor shapes on while the game rebuilds the rigidbodies, so their centre of mass and inertia stay the Ifrit's; art hulls after.
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
internal static class NightjarSimplePhysicsPatch
{
    [HarmonyPrefix]
    private static void Prefix(Aircraft __instance, out NightjarHitShapes __state) => NightjarHitShapePatches.Before(__instance, out __state);

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance, NightjarHitShapes __state) => NightjarHitShapePatches.After(__instance, __state);
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
internal static class NightjarComplexPhysicsPatch
{
    [HarmonyPrefix]
    private static void Prefix(Aircraft __instance, out NightjarHitShapes __state) => NightjarHitShapePatches.Before(__instance, out __state);

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance, NightjarHitShapes __state) => NightjarHitShapePatches.After(__instance, __state);
}

/// <summary>
/// Swaps the Nightjar's collision shapes to the donor aircraft's while the game rebuilds its physics, then back to its own
/// hull, so mass balance and inertia stay as they were.
/// </summary>
internal static class NightjarHitShapePatches
{
    internal static void Before(Aircraft aircraft, out NightjarHitShapes shapes)
    {
        shapes = null;
        try
        {
            if (aircraft != null && aircraft.TryGetComponent(out shapes)) shapes.UseDonor();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarHitShapePatches), e);
        }
    }

    internal static void After(Aircraft aircraft, NightjarHitShapes shapes)
    {
        try
        {
            if (shapes != null) shapes.FreezeAndUseArt(aircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarHitShapePatches), e);
        }
    }
}

// A shot-off piece takes its art hull's mass properties; the rest re-freeze without it.
[HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Break))]
internal static class NightjarDetachPatch
{
    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        try
        {
            if (__instance != null && __instance.parentUnit is Aircraft aircraft && aircraft.TryGetComponent(out NightjarHitShapes shapes))
            {
                shapes.UseDonor();
                shapes.FreezeAndUseArt(aircraft);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarDetachPatch), e);
        }
    }
}

// Scales a frozen inertia tensor with its body's mass, as Unity does for an automatic one: fuel burn, stores, and simple
// physics, where ModifyMass writes one part's mass onto the whole aircraft's body.
[HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
internal static class NightjarMassPatch
{
    [HarmonyPrefix]
    private static void Prefix(UnitPart __instance, out float __state) =>
        __state = __instance != null && __instance.rb != null ? __instance.rb.mass : 0f;

    [HarmonyPostfix]
    private static void Postfix(UnitPart __instance, float __state)
    {
        try
        {
            Rigidbody body = __instance.rb;
            if (__state > 0f && body != null && body.mass > 0f && body.mass != __state && __instance.parentUnit != null &&
                __instance.parentUnit.TryGetComponent(out NightjarHitShapes shapes) && shapes.IsFrozen(body))
                body.inertiaTensor *= body.mass / __state;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarMassPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class NightjarTankEffectsPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.FuelTankIgnitionEffects != null) yield return GameRefs.NativeCore.FuelTankIgnitionEffects;
        if (GameRefs.NativeCore.FuelTankFireball != null) yield return GameRefs.NativeCore.FuelTankFireball;
        if (GameRefs.NativeCore.FuelTankPunctureTank != null) yield return GameRefs.NativeCore.FuelTankPunctureTank;
    }

    [HarmonyPostfix]
    private static void Postfix(FuelTank __instance)
    {
        try
        {
            if (__instance != null && __instance.TryGetComponent(out NightjarFireAnchor anchor)) anchor.Move(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarTankEffectsPatch), e);
        }
    }
}

[HarmonyPatch(typeof(FuelTank), nameof(FuelTank.FuelTankFire))]
internal static class NightjarTankFirePatch
{
    [HarmonyPrefix]
    private static bool Prefix(FuelTank __instance, ref UniTask __result)
    {
        try
        {
            if (__instance == null || !__instance.TryGetComponent(out NightjarFireAnchor anchor)) return true;
            __result = anchor.Burn(__instance);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarTankFirePatch), e);
            return true;
        }
    }
}
