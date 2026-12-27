using System;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.UI;
using UnityEngine;
using BoscaliSummer.Features.Wing.Presentation.UnitControl;
using BoscaliSummer.Features.Wing.Runtime.UnitControl;

namespace BoscaliSummer.Features.Wing.Patches;

// ──────────────────────────────────────────────────────────────────────────────
// 1. GroundVehicle Burst Job & AI Suppression Patches
// ──────────────────────────────────────────────────────────────────────────────

[HarmonyPatch]
internal static class UnitControlGroundUpdateJobPatch
{
    // A vehicle released while the jobs run is restored at its next call here, so the last release leaves the patch
    // open for one more round over all vehicles.
    private const int CallsAfterRelease = 8192;

    private static int openCalls;

    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleUpdateJobFields;
    private static bool Prepare() => TargetMethod() != null;

    // Runs for every vehicle on every physics step, so no Unity null check: that one asks the engine.
    private static void Postfix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (ReferenceEquals(svc, null)) return;
        if (svc.Ground.ActiveCount > 0) openCalls = CallsAfterRelease;
        else if (openCalls == 0) return;
        else openCalls--;
        try { svc.Ground.OnUpdateJobFieldsPostfix(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundUpdateJobPatch), ex); }
    }
}

[HarmonyPatch]
internal static class UnitControlGroundApplyJobPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleApplyJobFields;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (ReferenceEquals(svc, null) || svc.Ground.ActiveCount == 0 ||
            !svc.Ground.IsControlledId(__instance.persistentID.Id)) return;
        try { svc.Ground.OnApplyJobFieldsPostfix(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundApplyJobPatch), ex); }
    }
}

[HarmonyPatch]
internal static class UnitControlGroundCheckObstaclesPatch
{
    private static MethodBase TargetMethod() => GameRefs.GroundPathingRefs.GroundVehicleCheckObstacles;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Ground.IsControlled(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundCheckObstaclesPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.StopImmediately))]
internal static class UnitControlGroundStopPatch
{
    private static bool Prefix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || svc.Ground.IsInternalCall) return true;
        try { return !svc.Ground.IsControlled(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundStopPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.StowTurrets))]
internal static class UnitControlGroundStowTurretsPatch
{
    private static bool Prefix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || svc.Ground.IsInternalCall) return true;
        try { return !svc.Ground.IsControlled(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundStowTurretsPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.LeaveRoad))]
internal static class UnitControlGroundLeaveRoadPatch
{
    private static bool Prefix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Ground.IsControlled(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundLeaveRoadPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.ReturnToRoad))]
internal static class UnitControlGroundReturnToRoadPatch
{
    private static bool Prefix(GroundVehicle __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Ground.IsControlled(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlGroundReturnToRoadPatch), ex); return true; }
    }
}

// Neutralizes non-player AI destinations from GroundVehicle, MobileArtilleryAI, RearmVehicleAI, Repairer, WreckCollector & ShipAI
[HarmonyPatch(typeof(UnitCommand), nameof(UnitCommand.SetDestination))]
internal static class UnitControlUnitCommandDestinationPatch
{
    private static bool Prefix(UnitCommand __instance, bool playerCommand)
    {
        if (playerCommand || __instance == null) return true;
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null) return true;
        try
        {
            ICommandable rawTarget = GameRefs.UnitControlRefs.UnitCommandTargetRef != null
                ? GameRefs.UnitControlRefs.UnitCommandTargetRef(__instance)
                : null;
            if (rawTarget is Unit u && u != null && u.persistentID.IsValid && svc.IsUnitPossessed(u.persistentID))
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlUnitCommandDestinationPatch), ex);
        }
        return true;
    }
}

// ──────────────────────────────────────────────────────────────────────────────
// 2. Naval ShipAI & AssaultCarrierAI Suppression Patches
// ──────────────────────────────────────────────────────────────────────────────

[HarmonyPatch]
internal static class UnitControlShipAiSteerPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.ShipAiSteer;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ShipAI __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !IsPossessedShipAi(svc, __instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlShipAiSteerPatch), ex); return true; }
    }

    internal static bool IsPossessedShipAi(UnitControlService svc, ShipAI ai)
    {
        if (ai == null || GameRefs.UnitControlRefs.ShipAiShipRef == null) return false;
        Ship ship = GameRefs.UnitControlRefs.ShipAiShipRef(ai);
        return ship != null && svc.Ships.IsControlled(ship);
    }
}

