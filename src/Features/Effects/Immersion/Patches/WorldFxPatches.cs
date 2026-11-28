using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Immersion.Audio;
using BoscaliSummer.Features.Immersion.Runtime;

namespace BoscaliSummer.Features.Immersion.Patches
{
    [HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
    internal static class NearMissCrackPatch
    {
        private static void Prefix(BulletSim.Bullet __instance, out GlobalPosition __state) => __state = __instance.position;

        private static void Postfix(BulletSim.Bullet __instance, GlobalPosition __state, Transform muzzle, WeaponInfo info, Unit owner,
            bool hasCamera, GlobalPosition cameraPos)
        {
            if (!WorldFx.CrackArmed || muzzle != null || !hasCamera) return;
            NearMissCrack.Consider(__state, __instance.position, __instance.velocity, info, owner, cameraPos);
        }
    }

    [HarmonyPatch(typeof(ExplosionAudioManager.ManagedExplosion), nameof(ExplosionAudioManager.ManagedExplosion.Play))]
    internal static class ExplosionMufflePatch
    {
        private const float CanopyCutoffHz = 3200f;

        private static void Postfix(AudioSource ___audioSource, AudioLowPassFilter ___filter)
        {
            if (ImmersionManager.IsCockpitActive && ___audioSource != null)
            {
                CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
                Camera eye = cameraState != null ? cameraState.mainCamera : null;
                if (eye != null) Visuals.ExplosionFlash.Report(___audioSource.transform.position, eye.transform.position);
            }
            if (!WorldFx.MuffleArmed || !ImmersionManager.IsCockpitActive || ___audioSource == null || ___filter == null) return;
            ___audioSource.bypassEffects = false;
            ___filter.cutoffFrequency = Mathf.Min(___filter.cutoffFrequency, CanopyCutoffHz);
        }
    }

    internal static class ParkedAircraft
    {
        private static readonly ConditionalWeakTable<PilotParkedState, Aircraft> Owners = new ConditionalWeakTable<PilotParkedState, Aircraft>();
        private static readonly ConditionalWeakTable<Aircraft, object> Quiet = new ConditionalWeakTable<Aircraft, object>();
        internal static readonly Type NavLightType = AccessTools.Inner(typeof(NavLights), "NavLight");
        private static readonly FieldInfo LightsField = AccessTools.Field(typeof(NavLights), "navLights");
        private static readonly MethodInfo ToggleMethod = NavLightType != null ? AccessTools.Method(NavLightType, "Toggle") : null;

        internal static bool IsQuiet(Aircraft aircraft) => aircraft != null && Quiet.TryGetValue(aircraft, out _);

        internal static void Enter(PilotParkedState state, Aircraft aircraft)
        {
            if (aircraft == null) return;
            Owners.Remove(state);
            Owners.Add(state, aircraft);
            Quiet.Remove(aircraft);
            Quiet.Add(aircraft, aircraft);
            SetLights(aircraft, false);
            SetCrew(aircraft, false);
        }

        internal static void Leave(PilotParkedState state)
        {
            if (!Owners.TryGetValue(state, out Aircraft aircraft) || aircraft == null) return;
            Owners.Remove(state);
            if (!Quiet.Remove(aircraft)) return;
            SetCrew(aircraft, true);
            LandingGear.GearState gear = aircraft.gearState;
            SetLights(aircraft, gear == LandingGear.GearState.LockedExtended || gear == LandingGear.GearState.Extending);
        }

        private static void SetLights(Aircraft aircraft, bool on)
        {
            if (LightsField == null || ToggleMethod == null) return;
            var args = new object[] { on };
            foreach (NavLights lights in aircraft.GetComponentsInChildren<NavLights>(true))
                if (LightsField.GetValue(lights) is Array array)
                    foreach (object light in array)
                    {
                        if (light == null) continue;

                        try { ToggleMethod.Invoke(light, args); }
                        catch (TargetInvocationException) { }
                    }
        }

        private static void SetCrew(Aircraft aircraft, bool visible)
        {
            Pilot[] pilots = aircraft.pilots;
            for (int i = 0; pilots != null && i < pilots.Length; i++) if (pilots[i] != null) pilots[i].TogglePilotVisibility(visible);
        }
    }

    [HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.EnterState))]
    internal static class ParkedEnterPatch
    {
        private static void Postfix(PilotParkedState __instance, Pilot pilot)
        {
            if (WorldFx.ParkedArmed && pilot != null) ParkedAircraft.Enter(__instance, pilot.aircraft);
        }
    }

    [HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.LeaveState))]
    internal static class ParkedLeavePatch
    {
        private static void Postfix(PilotParkedState __instance) => ParkedAircraft.Leave(__instance);
    }

    [HarmonyPatch]
    internal static class ParkedNavLightPatch
    {
        private static bool Prepare() => ParkedAircraft.NavLightType != null;
        private static MethodBase TargetMethod() => AccessTools.Method(ParkedAircraft.NavLightType, "Toggle");

        private static void Prefix(ref bool enabled, Aircraft ___aircraft)
        {
            if (enabled && ParkedAircraft.IsQuiet(___aircraft)) enabled = false;
        }
    }
}
