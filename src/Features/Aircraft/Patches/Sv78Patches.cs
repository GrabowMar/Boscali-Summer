using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>Opens the SV-78 tiltrotor's cabin doors just before mounted troops are dropped from it.</summary>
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
            if (Sv78Template.Is(ac) && ac.TryGetComponent(out Sv78DoorAndHoistOps ops) && ops != null)
                ops.EnsureDoorsOpenForInsertion();
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78DoorAutoOpenPatch), ex); }
    }
}

// GHOST runs the jammer while another countermeasure is selected: its redraw must not take over the HUD readout.
[HarmonyPatch(typeof(RadarJammer), nameof(RadarJammer.UpdateHUD))]
internal static class Sv78GhostHudPatch
{
    [HarmonyPrefix]
    private static bool Prefix(RadarJammer __instance, bool __runOriginal)
    {
        try
        {
            Aircraft ac = __instance.aircraft;
            if (!__runOriginal || ac == null || !Sv78Template.Is(ac) || AircraftReadout.ActiveCountermeasure(ac) == __instance) return __runOriginal;
            AudioSource sound = __instance.dischargeSource; // the skipped redraw also stops the jammer's sound
            if (sound != null && sound.isPlaying && Time.timeSinceLevelLoad - __instance.lastActivated > 0.05f) sound.enabled = false;
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Sv78GhostHudPatch), ex); }
        return __runOriginal;
    }
}