[HarmonyPatch]
internal static class UnitControlShipAiChooseTargetPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.ShipAiChooseTarget;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ShipAI __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !UnitControlShipAiSteerPatch.IsPossessedShipAi(svc, __instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlShipAiChooseTargetPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(ShipAI), nameof(ShipAI.HoldPosition))]
internal static class UnitControlShipAiHoldPositionPatch
{
    private static bool Prefix(ShipAI __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !UnitControlShipAiSteerPatch.IsPossessedShipAi(svc, __instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlShipAiHoldPositionPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlShipAiDelayedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.ShipAiDelayedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ShipAI __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !UnitControlShipAiSteerPatch.IsPossessedShipAi(svc, __instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlShipAiDelayedUpdatePatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlAssaultCarrierUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.AssaultCarrierAiUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(AssaultCarrierAI __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !UnitControlShipAiSteerPatch.IsPossessedShipAi(svc, __instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlAssaultCarrierUpdatePatch), ex); return true; }
    }
}

// ──────────────────────────────────────────────────────────────────────────────
// 3. Turret, FireControl, WeaponStation & Hit / Self-Damage Patches
// ──────────────────────────────────────────────────────────────────────────────

// Fixes 0.35 Turret.FixedUpdate line 868 NRE (aircraft.LocalSim when manual && target == null on non-aircraft units)
[HarmonyPatch]
internal static class UnitControlTurretFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Turret __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Weapons.ShouldSuppressTurretFixedUpdate(__instance, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlTurretFixedUpdatePatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlFireControlAssessmentPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.FireControlHqTargetAssessment;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(FireControl __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Weapons.ShouldSuppressFireControl(__instance, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlFireControlAssessmentPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlFireControlDistributePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.FireControlDistributeTurretTargets;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(FireControl __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Weapons.ShouldSuppressFireControl(__instance, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlFireControlDistributePatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlFireControlStrategicPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.FireControlStrategicTargetCheck;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(FireControl __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Weapons.ShouldSuppressFireControl(__instance, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlFireControlStrategicPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlFireControlPlanSalvoPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.FireControlPlanSalvo;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(FireControl __instance)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null) return true;
        try { return !svc.Weapons.ShouldSuppressFireControl(__instance, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlFireControlPlanSalvoPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class UnitControlWeaponStationFirePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationFire;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(WeaponStation __instance, Unit owner, Unit target)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || owner == null) return true;
        try { return svc.Weapons.ShouldAllowWeaponStationFire(__instance, owner, target, svc.AutonomousPointDefenseEnabled); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlWeaponStationFirePatch), ex); return true; }
    }
}

// Blocks own-hull turret self-hits on possessed units & drives surface-unit hitmarkers + hit direction
[HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
internal static class UnitControlUnitRegisterHitPatch
{
    private static bool Prefix(Unit __instance, Unit hitUnit)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || hitUnit == null) return true;
        try
        {
            if (hitUnit == __instance && __instance.persistentID.IsValid && svc.IsUnitPossessed(__instance.persistentID))
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlUnitRegisterHitPatch) + ".Prefix", ex);
        }
        return true;
    }

    private static void Postfix(Unit __instance, Unit hitUnit, Vector3 bulletVelocity)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || hitUnit == null) return;
        try
        {
            svc.ForwardHit(__instance, hitUnit, bulletVelocity);
            if (!svc.IsPossessingSurfaceUnit) return;
            Unit controlled = svc.ControlledUnit;
            if (controlled == null) return;
            if (__instance == controlled && hitUnit != controlled)
                svc.NotifyLocalHit(hitUnit, hitUnit.disabled);
            else if (hitUnit == controlled && __instance != controlled)
                svc.NotifyIncomingHitDirection(hitUnit, bulletVelocity);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlUnitRegisterHitPatch) + ".Postfix", ex);
        }
    }
}

[HarmonyPatch]
internal static class UnitControlUnitHitOnPhysicsFramePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.UnitHitOnPhysicsFrame;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Unit __instance, Unit hitUnit, ref UniTask __result)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || __instance == null || hitUnit == null) return true;
        try
        {
            if (hitUnit == __instance && __instance.persistentID.IsValid && svc.IsUnitPossessed(__instance.persistentID))
            {
                __result = UniTask.CompletedTask;
                return false;
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlUnitHitOnPhysicsFramePatch), ex);
        }
        return true;
    }
}

// ──────────────────────────────────────────────────────────────────────────────
// 4. Home Aircraft Orbit/Hover Hold Patches
// ──────────────────────────────────────────────────────────────────────────────

