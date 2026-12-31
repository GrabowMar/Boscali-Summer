using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

/// <summary>Lets the separate speedbrake key work the airbrake by swapping the throttle value only while the game's airbrake update runs.</summary>
[HarmonyPatch]
internal static class SpeedbrakeAirbrakePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AirbrakeUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(Aircraft ___attachedAircraft, Aircraft ___aircraft, ControlInputs ___controlInputs,
        bool ___deployWithReverseThrust, out SpeedbrakeInput.ThrottleOverrideState __state)
    {
        __state = default;
        if (!SpeedbrakeInput.IsActive) return;
        try
        {
            Aircraft plane = ___attachedAircraft != null ? ___attachedAircraft : ___aircraft;
            if (___deployWithReverseThrust && ___controlInputs != null)
                SpeedbrakeInput.NoteAirbrakeReverse(plane, true, ___controlInputs.customAxis1);
            __state = SpeedbrakeInput.BeginOverride(plane, ___controlInputs);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Airbrake", e);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, SpeedbrakeInput.ThrottleOverrideState __state)
    {
        if (!__state.Active && __exception == null) return null;
        try
        {
            SpeedbrakeInput.EndOverride(__state);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Airbrake", e);
        }
        if (__exception != null) PatchGuard.Report("Speedbrake.Airbrake", __exception);
        return __exception;
    }
}

[HarmonyPatch]
internal static class SpeedbrakeSurfacePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlSurfaceUpdateJobFields;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(float ___maxSplit, Aircraft ___aircraft, ControlInputs ___controlInputs,
        out SpeedbrakeInput.ThrottleOverrideState __state)
    {
        __state = default;
        if (!SpeedbrakeInput.IsActive || ___maxSplit <= 0f) return;
        try
        {
            __state = SpeedbrakeInput.BeginOverride(___aircraft, ___controlInputs);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Surface", e);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, SpeedbrakeInput.ThrottleOverrideState __state)
    {
        if (!__state.Active && __exception == null) return null;
        try
        {
            SpeedbrakeInput.EndOverride(__state);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Surface", e);
        }
        if (__exception != null) PatchGuard.Report("Speedbrake.Surface", __exception);
        return __exception;
    }
}
