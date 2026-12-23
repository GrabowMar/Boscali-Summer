using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Fs76SetComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !Fs76Template.Is(__instance)) return;
            if (__instance.TryGetComponent(out Cb43CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76SetComplexPhysicsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Fs76SpawnWeaponsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSpawnWeapons;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !Fs76Template.Is(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Cb43CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76SpawnWeaponsPatch), e);
        }
    }
}

/// <summary>The game lets a bay store go after the store's own delay and never looks at the door. This belly panel is slower than
/// any of the game's doors, so the store waits until the panel has turned over; with the bay already open it leaves at once.</summary>
[HarmonyPatch]
internal static class Fs76BayLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.MountedMissileFire;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(MountedMissile __instance, Unit owner, out float __state)
    {
        __state = -1f;
        try
        {
            if (!(owner is Aircraft ac) || !Fs76Template.Is(ac) || !ac.TryGetComponent(out Fs76Flight flight)) return;
            __state = __instance.railDelay;
            __instance.railDelay = Mathf.Max(__state, (1f - flight.Door) * Fs76Domain.DoorSeconds);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76BayLaunchPatch), e);
        }
    }

    /// <summary>The launch has read the delay by now, and a rearm puts the next store on the same rail.</summary>
    [HarmonyPostfix]
    private static void Postfix(MountedMissile __instance, float __state)
    {
        if (__state >= 0f) __instance.railDelay = __state;
    }
}

[HarmonyPatch]
internal static class Fs76LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Fs76Domain.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Fs76Template.Is(ac) || !Fs76Visuals.Owns(__instance))
                return true;
            Fs76Visuals.PaintPart(__instance, ac.NetworkLiveryKey);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76LiveryPatch), e);
            return true;
        }
    }
}