[HarmonyPatch]
[HarmonyAfter("com.marci.boscalisummer.module.cockpit")]
internal static class UnitControlPilotFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateFixedUpdateState;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Pilot pilot)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || pilot == null) return true;
        try
        {
            if (!svc.HomeAircraft.HoldsPilot(pilot)) return true;
            svc.HomeAircraft.ApplyHoldFixedUpdate();
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlPilotFixedUpdatePatch), ex);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class UnitControlPilotUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateUpdateState;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Pilot pilot)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || pilot == null) return true;
        try { return !svc.HomeAircraft.HoldsPilot(pilot); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlPilotUpdatePatch), ex); return true; }
    }
}

// ──────────────────────────────────────────────────────────────────────────────
// 5. Camera, GameplayUI, ExtraUiInput & HUDUnitMarker 0.35 Safety Patches
// ──────────────────────────────────────────────────────────────────────────────

// Prevents WASD (Move Longitudinal/Lateral) from kicking CameraOrbitState to freeState while possessing
[HarmonyPatch]
internal static class UnitControlCameraOrbitMovePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.CameraOrbitStateAnyMoveInput;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ref bool __result)
    {
        if (!UnitControlState.IsPossessingSurfaceUnit && !UnitControlState.IsTransitioning)
            return true;
        __result = false;
        return false;
    }
}

// Fixes 0.35 GameplayUI.ResumeGame forcing DynamicMap.Maximize() whenever CombatHUD.aircraft == null
[HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.ResumeGame))]
internal static class UnitControlGameplayUiResumePatch
{
    private static void Prefix(out bool __state)
    {
        __state = !DynamicMap.mapMaximized && (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning || OnFootState.Walking);
    }

    private static void Postfix(bool __state)
    {
        if (!__state) return;
        try
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && DynamicMap.mapMaximized && !UnitControlState.IsFireControlMapActive)
                map.Minimize();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlGameplayUiResumePatch), ex);
        }
    }
}

// Fixes 0.35 GameplayUI.CloseJoinMenu forcing DynamicMap.Maximize() whenever CombatHUD.aircraft == null
[HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.CloseJoinMenu))]
internal static class UnitControlGameplayUiCloseJoinPatch
{
    private static void Prefix(out bool __state)
    {
        __state = !DynamicMap.mapMaximized && (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning || OnFootState.Walking);
    }

    private static void Postfix(bool __state)
    {
        if (!__state) return;
        try
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && DynamicMap.mapMaximized && !UnitControlState.IsFireControlMapActive)
                map.Minimize();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlGameplayUiCloseJoinPatch), ex);
        }
    }
}

// Auto-exit possession cleanly on vanilla spawn / join-menu / faction-switch entry points
[HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.SelectAircraft))]
internal static class UnitControlGameplayUiSelectAircraftPatch
{
    private static void Prefix()
    {
        try
        {
            if (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning)
                UnitControlState.ReleaseControl("select-aircraft");
            else OnFootState.End();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlGameplayUiSelectAircraftPatch), ex);
        }
    }
}

[HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.ShowJoinMenu))]
internal static class UnitControlGameplayUiShowJoinPatch
{
    private static void Prefix()
    {
        try
        {
            if (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning)
                UnitControlState.ReleaseControl("join-menu");
            else OnFootState.End();
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlGameplayUiShowJoinPatch), ex);
        }
    }
}

[HarmonyPatch(typeof(LeaderboardMenu), nameof(LeaderboardMenu.JoinFactionCallback))]
internal static class UnitControlJoinFactionReleasePatch
{
    private static void Prefix()
    {
        try
        {
            if (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning)
                UnitControlState.ReleaseControl("join-faction");
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlJoinFactionReleasePatch), ex);
        }
    }
}

// Fixes verified 0.35 ExtraUiInput.Update NRE (lines 49/57: CombatHUD.i.aircraft.targetCam when aircraft == null && HasTargets)
// WITHOUT blocking "Map" (M) or other vanilla map hotkeys handled at lines 17-35!
[HarmonyPatch]
internal static class UnitControlExtraUiInputPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.ExtraUiInputUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix()
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && hud.aircraft == null && hud.HasTargets &&
                (UnitControlState.IsPossessingSurfaceUnit || UnitControlState.IsTransitioning))
            {
                hud.DeselectAll(false);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlExtraUiInputPatch), ex);
        }
        return true;
    }
}

// Prevents delayed Player.ShowMap(5f) popup from hijacking the screen if the player's abandoned home aircraft dies while driving
[HarmonyPatch(typeof(NuclearOption.Networking.Player), nameof(NuclearOption.Networking.Player.ShowMap))]
internal static class UnitControlPlayerShowMapPatch
{
    private static bool Prefix()
    {
        try
        {
            if (UnitControlState.IsPossessingSurfaceUnit || HomeAircraftHoldController.IsHoldingPlayerLoss || OnFootState.Active)
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlPlayerShowMapPatch), ex);
        }
        return true;
    }
}

