using System;
using System.Reflection;
using BepInEx.Configuration;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Services;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.QoL.Patches
{
    [HarmonyPatch]
    internal static class GunAimAssistPatch
    {
        private const float CaptureAngle = 2f;
        private const float MaxStickBias = 0.06f;
        private const float MaxSolutionAge = 0.2f;

        internal static ConfigEntry<bool> Setting { private get; set; }

        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(PilotPlayerState), "PlayerAxisControls", Type.EmptyTypes);

        private static bool Prepare() => TargetMethod() != null;

        // Let PlayerAutopilotPatches read the unassisted inputs and handle disengagement first.
        [HarmonyAfter("com.marci.boscalisummer.module.autopilot")]
        private static void Postfix(PilotPlayerState __instance)
        {
            if (Setting?.Value != true) return;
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
            if (ModuleServices.TryGet(out IPlayerAutopilot autopilot) && (autopilot.Engaged || autopilot.LandingEngaged)) return;

            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud == null || hud.aircraft != aircraft || hud.weaponState is not HUDBoresightState sight || sight == null ||
                sight.boresight == null || !sight.boresight.isActiveAndEnabled ||
                sight.projectedPosition == null || !sight.projectedPosition.isActiveAndEnabled) return;
            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
            if (!screen.Contains(sight.boresight.transform.position) || !screen.Contains(sight.projectedPosition.transform.position)) return;

            WeaponStation station = hud.GetWeaponStation();
            if (station == null || aircraft.weaponManager == null || aircraft.weaponManager.currentWeaponStation != station ||
                station.Ammo <= 0 || station.HasTurret() || station.Weapons.Count == 0 ||
                station.Weapons[0] is not Gun gun || gun == null) return;

            var targets = hud.GetTargetList();
            var solution = filter.aimAssist;
            if (targets == null || targets.Count == 0 || solution == null ||
                solution.accurateAimpoint is not GlobalPosition aimPoint ||
                Time.timeSinceLevelLoad - solution.lastAimRequest > MaxSolutionAge) return;

            Unit target = targets[0];
            if (target == null || target.disabled || target != solution.currentTarget || target.NetworkHQ == aircraft.NetworkHQ) return;

            // Both pipper modes share the same world-space lead. Fit the gun's real boresight to it.
            Vector3 direction = aimPoint - gun.transform.GlobalPosition();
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

        private static Vector2 StickBias(Vector2 error, float stick)
        {
            float fraction = error.magnitude / CaptureAngle;
            if (!(fraction > 0f && fraction < 1f)) return Vector2.zero;

            float release = 1f - Mathf.InverseLerp(0.15f, 0.5f, stick);
            // The pull peaks halfway into the cone and fades to zero at both ends.
            return error * (4f * MaxStickBias / CaptureAngle * (1f - fraction) * release);
        }
    }
}
