using System;
using HarmonyLib;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(Airbrake), "Update")]
internal static class SpeedbrakeAirbrakePatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(Airbrake __instance, Aircraft ___attachedAircraft, Aircraft ___aircraft, ControlInputs ___controlInputs,
        out SpeedbrakeInput.ThrottleOverrideState __state)
    {
        __state = null;
        try
        {
            Aircraft plane = ___attachedAircraft != null ? ___attachedAircraft : ___aircraft;
            __state = SpeedbrakeInput.BeginOverride(plane, ___controlInputs);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Airbrake", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(SpeedbrakeInput.ThrottleOverrideState __state)
    {
        try
        {
            SpeedbrakeInput.EndOverride(__state);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Airbrake", e);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, SpeedbrakeInput.ThrottleOverrideState __state)
    {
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

[HarmonyPatch(typeof(ControlSurface), nameof(ControlSurface.UpdateJobFields))]
internal static class SpeedbrakeSurfacePatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.High)]
    private static void Prefix(ControlSurface __instance, Aircraft ___aircraft, ControlInputs ___controlInputs,
        out SpeedbrakeInput.ThrottleOverrideState __state)
    {
        __state = null;
        try
        {
            __state = SpeedbrakeInput.BeginOverride(___aircraft, ___controlInputs);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Surface", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(SpeedbrakeInput.ThrottleOverrideState __state)
    {
        try
        {
            SpeedbrakeInput.EndOverride(__state);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Speedbrake.Surface", e);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, SpeedbrakeInput.ThrottleOverrideState __state)
    {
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
