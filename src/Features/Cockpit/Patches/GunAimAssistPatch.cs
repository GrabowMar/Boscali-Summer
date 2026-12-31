using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

/// <summary>
/// Gun aim assist: nudges the local player's pitch and yaw towards the lead pipper when a fixed gun is already close to it;
/// strong stick input or an engaged autopilot stops it.
/// </summary>
[HarmonyPatch]
internal static class GunAimAssistPatch
{
    private const float CaptureAngle = 2f;
    private const float MaxStickBias = 0.06f;
    private const float MaxSolutionAge = 0.2f;

    private static ConfigEntry<bool> settingEntry;
    private static ConfigEntry<bool> qolEnabledEntry;
    private static ConfigEntry<bool> allowedEntry;
    private static bool settingEnabled;
    private static bool qolEnabled = true;
    private static bool allowedEnabled = true;

    internal static void BindSettings(
        ConfigEntry<bool> setting,
        ConfigEntry<bool> qolEnabledSetting,
        ConfigEntry<bool> allowedSetting)
    {
        ClearSettings();
        settingEntry = setting;
        qolEnabledEntry = qolEnabledSetting;
        allowedEntry = allowedSetting;
        if (settingEntry != null) settingEntry.SettingChanged += OnSettingsChanged;
        if (qolEnabledEntry != null) qolEnabledEntry.SettingChanged += OnSettingsChanged;
        if (allowedEntry != null) allowedEntry.SettingChanged += OnSettingsChanged;
        RefreshSettings();
    }

    internal static void ClearSettings()
    {
        if (settingEntry != null) settingEntry.SettingChanged -= OnSettingsChanged;
        if (qolEnabledEntry != null) qolEnabledEntry.SettingChanged -= OnSettingsChanged;
        if (allowedEntry != null) allowedEntry.SettingChanged -= OnSettingsChanged;
        settingEntry = null;
        qolEnabledEntry = null;
        allowedEntry = null;
        settingEnabled = false;
        qolEnabled = true;
        allowedEnabled = true;
    }

    private static void OnSettingsChanged(object sender, EventArgs e) => RefreshSettings();

    private static void RefreshSettings()
    {
        settingEnabled = settingEntry != null && settingEntry.Value;
        qolEnabled = qolEnabledEntry == null || qolEnabledEntry.Value;
        allowedEnabled = allowedEntry == null || allowedEntry.Value;
    }

    private static MethodBase TargetMethod() =>
        GameRefs.TheaterAndAiRefs.PilotPlayerStatePlayerAxisControls;

    private static bool Prepare() => TargetMethod() != null;

    // Run after PlayerAutopilotPatches so holds read unassisted stick inputs and handle disengagement first.
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Low)]
    private static void Postfix(PilotPlayerState __instance)
    {
        if (!settingEnabled || !qolEnabled || !allowedEnabled || !MissionProfile.AllowsModule("qol"))
            return;
        try
        {
            Apply(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(GunAimAssistPatch), e);
        }
    }

    private static void Apply(PilotPlayerState state)
    {
        if (!GameManager.flightControlsEnabled || GameplayUI.GameIsPaused || DynamicMap.mapMaximized ||
            RadialMenuMain.IsInUse() || InputFieldChecker.InsideInputField || FlightAccess.PilotStrength(state) < 0.2f)
            return;

        Pilot pilot = FlightAccess.PilotOf(state);
        Aircraft aircraft = pilot != null ? pilot.aircraft : null;
        if (aircraft == null || !GameManager.IsLocalAircraft(aircraft) || aircraft.disabled ||
            aircraft.cockpit == null || aircraft.cockpit.IsDetached() || aircraft.IsLanded()) return;

        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter == null || filter.IsAutoHoverEnabled()) return;
        if (CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged) return;

        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        // Only while the game's gun sight shows its lead: the crosshair and the lead pip both drawn and on screen.
        if (hud == null || hud.aircraft != aircraft || !(hud.weaponState is PhysicalHUDBoresightState sight) || sight == null ||
            !Shown(sight.boresightCrosshair) || !Shown(sight.projectedPip)) return;

        WeaponStation station = hud.GetWeaponStation();
        if (station == null || aircraft.weaponManager == null || aircraft.weaponManager.currentWeaponStation != station ||
            station.Ammo <= 0 || station.HasTurret() || station.Weapons.Count == 0 ||
            !(station.Weapons[0] is Gun gun) || gun == null) return;

        var targets = hud.GetTargetList();
        if (targets == null || targets.Count == 0) return;

        Unit target = targets[0];
        if (target == null || target.disabled || target.NetworkHQ == aircraft.NetworkHQ) return;

        // Both pipper modes share the same world-space lead. Prefer the native sight solution; fall back to AvionicsLib BallisticComputer if stale.
        Vector3 direction;
        var solution = filter.aimAssist;
        if (solution != null &&
            solution.currentTarget == target &&
            solution.accurateAimpoint is GlobalPosition aimPoint &&
            Time.timeSinceLevelLoad - solution.lastAimRequest <= MaxSolutionAge)
        {
            direction = aimPoint - gun.transform.GlobalPosition();
        }
        else if (!TrySolveLeadDirection(aircraft, station.WeaponInfo, gun, target, out direction))
        {
            return;
        }

        Vector3 forward = gun.transform.forward;
        Vector2 error = new Vector2(
            TargetCalc.GetAngleOnAxis(forward, direction, aircraft.transform.right),
            TargetCalc.GetAngleOnAxis(forward, direction, aircraft.transform.up));
        ControlInputs inputs = aircraft.GetInputs();
        float stick = Mathf.Max(Mathf.Abs(inputs.roll), Mathf.Max(Mathf.Abs(inputs.pitch), Mathf.Abs(inputs.yaw)));
        Vector2 bias = StickBias(error, stick);
        if (bias == Vector2.zero) return;
        inputs.pitch = Mathf.Clamp(inputs.pitch + bias.x, -1f, 1f);
        inputs.yaw = Mathf.Clamp(inputs.yaw + bias.y, -1f, 1f);
    }

    private static bool TrySolveLeadDirection(Aircraft aircraft, WeaponInfo info, Gun gun, Unit target, out Vector3 direction)
    {
        direction = Vector3.zero;
        if (info == null || info.muzzleVelocity <= 10f) return false;
        Vec3 shooterVel = (aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero).ToVec3();
        Vec3 targetVel = (target.rb != null ? target.rb.linearVelocity : Vector3.zero).ToVec3();
        if (!BallisticComputer.TrySolveIntercept(
                gun.transform.position.ToVec3(),
                info.muzzleVelocity,
                target.transform.position.ToVec3(),
                targetVel,
                out BallisticArcSolution arc,
                shooterVel: shooterVel,
                gravity: Scalar.Pull * Mathf.Max(info.gravMult, 0f),
                dragCoef: Mathf.Max(info.dragCoef, 0f)))
            return false;
        direction = arc.AimDirection.ToUnity();
        return direction.sqrMagnitude > 1e-6f;
    }

    private static bool Shown(MeshRenderer mark) => mark != null && mark.enabled && mark.isVisible;

    private static Vector2 StickBias(Vector2 error, float stick)
    {
        float fraction = error.magnitude / CaptureAngle;
        if (!(fraction > 0f && fraction < 1f)) return Vector2.zero;

        float release = 1f - AvEase.InverseLerp(0.15f, 0.5f, stick);
        // The pull peaks halfway into the cone and fades to zero at both ends.
        return error * (4f * MaxStickBias / CaptureAngle * (1f - fraction) * release);
    }
}
