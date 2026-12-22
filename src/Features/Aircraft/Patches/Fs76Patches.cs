using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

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
