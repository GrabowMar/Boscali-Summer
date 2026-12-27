using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>No round leaves the TR-59's cells before their lid is open.</summary>
internal static class Tr59CellGate
{
    internal static bool Allows(WeaponStation station, Unit owner)
    {
        if (station == null || !(owner is Aircraft aircraft) || !Tr59Template.Is(aircraft) || !MissionProfile.AllowsModule(Tr59Domain.Subsystem)) return true;
        return !aircraft.TryGetComponent(out Tr59Systems systems) || systems == null || systems.AllowLaunch(station);
    }
}

[HarmonyPatch]
internal static class Tr59CellLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(WeaponStation __instance, Unit owner, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try { return Tr59CellGate.Allows(__instance, owner); }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Tr59CellLaunchPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Tr59CellFirePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationFire;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(WeaponStation __instance, Unit owner, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try { return Tr59CellGate.Allows(__instance, owner); }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Tr59CellFirePatch), ex);
            return true;
        }
    }
}
