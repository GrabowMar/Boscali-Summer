using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

internal static class Rh68InternalBayGate
{
    internal static bool AllowInternalLaunch(WeaponStation station, Unit owner)
    {
        if (!MissionProfile.AllowsModule(Rh68Template.Subsystem)) return true;
        if (station == null || !(owner is Aircraft ac) || !Rh68Template.Is(ac)) return true;
        if (!ac.TryGetComponent(out Rh68WeaponBays bays) || bays == null) return true;

        int zone = bays.GetNextLaunchZone(station);
        if (zone < 1 || zone > 3) return true; // Zone 0 handled by SharedAirframeGunFirePatch; Zone 4 is external stub wing.

        bays.NotifyZoneFired(zone);
        if (!ac.LocalSim) return true; // Replay: refusing it loses the round; the peer flying it already passed this gate.
        if (!bays.IsZoneReadyToFire(zone))
        {
            bays.ReportFireBlocked(zone);
            return false;
        }
        return true;
    }

    internal static bool AllowInternalFire(WeaponStation station, Unit owner)
    {
        if (!MissionProfile.AllowsModule(Rh68Template.Subsystem)) return true;
        if (station == null || !(owner is Aircraft ac) || !Rh68Template.Is(ac)) return true;
        if (!ac.TryGetComponent(out Rh68WeaponBays bays) || bays == null) return true;

        int zoneMask = bays.GetFireInternalZoneMask(station);
        if (zoneMask == 0) return true;

        bool blocked = false;
        for (int z = 1; z <= 3; z++)
        {
            if ((zoneMask & (1 << z)) == 0) continue;
            bays.NotifyZoneFired(z);
            if (!bays.IsZoneReadyToFire(z))
            {
                if (!blocked) bays.ReportFireBlocked(z);
                blocked = true;
            }
        }
        return !blocked;
    }
}

[HarmonyPatch]
internal static class Rh68InternalBayLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(WeaponStation __instance, Unit owner, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try { return Rh68InternalBayGate.AllowInternalLaunch(__instance, owner); }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68InternalBayLaunchPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Rh68InternalBayFirePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationFire;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(WeaponStation __instance, Unit owner, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try { return Rh68InternalBayGate.AllowInternalFire(__instance, owner); }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68InternalBayFirePatch), ex);
            return true;
        }
    }
}
