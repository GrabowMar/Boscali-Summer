using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// Add the setup tools after the native menu has populated its selectors.
[HarmonyPatch]
internal static class HangarMenuPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSelectionMenuInitialize;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AircraftSelectionMenu __instance)
    {
        try { HangarConsole.Attach(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Menu", e); }
    }
}

// First on Prefix because the Groza's preview pad depends on which aircraft is about to spawn;
// Postfix fits the tuning parts to every new preview so the native T/W readout and the TUNING page show tuned numbers.
[HarmonyPatch]
internal static class HangarPreviewPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSelectionMenuSpawnPreview;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPriority(Priority.First)]
    private static void Prefix(AircraftSelectionMenu __instance)
    {
        try { HangarConsole.PickPreview(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Pick", e); }
    }

    private static void Postfix(AircraftSelectionMenu __instance)
    {
        try { HangarConsole.OnPreviewSpawned(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Preview", e); }
    }
}

// The menu opens, and steps to another airfield, on the aircraft picked last.
[HarmonyPatch(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.Refresh))]
internal static class HangarRefreshPatch
{
    private static void Prefix(AircraftSelectionMenu __instance)
    {
        try { HangarConsole.BeginRefresh(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Airfield", e); }
    }

    private static void Finalizer() => HangarConsole.EndRefresh();
}

// Keeps the aircraft in the free part of the new screen, and turns it with the mouse.
[HarmonyPatch(typeof(CameraSelectionState), nameof(CameraSelectionState.UpdateState))]
internal static class HangarCameraPatch
{
    private static void Prefix(CameraStateManager cam)
    {
        try { HangarStage.BeforeCamera(cam); }
        catch (Exception e) { PatchGuard.Report("Hangar.Camera", e); }
    }

    private static void Postfix(CameraStateManager cam)
    {
        try { HangarStage.AfterCamera(cam); }
        catch (Exception e) { PatchGuard.Report("Hangar.Camera", e); }
    }
}

// Escape on the walk round the aircraft leads back to the aircraft screen, not out of the menu.
[HarmonyPatch(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.ReturnToMap))]
internal static class HangarLeavePatch
{
    private static bool Prefix(AircraftSelectionMenu __instance)
    {
        try { return !HangarConsole.KeepsOpen(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Leave", e); return true; }
    }
}

// The game forgets every setup when it closes.
[HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.LoadDefaults))]
internal static class HangarRecallPatch
{
    private static void Prefix(LoadoutSelector __instance)
    {
        try { HangarConsole.Recall(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Recall", e); }
    }
}

// CombatHUD binds only the local player's aircraft, right after the game decides who simulates it.
[HarmonyPatch]
internal static class TuningSpawnPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.CombatHudSetAircraft;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Aircraft aircraft)
    {
        try
        {
            if (aircraft == null || !aircraft.LocalSim || !AircraftTuning.Allowed) return;
            IReadOnlyList<string> parts = AircraftTuning.Equipped(aircraft.definition);
            if (parts.Count > 0)
            {
                AircraftTuning.Apply(aircraft, parts);
                TuningNet.Report(aircraft, parts);
            }
            if (AoaLimiterController.Live != null) AoaLimiterController.Live.OnAircraftSpawned(aircraft);
        }
        catch (Exception e) { PatchGuard.Report("Tuning.Spawn", e); }
    }
}

// PilotPlayerState.EnterState creates the GLOC component after CombatHUD.SetAircraft has already run,
// so anti-G pressure suit tuning (CGS) is applied here as soon as the local player enters the cockpit.
[HarmonyPatch]
internal static class TuningGlocPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateEnterState;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(PilotPlayerState __instance, Pilot pilot)
    {
        try
        {
            if (__instance == null || pilot == null || pilot.aircraft == null) return;
            GLOC gloc = __instance.gloc != null ? __instance.gloc : pilot.GetComponent<GLOC>();
            if (gloc != null) AircraftTuning.ApplyGlocForAircraft(pilot.aircraft, gloc);
        }
        catch (Exception e) { PatchGuard.Report("Tuning.Gloc", e); }
    }
}

// Meridian has no paint of its own on the stock aircraft, and the aircraft menu breaks on an empty list: a hired company flies in
// whatever paint the aircraft came with.
[HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.GetLiveryOptions))]
internal static class HiredPaintPatch
{
    private static void Prefix(ref string aircraftFaction)
    {
        try { if (aircraftFaction == SideNames.Pmc) aircraftFaction = null; }
        catch (Exception e) { PatchGuard.Report("Hangar.HiredPaint", e); }
    }
}
