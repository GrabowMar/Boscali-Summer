using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

internal static class Rh68PatchHelpers
{
    internal static bool IsRh68(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Rh68Template.Key;
}

[HarmonyPatch]
internal static class Rh68AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Rh68PatchHelpers.IsRh68(ac)) return;
            Rh68Template.PrepareAeroPart(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68AeroInitializePatch), ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        try
        {
            if (__instance != null && __instance.parentUnit is Aircraft ac && Rh68PatchHelpers.IsRh68(ac))
                __instance.centerOfLift = Vector3.zero;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68AeroInitializePatch) + ".Postfix", ex); }
    }
}

[HarmonyPatch]
internal static class Rh68SilentRunningPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitHasIRSignature;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance, ref bool __result)
    {
        if (!__result || !MissionProfile.AllowsModule(Rh68Template.Subsystem)) return;
        try
        {
            if (__instance != null && Rh68Propulsion.IsSilent(__instance))
                __result = false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68SilentRunningPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Rh68BatteryFuelPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftUseFuel;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.mission")]
    private static bool Prefix(Aircraft __instance, float fuelDrawn, ref bool __result)
    {
        if (fuelDrawn > 0f || __instance == null || !MissionProfile.AllowsModule(Rh68Template.Subsystem)) return true;
        try
        {
            if (!Rh68Propulsion.IsSilent(__instance)) return true;
            __result = true;
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68BatteryFuelPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Rh68FlightCommandPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static void Prefix(Aircraft ___aircraft, Vector3 __1, out Rh68Propulsion __state)
    {
        __state = null;
        try
        {
            if (!Rh68PatchHelpers.IsRh68(___aircraft) || !GameManager.IsLocalAircraft(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Rh68Propulsion prop))
            {
                __state = prop;
                prop.CaptureCommand(__1);
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68FlightCommandPatch), ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(Rh68Propulsion __state)
    {
        try
        {
            if (__state != null) __state.ApplyHoverMix();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68FlightCommandPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Rh68ModeButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static bool Prefix(Aircraft ___aircraft)
    {
        try
        {
            if (!Rh68PatchHelpers.IsRh68(___aircraft) || !GameManager.IsLocalAircraft(___aircraft)) return true;
            if (___aircraft.IsAutoHoverEnabled()) return true;
            if (___aircraft.TryGetComponent(out Rh68Propulsion prop))
            {
                prop.ToggleHoverOrCruise();
                return false;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68ModeButtonPatch), ex); }
        return true;
    }
}

[HarmonyPatch]
internal static class Rh68GearSelfContactPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LandingGearBreakWheel;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(LandingGear __instance)
    {
        try
        {
            Aircraft ac = __instance != null ? __instance.aircraft : null;
            if (!Rh68PatchHelpers.IsRh68(ac)) return true;
            Collider contact = __instance.contactCollider;
            Rigidbody body = contact != null ? contact.attachedRigidbody : null;
            UnitPart part = body != null ? body.GetComponentInParent<UnitPart>() : null;
            if (part != null && part.parentUnit == ac && !part.IsDetached() &&
                __instance.attachedPart != null && !__instance.attachedPart.IsDetached() &&
                __instance.gearHinge != null && __instance.gearHinge.TryGetComponent(out Rh68GearRig rig))
            {
                rig.IgnoreSelfContact();
                return false;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68GearSelfContactPatch), ex); }
        return true;
    }
}

[HarmonyPatch]
internal static class Rh68LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Rh68PatchHelpers.IsRh68(ac)) return true;
            if (ac.TryGetComponent(out Rh68LiverySwapper swapper))
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68LiveryPatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Rh68NozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(NozzleGauge __instance, Aircraft aircraft, ref string ___sourceName, ref float ___inputRange)
    {
        try
        {
            if (__instance == null || !Rh68PatchHelpers.IsRh68(aircraft)) return;
            ___sourceName = aircraft.gameObject.name;
            ___inputRange = -90f;
            if (__instance.TryGetComponent(out Rh68TacticalVector tv))
                tv.Bind(aircraft);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68NozzleGaugePatch), ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Rh68PatchHelpers.IsRh68(aircraft)) return;
            if (aircraft.TryGetComponent(out Rh68Propulsion prop) && prop != null)
                __instance.system = prop;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68NozzleGaugePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Rh68NozzleCaptionPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeRefresh;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.NozzleGaugeSourceName?.FieldType == typeof(string);

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, string ___sourceName)
    {
        try
        {
            if (__instance == null || string.IsNullOrEmpty(___sourceName) ||
                !___sourceName.StartsWith(Rh68Template.Key, StringComparison.Ordinal))
                return;
            if (__instance.TryGetComponent(out Rh68TacticalVector tv))
                tv.RefreshCaption();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68NozzleCaptionPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Rh68ChinGunSafetyPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunFire;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(Gun __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!MissionProfile.AllowsModule(Rh68Template.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.attachedUnit is Aircraft ac) || !Rh68PatchHelpers.IsRh68(ac))
                return true;
            if (ac.TryGetComponent(out Rh68Damage dmg) && dmg.NoseLost)
                return false;
            if (ac.TryGetComponent(out Rh68WeaponBays bays))
            {
                bays.NotifyZoneFired(0);
                if (!bays.ChinGunReadyToFire)
                {
                    bays.ReportFireBlocked(0);
                    return false;
                }
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Rh68ChinGunSafetyPatch), ex); }
        return true;
    }
}

internal static class Rh68InternalBayGate
{
    internal static bool AllowInternalLaunch(WeaponStation station, Unit owner)
    {
        if (!MissionProfile.AllowsModule(Rh68Template.Subsystem)) return true;
        if (station == null || !(owner is Aircraft ac) || !Rh68PatchHelpers.IsRh68(ac)) return true;
        if (!ac.TryGetComponent(out Rh68WeaponBays bays) || bays == null) return true;

        int zone = bays.GetNextLaunchZone(station);
        if (zone < 1 || zone > 3) return true; // Zone 0 handled by Rh68ChinGunSafetyPatch; Zone 4 is external stub wing.

        bays.NotifyZoneFired(zone);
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
        if (station == null || !(owner is Aircraft ac) || !Rh68PatchHelpers.IsRh68(ac)) return true;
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

[HarmonyPatch]
internal static class Rh68StatusReportPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayOnReportDamage;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (__instance != null && __instance.statusDisplays.Count == 0 && Rh68PatchHelpers.IsRh68(__instance.aircraft))
                __instance.DisplayDamage();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(Rh68StatusReportPatch), ex);
        }
    }
}
