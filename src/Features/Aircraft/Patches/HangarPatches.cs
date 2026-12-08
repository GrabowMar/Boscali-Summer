using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// Avionics rebuild of the native loadout menu: the native menu keeps running underneath, muted.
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

// Fits the tuning parts to every new preview so the native T/W readout and the TUNING page show tuned numbers.
[HarmonyPatch]
internal static class HangarPreviewPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSelectionMenuSpawnPreview;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AircraftSelectionMenu __instance)
    {
        try { HangarConsole.OnPreviewSpawned(__instance); }
        catch (Exception e) { PatchGuard.Report("Hangar.Preview", e); }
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
            if (parts.Count > 0) AircraftTuning.Apply(aircraft, parts);
        }
        catch (Exception e) { PatchGuard.Report("Tuning.Spawn", e); }
    }
}
