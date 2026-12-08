using System;
using System.Reflection;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

internal static class X76PatchHelpers
{
    internal static bool IsX76(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == X76Template.Key;
}

[HarmonyPatch]
internal static class X76AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !X76PatchHelpers.IsX76(ac)) return;
            X76Template.PrepareAeroPart(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76AeroInitializePatch), ex);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !X76PatchHelpers.IsX76(ac)) return;
            if (__instance.name == "fuselage_R" || __instance.name == "cockpit_F" || __instance.name == "wing1_L" || __instance.name == "wing1_R")
            {
                __instance.structuralThreshold = Mathf.Max(__instance.structuralThreshold, 32f);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76AeroInitializePatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class X76FlightCommandPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;

    [HarmonyPrefix]
    private static void Prefix(ControlsFilter __instance, Vector3 rawInputs, out X76Propulsion __state)
    {
        __state = null;
        try
        {
            if (__instance == null || GameRefs.AircraftRefs.ControlsFilterAircraft == null) return;
            if (!(GameRefs.AircraftRefs.ControlsFilterAircraft.GetValue(__instance) is Aircraft ac) || !X76PatchHelpers.IsX76(ac)) return;
            if (ac.TryGetComponent(out X76Propulsion prop))
            {
                __state = prop;
                prop.CaptureCommand(rawInputs);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76FlightCommandPatch), ex);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(X76Propulsion __state)
    {
        try
        {
            if (__state != null) __state.ApplyHoverMix();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76FlightCommandPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class X76ModeButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;

    [HarmonyPrefix]
    private static bool Prefix(ControlsFilter __instance)
    {
        try
        {
            if (__instance == null || GameRefs.AircraftRefs.ControlsFilterAircraft == null) return true;
            if (!(GameRefs.AircraftRefs.ControlsFilterAircraft.GetValue(__instance) is Aircraft ac) || !X76PatchHelpers.IsX76(ac)) return true;
            if (ac.TryGetComponent(out X76Propulsion prop))
            {
                prop.ToggleHoverOrCruise();
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76ModeButtonPatch), ex);
        }
        return true;
    }
}

[HarmonyPatch]
internal static class X76LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPostfix]
    private static void Postfix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !X76PatchHelpers.IsX76(ac)) return;
            if (ac.TryGetComponent(out X76LiverySwapper swapper))
                swapper.Apply((Domain.X76LiveryKind)Mathf.Clamp(ac.NetworkLiveryKey.Index, 0, (int)Domain.X76LiveryKind.Sof));
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76LiveryPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class X76NozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !X76PatchHelpers.IsX76(aircraft)) return;
            if (__instance.TryGetComponent(out X76TacticalVector tv))
                tv.Bind(aircraft);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76NozzleGaugePatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class X76NozzleCaptionPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeRefresh;

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance.TryGetComponent(out X76TacticalVector tv))
                tv.RefreshCaption();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76NozzleCaptionPatch), ex);
        }
    }
}

[HarmonyPatch]
internal static class X76CargoRampPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.MountedCargoRailLaunch;

    [HarmonyPrefix]
    private static void Prefix(MountedCargo __instance)
    {
        try
        {
            if (__instance == null) return;
            Aircraft ac = __instance.GetComponentInParent<Aircraft>(true);
            if (X76PatchHelpers.IsX76(ac) && ac.TryGetComponent(out X76RescueAndRampOps ops))
                ops.EnsureRampOpenForCargo();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(X76CargoRampPatch), ex);
        }
    }
}