// Prevents external SetFollowingUnit(null) (e.g., abandoned home pilot death in Pilot.ApplyDamage:379) from detaching camera while alive in surface unit
[HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SetFollowingUnit))]
internal static class UnitControlCameraFollowGuardPatch
{
    private static bool Prefix(Unit unit)
    {
        if (unit != null) return true;
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null) return true;
        // The camera stays on a lost unit's wreck for a moment before the service moves it on.
        if (svc.HoldsWreck) return false;
        if (svc.IsExiting || !svc.HasActiveSurfaceSession) return true;
        try
        {
            Unit controlled = svc.ControlledUnit;
            if (controlled != null && !controlled.disabled)
                return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlCameraFollowGuardPatch), ex);
        }
        return true;
    }
}

// The game shakes only the cockpit view; blasts and booms near a controlled unit shake its view too.
[HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.ShakeCamera))]
internal static class UnitControlCameraShakePatch
{
    private static void Postfix(float lowFreqShake)
    {
        if (lowFreqShake < 0.02f || !UnitControlState.IsPossessingSurfaceUnit) return;
        try
        {
            UnitControlPresenter presenter = UnitControlPresenter.Instance;
            if (presenter != null) presenter.Shake(lowFreqShake);
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlCameraShakePatch), ex);
        }
    }
}

// Optional KAR-inspired LoS terrain-occluded ground-marker dimming (keeps air & missiles crisp!)
[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdateVisibility))]
internal static class UnitControlHudMarkerOcclusionPatch
{
    private static void Postfix(HUDUnitMarker __instance, GlobalPosition viewPosition)
    {
        UnitControlService svc = UnitControlService.Instance;
        if (svc == null || !svc.DimOccludedGroundMarkersEnabled || !svc.IsPossessingSurfaceUnit || __instance == null)
            return;

        try
        {
            Unit markerUnit = __instance.unit;
            if (markerUnit == null || markerUnit is Aircraft || markerUnit is Missile)
                return;

            Vector3 eyePos = viewPosition.ToLocalPosition() + Vector3.up * 2f;
            bool hasLos = markerUnit.LineOfSight(eyePos, 1f);
            if (!hasLos && __instance.image != null && __instance.image.enabled)
            {
                Color c = __instance.image.color;
                if (c.a > 0.42f)
                    __instance.image.color = new Color(c.r, c.g, c.b, 0.38f);
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlHudMarkerOcclusionPatch), ex);
        }
    }
}

// Hides vanilla UnitDebug spectator bottom bar and bottom-right weapon list while UnitControl HUD is active;
// vanilla UnitDebug.Update automatically restores them once possession ends (or hides if returning to aircraft).
internal static class UnitControlUnitDebugHelper
{
    internal static void SuppressPanels(UnitDebug debug)
    {
        if (debug == null) return;
        SetInactive(GameRefs.UnitControlRefs.UnitDebugMainPanelRef, debug);
        SetInactive(GameRefs.UnitControlRefs.UnitDebugWeaponStationsPanelRef, debug);
        SetInactive(GameRefs.UnitControlRefs.UnitDebugLookAtPanelRef, debug);
    }

    private static void SetInactive(AccessTools.FieldRef<UnitDebug, GameObject> fieldRef, UnitDebug debug)
    {
        if (fieldRef == null) return;
        GameObject go = fieldRef(debug);
        if (go != null && go.activeSelf) go.SetActive(false);
    }
}

[HarmonyPatch]
internal static class UnitControlUnitDebugFollowPatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.UnitDebugOnFollowingUnitSet;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(UnitDebug __instance)
    {
        if (__instance == null) return;
        if (!UnitControlState.IsPossessingSurfaceUnit && !UnitControlState.IsTransitioning && !DroneRailState.Riding) return;
        try { UnitControlUnitDebugHelper.SuppressPanels(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(UnitControlUnitDebugFollowPatch), ex); }
    }
}

[HarmonyPatch]
internal static class UnitControlUnitDebugUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.UnitDebugUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(UnitDebug __instance)
    {
        if (__instance == null) return true;
        if (!UnitControlState.IsPossessingSurfaceUnit && !UnitControlState.IsTransitioning && !DroneRailState.Riding) return true;
        try
        {
            UnitControlUnitDebugHelper.SuppressPanels(__instance);
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report(nameof(UnitControlUnitDebugUpdatePatch), ex);
            return true;
        }
    }
}
