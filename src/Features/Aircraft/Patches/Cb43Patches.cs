using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Cb43AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !(Cb43Template.Is(ac) || Vx77Template.Is(ac))) return;
            Cb43Template.PrepareAeroPart(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43AeroInitializePatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Cb43SetComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !(Cb43Template.Is(__instance) || Vx77Template.Is(__instance))) return;
            if (__instance.TryGetComponent(out Cb43CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43SetComplexPhysicsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Cb43SpawnWeaponsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSpawnWeapons;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !(Cb43Template.Is(___aircraft) || Vx77Template.Is(___aircraft))) return;
            if (___aircraft.TryGetComponent(out Cb43CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43SpawnWeaponsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Cb43LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Cb43Domain.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Cb43Template.Is(ac))
                return true;
            if (ac.TryGetComponent(out Cb43LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43LiveryPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Cb43StatusReportPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayOnReportDamage;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (__instance != null && (Cb43Template.Is(__instance.aircraft) || Vx77Template.Is(__instance.aircraft)))
                __instance.DisplayDamage();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43StatusReportPatch), e);
        }
    }
}

// The game's AI picker fills every bay at once: the Bay 1/2 racks with the combined rack, bombs inside the Skywell tender.
[HarmonyPatch]
internal static class Cb43AiLoadoutPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSelectAiAircraftWeapons;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponManager __instance, ref Loadout __result)
    {
        try
        {
            Aircraft aircraft = __instance.aircraft;
            if (aircraft == null || !(Cb43Template.Is(aircraft) || Vx77Template.Is(aircraft))) return;
            StandardLoadout preset = aircraft.definition.aircraftParameters.GetRandomStandardLoadout(aircraft.definition, aircraft.NetworkHQ);
            if (preset == null)
            {
                // Every preset refused by the mission's weapon rules: keep the random picks that have room for each other.
                StationFitGate.DropBlocked(__instance.hardpointSets, __result, stockToo: true);
                return;
            }
            __result = preset.loadout.Clone();
            // Like the game's own picker, an AI aircraft takes no cargo.
            for (int i = 0; i < __result.mounts.Count; i++)
                if (__result.mounts[i].MountType == MountType.Cargo) __result.mounts[i] = Loadout.Mount.Empty;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Cb43AiLoadoutPatch), e);
        }
    }
}
