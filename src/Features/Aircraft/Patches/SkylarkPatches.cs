using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
    internal static class SkylarkAeroInitializePatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AeroPart __instance)
        {
            if (!MissionProfile.AllowsModule("skylark")) return;
            try
            {
                if (__instance != null && __instance.parentUnit != null && __instance.parentUnit.definition != null
                    && __instance.parentUnit.definition.jsonKey == SkylarkTemplate.Key
                    && __instance.parentUnit.TryGetComponent(out SkylarkAerodynamics aero))
                    aero.Prepare(__instance);
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkAeroInitializePatch), error); }
        }

        // As Sv78AeroInitializePatch.Postfix: the job keeps Prepare's lever arm, and game 0.35's simplified physics gets the lift node.
        private static void Postfix(AeroPart __instance)
        {
            if (__instance != null && __instance.parentUnit != null && __instance.parentUnit.definition != null
                && __instance.parentUnit.definition.jsonKey == SkylarkTemplate.Key)
                __instance.centerOfLift = Vector3.zero;
        }
    }

[HarmonyPatch]
    internal static class SkylarkSilentRunningPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitHasIRSignature;
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Unit __instance, ref bool __result)
        {
            if (!__result || !MissionProfile.AllowsModule("skylark")) return;
            try
            {
                if (__instance != null && SkylarkDrive.IsSilent(__instance)) __result = false;
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkSilentRunningPatch), error); }
        }
    }

    [HarmonyPatch]
    internal static class SkylarkBatteryFuelPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftUseFuel;
        private static bool Prepare() => TargetMethod() != null;

        [HarmonyAfter("com.marci.boscalisummer.module.mission")]
        private static bool Prefix(Aircraft __instance, float fuelDrawn, ref bool __result)
        {
            if (fuelDrawn > 0f || __instance == null || !MissionProfile.AllowsModule("skylark")) return true;
            try
            {
                if (!SkylarkDrive.IsSilent(__instance)) return true;
                __result = true;
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkBatteryFuelPatch), error);
                return true;
            }
        }
    }

[HarmonyPatch]
    internal static class SkylarkDroneCommandPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
        private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

        private static void Prefix(Aircraft ___aircraft, Vector3 __1, out SkylarkFlightMode __state)
        {
            __state = null;
            if (!MissionProfile.AllowsModule("skylark")) return;
            try
            {
                if (___aircraft != null && ___aircraft.definition != null && ___aircraft.definition.jsonKey == SkylarkTemplate.Key
                    && GameManager.IsLocalAircraft(___aircraft) && ___aircraft.TryGetComponent(out __state)) __state.CaptureCommand(__1);
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkDroneCommandPatch), error); }
        }

        private static void Postfix(SkylarkFlightMode __state)
        {
            try { if (__state != null) __state.ApplyDroneMix(); }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkDroneCommandPatch), error); }
        }
    }

[HarmonyPatch]
internal static class SkylarkModeButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    // The vanilla auto-hover button (Flight Assist hold, game wheel) switches DRONE/PLANE: DRONE already holds on its own.
    private static bool Prefix(Aircraft ___aircraft)
    {
        if (!MissionProfile.AllowsModule("skylark")) return true;
        try
        {
            if (___aircraft == null || ___aircraft.definition == null || ___aircraft.definition.jsonKey != SkylarkTemplate.Key
                || !GameManager.IsLocalAircraft(___aircraft) || !___aircraft.TryGetComponent(out SkylarkFlightMode flight)) return true;
            if (___aircraft.IsAutoHoverEnabled()) return true; // let vanilla switch off a hover the autopilot left on
            if (SkylarkControl.FansHeld) SkylarkControl.Say("MODE LOCKED: AUTOPILOT");
            else flight.Toggle();
            return false;
        }
        catch (Exception error) { PatchGuard.Report(nameof(SkylarkModeButtonPatch), error); return true; }
    }
}

[HarmonyPatch]
internal static class SkylarkGearSelfContactPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LandingGearBreakWheel;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(LandingGear __instance)
    {
        if (!MissionProfile.AllowsModule("skylark")) return true;
        try
        {
            Aircraft aircraft = __instance != null ? __instance.aircraft : null;
            if (aircraft == null || aircraft.definition == null || aircraft.definition.jsonKey != SkylarkTemplate.Key) return true;
            Collider contact = __instance.contactCollider;
            Rigidbody body = contact != null ? contact.attachedRigidbody : null;
            UnitPart part = body != null ? body.GetComponentInParent<UnitPart>() : null;
            if (part == null || part.parentUnit != aircraft || part.IsDetached()) return true;
            AircraftModule.Log?.LogInfo("[Skylark] wheel " + __instance.name + " kept: its ground line touched its own " + contact.name);
            return false;
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(SkylarkGearSelfContactPatch), error);
            return true;
        }
    }
}

[HarmonyPatch]
    internal static class SkylarkLiveryPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(UnitPart __instance)
        {
            if (!MissionProfile.AllowsModule("skylark")) return true;
            try
            {
                return __instance == null || !(__instance.parentUnit is Aircraft aircraft) || !aircraft.TryGetComponent(out SkylarkDamage _);
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkLiveryPatch), error);
                return true;
            }
        }
    }

[HarmonyPatch]
    internal static class SkylarkNozzleGaugePatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(NozzleGauge __instance, Aircraft aircraft, ref string ___sourceName, ref float ___inputRange)
        {
            if (!MissionProfile.AllowsModule("skylark") || aircraft == null || ((Unit)aircraft).definition == null || ((Unit)aircraft).definition.jsonKey != SkylarkTemplate.Key) return;
            ___sourceName = SkylarkTemplate.Key;
            ___inputRange = -90f;
            if (__instance.TryGetComponent(out SkylarkTacticalVector vector)) vector.Bind(aircraft);
        }
    }

    [HarmonyPatch]
    internal static class SkylarkNozzleCaptionPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeRefresh;
        private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.NozzleGaugeSourceName?.FieldType == typeof(string);

        private static void Postfix(NozzleGauge __instance, string ___sourceName)
        {
            if (!MissionProfile.AllowsModule("skylark") || ___sourceName != SkylarkTemplate.Key) return;
            try
            {
                if (__instance.TryGetComponent(out SkylarkTacticalVector vector)) vector.RefreshCaption();
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkNozzleCaptionPatch), error); }
        }
    }

[HarmonyPatch]
    internal static class SkylarkCoilsDryPatch
    {
        private static float nextSay;

        internal static int Refused { get; private set; }

        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunFire;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Gun __instance)
        {
            if (!MissionProfile.AllowsModule("skylark")) return true;
            try
            {
                if (__instance == null || __instance.info != SkylarkWeapons.Halberd || __instance.attachedUnit == null || !__instance.attachedUnit.LocalSim) return true;
                if (__instance.attachedUnit.TryGetComponent(out SkylarkDamage damage) && damage.NoseLost)
                {
                    Refused++;
                    return false;
                }
                SkylarkDrive drive = __instance.attachedUnit.GetComponent<SkylarkDrive>();
                if (drive == null || drive.Charge >= SkylarkDrive.Floor) return true;
                Refused++;
                if (Time.time >= nextSay && GameManager.IsLocalAircraft(__instance.attachedUnit as Aircraft))
                {
                    nextSay = Time.time + 2f;
                    SkylarkControl.Say("COILS DRY. BATTERY " + Mathf.RoundToInt(drive.Charge * 100f) + "%");
                }
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkCoilsDryPatch), error);
                return true;
            }
        }
    }
