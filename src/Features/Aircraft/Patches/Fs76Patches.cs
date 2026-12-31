using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>The game lets a bay store go after the store's own delay and never looks at the door. This belly panel is slower than
/// any of the game's doors, so the store waits until the panel has turned over; with the bay already open it leaves at once.</summary>
[HarmonyPatch]
internal static class Fs76BayLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.MountedMissileFire;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(MountedMissile __instance, Unit owner, out float __state)
    {
        __state = -1f;
        try
        {
            if (!(owner is Aircraft ac) || !Fs76Template.Is(ac) || !ac.TryGetComponent(out Fs76Flight flight)) return;
            __state = __instance.railDelay;
            __instance.railDelay = Mathf.Max(__state, (1f - flight.Door) * Fs76Domain.DoorSeconds);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76BayLaunchPatch), e);
        }
    }

    /// <summary>The launch has read the delay by now, and a rearm puts the next store on the same rail.</summary>
    [HarmonyPostfix]
    private static void Postfix(MountedMissile __instance, float __state)
    {
        if (__state >= 0f) __instance.railDelay = __state;
    }
}

/// <summary>The wide tail sits low: a full pull on the runway, as the game's pilot makes it, would drag it along.</summary>
[HarmonyPatch]
internal static class Fs76TailGuardPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFlyByWireFilter;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(ControlsFilter.FlyByWire __instance, Aircraft aircraft, ControlInputs inputs)
    {
        try
        {
            if (!Fs76Template.Is(aircraft) || !aircraft.gearDeployed || aircraft.radarAlt > 10f) return;
            float nose = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            inputs.pitch = Fs76Domain.TailGuard(inputs.pitch, nose, __instance.maxPitchAngularVel);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Fs76TailGuardPatch), e);
        }
    }
}
