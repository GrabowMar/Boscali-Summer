using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

internal static class Sv78PatchHelpers
{
    internal static bool IsSv78(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Sv78Template.Key;
}

[HarmonyPatch]
internal static class Sv78AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return;
            Sv78Template.PrepareAeroPart(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78AeroInitializePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78FlightCommandPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static void Prefix(Aircraft ___aircraft, Vector3 __1, out Sv78Propulsion __state)
    {
        __state = null;
        try
        {
            if (!Sv78PatchHelpers.IsSv78(___aircraft) || !GameManager.IsLocalAircraft(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Sv78Propulsion prop))
            {
                __state = prop;
                prop.CaptureCommand(__1);
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78FlightCommandPatch), ex); }
    }

    [HarmonyPostfix]
    private static void Postfix(Sv78Propulsion __state)
    {
        try
        {
            if (__state != null) __state.ApplyHoverMix();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78FlightCommandPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78ModeButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static bool Prefix(Aircraft ___aircraft)
    {
        try
        {
            if (!Sv78PatchHelpers.IsSv78(___aircraft) || !GameManager.IsLocalAircraft(___aircraft)) return true;
            if (___aircraft.IsAutoHoverEnabled()) return true;
            if (___aircraft.TryGetComponent(out Sv78Propulsion prop))
            {
                prop.ToggleHoverOrCruise();
                return false;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78ModeButtonPatch), ex); }
        return true;
    }
}

[HarmonyPatch]
internal static class Sv78GearSelfContactPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LandingGearBreakWheel;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(LandingGear __instance)
    {
        try
        {
            Aircraft ac = __instance != null ? __instance.aircraft : null;
            if (!Sv78PatchHelpers.IsSv78(ac)) return true;
            Collider contact = __instance.contactCollider;
            Rigidbody body = contact != null ? contact.attachedRigidbody : null;
            UnitPart part = body != null ? body.GetComponentInParent<UnitPart>() : null;
            if (part != null && part.parentUnit == ac && !part.IsDetached() &&
                __instance.attachedPart != null && !__instance.attachedPart.IsDetached() &&
                __instance.gearHinge != null && __instance.gearHinge.TryGetComponent(out Sv78GearRig rig))
            {
                rig.IgnoreSelfContact();
                return false;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78GearSelfContactPatch), ex); }
        return true;
    }
}

[HarmonyPatch]
internal static class Sv78LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return true;
            if (ac.TryGetComponent(out Sv78LiverySwapper swapper))
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78LiveryPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class Sv78NozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    // Must run BEFORE NozzleGauge.Initialize searches aircraft.partLookup for sourceName (prevents null INozzleGauge NRE every frame!).
    [HarmonyPrefix]
    private static void Prefix(NozzleGauge __instance, Aircraft aircraft, ref string ___sourceName, ref float ___inputRange)
    {
        try
        {
            if (__instance == null || !Sv78PatchHelpers.IsSv78(aircraft)) return;
            ___sourceName = Sv78Template.Key;
            ___inputRange = -90f;
            if (__instance.TryGetComponent(out Sv78TacticalVector tv))
                tv.Bind(aircraft);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78NozzleGaugePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78NozzleCaptionPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeRefresh;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.NozzleGaugeSourceName?.FieldType == typeof(string);

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, string ___sourceName)
    {
        try
        {
            if (__instance == null || ___sourceName != Sv78Template.Key) return;
            if (__instance.TryGetComponent(out Sv78TacticalVector tv))
                tv.RefreshCaption();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78NozzleCaptionPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78DoorAutoOpenPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MountedTroopsFire;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(MountedTroops __instance)
    {
        try
        {
            if (__instance == null) return;
            Aircraft ac = AircraftParts.OwnerOf(__instance) as Aircraft;
            if (Sv78PatchHelpers.IsSv78(ac) && ac.TryGetComponent(out Sv78DoorAndHoistOps ops))
                ops.EnsureDoorsOpenForInsertion();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78DoorAutoOpenPatch), ex); }
    }
}

// GHOST pulses the jammer while another countermeasure is selected: its redraw took over the HUD readout every pulse.
[HarmonyPatch(typeof(RadarJammer), nameof(RadarJammer.UpdateHUD))]
internal static class Sv78GhostHudPatch
{
    [HarmonyPrefix]
    private static bool Prefix(RadarJammer __instance, bool __runOriginal)
    {
        try
        {
            Aircraft ac = __instance.aircraft;
            if (!__runOriginal || ac == null || !Sv78PatchHelpers.IsSv78(ac) || AircraftReadout.ActiveCountermeasure(ac) == __instance) return __runOriginal;
            AudioSource sound = __instance.dischargeSource; // the skipped redraw also stops the pulse's sound
            if (sound != null && sound.isPlaying && Time.timeSinceLevelLoad - __instance.lastActivated > 0.05f) sound.enabled = false;
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78GhostHudPatch), ex); }
        return __runOriginal;
    }
}
