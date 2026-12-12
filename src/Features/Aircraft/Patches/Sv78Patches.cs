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

    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return;
            if (__instance.name == "fuselage_R" || __instance.name == "cockpit_F" || __instance.name == "wing1_L" || __instance.name == "wing1_R")
                __instance.structuralThreshold = Mathf.Max(__instance.structuralThreshold, 28f);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78AeroInitializePatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78FlightCommandPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(ControlsFilter __instance, Vector3 rawInputs, out Sv78Propulsion __state)
    {
        __state = null;
        try
        {
            if (__instance == null || GameRefs.AircraftRefs.ControlsFilterAircraft == null) return;
            if (!(GameRefs.AircraftRefs.ControlsFilterAircraft.GetValue(__instance) is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return;
            if (ac.TryGetComponent(out Sv78Propulsion prop))
            {
                __state = prop;
                prop.CaptureCommand(rawInputs);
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
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(ControlsFilter __instance)
    {
        try
        {
            if (__instance == null || GameRefs.AircraftRefs.ControlsFilterAircraft == null) return true;
            if (!(GameRefs.AircraftRefs.ControlsFilterAircraft.GetValue(__instance) is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return true;
            if (ac.TryGetComponent(out Sv78Propulsion prop))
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
internal static class Sv78LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Sv78PatchHelpers.IsSv78(ac)) return;
            if (ac.TryGetComponent(out Sv78LiverySwapper swapper))
                swapper.Apply((Sv78LiveryKind)Mathf.Clamp(ac.NetworkLiveryKey.Index, 0, (int)Sv78LiveryKind.Halyard));
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78LiveryPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Sv78NozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Sv78PatchHelpers.IsSv78(aircraft)) return;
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
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance)
    {
        try
        {
            if (__instance == null) return;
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
            Aircraft ac = __instance.GetComponentInParent<Aircraft>(true);
            if (Sv78PatchHelpers.IsSv78(ac) && ac.TryGetComponent(out Sv78DoorAndHoistOps ops))
                ops.EnsureDoorsOpenForInsertion();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78DoorAutoOpenPatch), ex); }
    }
}
