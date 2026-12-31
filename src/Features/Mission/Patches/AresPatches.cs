using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

/// <summary>
/// The list of game patches behind ARES cheats and the live editor: god mode, no blackout, infinite fuel, orders to AI
/// aircraft, and closing the editor on pause or respawn.
/// </summary>
internal static class AresPatches
{
    internal static readonly Type[] All =
    {
        typeof(AresUnitDamagePatch), typeof(AresAircraftDamagePatch), typeof(AresShockwavePatch),
        typeof(AresGForceDamagePatch), typeof(AresWaterDamagePatch), typeof(AresBlackoutPatch), typeof(AresFuelPatch),
        typeof(AresAircraftOrderPatches), typeof(AresEditorPatches)
    };
}

[HarmonyPatch(typeof(Unit), nameof(Unit.RpcDamage))]
internal static class AresUnitDamagePatch
{
    private static bool Prefix(Unit __instance)
    {
        try { return !AresCheats.Protects(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.AresUnitDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.RpcDamage))]
internal static class AresAircraftDamagePatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try { return !AresCheats.Protects(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.AresAircraftDamage", e); return true; }
    }
}

[HarmonyPatch]
internal static class AresShockwavePatch
{
    private static bool Prepare() => GameRefs.NativeCore.UnitPartTakeShockwave != null || GameRefs.NativeCore.AeroPartTakeShockwave != null;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.UnitPartTakeShockwave != null)
            yield return GameRefs.NativeCore.UnitPartTakeShockwave;
        if (GameRefs.NativeCore.AeroPartTakeShockwave != null)
            yield return GameRefs.NativeCore.AeroPartTakeShockwave;
    }

    private static bool Prefix(UnitPart __instance)
    {
        try { return __instance == null || !AresCheats.Protects(__instance.parentUnit); }
        catch (Exception e) { PatchGuard.Report("Mission.AresShockwave", e); return true; }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeGForceDamage))]
internal static class AresGForceDamagePatch
{
    private static bool Prefix(Pilot __instance)
    {
        try
        {
            return !(AresCheats.God && AresCheats.Active && __instance != null &&
                     __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresGForceDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeWaterDamage))]
internal static class AresWaterDamagePatch
{
    private static bool Prefix(Pilot __instance)
    {
        try
        {
            return !(AresCheats.God && AresCheats.Active && __instance != null &&
                     __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresWaterDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(GLOC), nameof(GLOC.SimulateGLOC))]
internal static class AresBlackoutPatch
{
    private static bool Prefix(ref float __result)
    {
        try
        {
            if (!AresCheats.NoBlackout || !AresCheats.Active) return true;
            __result = 1f;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresBlackout", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.UseFuel))]
internal static class AresFuelPatch
{
    private static void Prefix(Aircraft __instance, ref float fuelDrawn)
    {
        try
        {
            if (AresCheats.Fuel && AresCheats.Active && __instance != null && GameManager.IsLocalAircraft(__instance))
                fuelDrawn = 0f;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresFuel", e); }
    }
}

// Orders from the live editor, slipped into the AI's own decisions: what to attack, and where to fly with nothing to attack.
[HarmonyPatch]
internal static class AresAircraftOrderPatches
{
    [HarmonyPrefix, HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.AssessHQTargets))]
    private static bool PlaneTargets(AIPilotCombatModes __instance)
    {
        try
        {
            if (!AresHost.EnRoute(__instance.aircraft)) return true;
            GameAccess.SetAiCurrentTarget(__instance, null);
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresPlaneTargets", e); return true; }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIHeloCombatState), nameof(AIHeloCombatState.AssessHQTargets))]
    private static bool HeloTargets(AIHeloCombatState __instance)
    {
        try
        {
            if (!AresHost.EnRoute(__instance.aircraft)) return true;
            GameAccess.SetAiHeloCurrentTarget(__instance, null);
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresHeloTargets", e); return true; }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.NoTarget))]
    private static bool PlaneCourse(AIPilotCombatModes __instance, bool checkMode)
    {
        try
        {
            if (!AresHost.Steer(__instance.aircraft, true, out GlobalPosition to, out float height)) return true;
            // Its own code turns to a target it has found, or home on low fuel.
            if (checkMode && (__instance.currentTarget != null || !__instance.fuelChecker.HasEnoughFuel())) return true;
            __instance.timeWithoutTarget = 0f;
            __instance.controlInputs.throttle = __instance.aircraftParameters.cruiseThrottle;
            __instance.targetVel = Vector3.zero;
            __instance.aimEffort = 0.4f;
            __instance.followTerrain = true;
            __instance.targetHeight = height;
            __instance.destination = to;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresPlaneCourse", e); return true; }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(AIHeloCombatState), nameof(AIHeloCombatState.NoTarget))]
    private static bool HeloCourse(AIHeloCombatState __instance)
    {
        try
        {
            if (!AresHost.Steer(__instance.aircraft, false, out GlobalPosition to, out float height)) return true;
            __instance.timeWithoutTarget = 0f;
            __instance.targetVel = Vector3.zero;
            __instance.destination = to;
            __instance.desiredHeight = Mathf.Max(0f, height - __instance.aircraftParameters.minimumRadarAlt);
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresHeloCourse", e); return true; }
    }

    [HarmonyPostfix, HarmonyAfter("com.marci.boscalisummer.module.wing"), HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
    private static void Attack(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
    {
        try { AresHost.ForceTarget(searcher, stationList, ref __result); }
        catch (Exception e) { PatchGuard.Report("Mission.AresAttack", e); }
    }
}

[HarmonyPatch]
internal static class AresEditorPatches
{
    // The game asks every frame whether somebody is typing. While the editor has the keyboard, its hotkeys must think so.
    [HarmonyPostfix, HarmonyPatch(typeof(InputFieldChecker), nameof(InputFieldChecker.Update))]
    private static void Typing()
    {
        if (AresEditor.OwnsKeys) InputFieldChecker.InsideInputField = true;
    }

    // A new aircraft or side means the player leaves the editor; the game moves the camera itself then.
    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.SelectAircraft))]
    private static void SelectAircraft() => Leave();

    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.ShowJoinMenu))]
    private static void JoinMenu() => Leave();

    // Pause menu and mission result. A prefix, so the game minimizes the map that ReturnCamera opens.
    // Not while the host drives a unit: pausing then must not drop the editor and the orbit of their aircraft.
    [HarmonyPrefix, HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.PauseGame))]
    private static void Pause()
    {
        try { if (AresEditor.Active != null && !AresEditor.Active.Away) AresEditor.Active.Shut(returnCamera: true); }
        catch (Exception e) { PatchGuard.Report("Mission.AresEditorPause", e); }
    }

    // CameraStateManager runs at execution order 2 and calls UpdateState + CheckOriginShift after CoreLoop.LateUpdate (order 0).
    [HarmonyPostfix, HarmonyPatch(typeof(CameraStateManager), "LateUpdate")]
    private static void AfterCamera(CameraStateManager __instance)
    {
        try { AresEditor.OnAfterCameraLateUpdate(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.AresAfterCamera", e); }
    }

    private static void Leave()
    {
        try { if (AresEditor.Active != null) AresEditor.Active.Shut(returnCamera: false); }
        catch (Exception e) { PatchGuard.Report("Mission.AresEditorLeave", e); }
    }
}
