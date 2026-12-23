using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// The long airframe overlaps both doors of the small fighter shelter. Use the apron
// beyond its exit, keeping the native hangar reservation, owner and network spawn.
[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
internal static class Kr37ShelterSpawnPatch
{
    [HarmonyPrefix]
    private static void Prefix(GameObject prefab, Hangar spawningHangar, Quaternion rotation, ref GlobalPosition globalPosition)
    {
        try
        {
            AircraftDefinition definition = Kr37Template.Definition;
            if (definition == null || prefab != definition.unitPrefab || !Kr37Propulsion.IsShelter(spawningHangar)) return;

            // Clear the open door and the tail before the first physics step.
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up).normalized;
            globalPosition += forward * Kr37Propulsion.ShelterApronM;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37ShelterSpawnPatch), e);
        }
    }
}

// An AI pilot rolls off a landing pad instead of rising from it, and the stores under the long jet break on the pad's edge.
// Its order goes to the next hangar; a player can still lift off from there.
[HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
internal static class Kr37PadSpawnPatch
{
    private static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition)
    {
        if (player != null || definition != Kr37Template.Definition || definition == null || __instance.parentAirbase == null) return true;
        foreach (Airbase.VerticalLandingPoint spot in __instance.parentAirbase.verticalLandingPoints)
            if (FastMath.InRange(spot.point.position, __instance.spawnTransform.position, 20f)) return false;
        return true;
    }
}

[HarmonyPatch]
internal static class Kr37AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Kr37Template.Is(ac)) return;
            Kr37Template.PrepareAeroPart(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37AeroInitializePatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Kr37SetComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !Kr37Template.Is(__instance)) return;
            if (__instance.TryGetComponent(out Kr37CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37SetComplexPhysicsPatch), e);
        }
    }
}

// Loadout stores spawn after the airframe; without this a drop tank or bay missile collides with the hull and snaps its joints.
[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
internal static class Kr37SpawnWeaponsPatch
{
    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !Kr37Template.Is(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Kr37CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37SpawnWeaponsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Kr37NozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(NozzleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Kr37Template.Is(aircraft)) return;
            GameRefs.AircraftRefs.NozzleGaugeSourceName?.SetValue(__instance, aircraft.gameObject.name);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37NozzleGaugePatch), e);
        }
    }
}

// The 3D HUD's gauge looks for the donor's part name and stood still at "NOZZLE 0" on every VTOL of the mod.
[HarmonyPatch(typeof(PhysicalNozzleGauge), nameof(PhysicalNozzleGauge.Initialize))]
internal static class NozzleGauge3dPatch
{
    private static void Postfix(Aircraft aircraft, ref INozzleGauge ___system, ref float ___inputRange)
    {
        if (___system != null || aircraft == null || !aircraft.TryGetComponent(out INozzleGauge nozzles)) return;
        ___system = nozzles;
        if (!Kr37Template.Is(aircraft)) ___inputRange = -90f; // the Rosomakha keeps its donor's nozzles
    }
}

[HarmonyPatch]
internal static class Kr37LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Kr37Template.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Kr37Template.Is(ac))
                return true;
            if (ac.TryGetComponent(out Kr37LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37LiveryPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Kr37TakeoffButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft != null;

    private static bool Prefix(ControlsFilter __instance, Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !Kr37Template.Is(___aircraft) || !GameManager.IsLocalAircraft(___aircraft) ||
                ___aircraft.IsAutoHoverEnabled() || (__instance.HasAutoHover() && !___aircraft.IsLanded()) ||
                !___aircraft.TryGetComponent(out Kr37Propulsion propulsion)) return true;
            propulsion.ToggleVectoring();
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Kr37TakeoffButtonPatch), ex); return true; }
    }
}

[HarmonyPatch]
internal static class Kr37FlightCommandPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft != null;

    private static void Prefix(Aircraft ___aircraft, Vector3 rawInputs)
    {
        try
        {
            // Runs for every aircraft's controls; skip the component lookup while no KR-37 is alive.
            if (Kr37Net.Active.Count > 0 && ___aircraft != null && ___aircraft.TryGetComponent(out Kr37Propulsion propulsion))
                propulsion.CaptureCommand(rawInputs);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(Kr37FlightCommandPatch), ex); }
    }
}

[HarmonyPatch]
internal static class Kr37SwivelDuctFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.SwivelFixedUpdate;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(SwivelDuctSystem __instance)
    {
        try
        {
            if (__instance == null || !Kr37Propulsion.Swivels.TryGetValue(__instance, out Kr37Propulsion prop) || prop == null) return true;
            prop.DriveFixedUpdate(__instance);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37SwivelDuctFixedUpdatePatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Kr37TurbojetFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurbojetFixedUpdate;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Turbojet __instance)
    {
        try
        {
            if (__instance != null) Kr37Propulsion.EnforceHoverAfterburnerLockout(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37TurbojetFixedUpdatePatch), e);
        }
    }
}

// Missiles leave through LaunchMount; WeaponStation.Fire only serves guns and stores with no fire interval.
[HarmonyPatch]
internal static class Kr37DorsalLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(WeaponStation __instance, Unit owner)
    {
        try
        {
            // Only for the player at the controls: other peers replay a launch its pilot already passed, and the AI
            // knows nothing of the limits and would silently lose its shots.
            if (__instance == null || !(owner is Aircraft aircraft) || !aircraft.LocalSim || aircraft.Player == null ||
                !Kr37Template.Is(aircraft))
                return true;
            if (__instance.WeaponInfo == null || __instance.WeaponInfo.shortName != "KRD-9")
                return true;

            float soundSpeed = Mathf.Max(295f, LevelInfo.GetSpeedOfSound(aircraft.transform.position.GlobalY()));
            float mach = aircraft.speed / soundSpeed;
            float gLoad = Vector3.Dot(aircraft.accel + Vector3.up, aircraft.transform.up); // accel is already in G
            Kr37Propulsion prop = aircraft.GetComponent<Kr37Propulsion>();
            bool hovering = aircraft.IsAutoHoverEnabled() || (prop != null && prop.NozzleAngleDeg >= 65f && aircraft.speed < 45f);

            bool ok = Kr37Domain.CanLaunchDorsalKrd9(mach, gLoad, hovering, out string reason);
            if (aircraft.TryGetComponent(out Kr37ArmamentState arm) && arm != null)
                arm.SetLastDorsalBlockReason(reason);

            if (!ok && SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.aircraft == aircraft)
                SceneSingleton<AircraftActionsReport>.i.ReportText("KRD-9 DORSAL LAUNCH BLOCKED: " + reason, 3f);

            return ok;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37DorsalLaunchPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Kr37MissileFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileFixedUpdate;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(Missile __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance.TryGetComponent(out Kr37KanyukFlight flight) && flight != null)
                flight.StepFixedUpdate(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37MissileFixedUpdatePatch), e);
        }
    }
}

// The KR-37's Turbojets sit on child objects of the engine parts. StatusDisplay.Initialize subscribes only part objects and
// damageables, so engine failures never reached the HUD: no failure text, lamp or audio callout.
[HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
internal static class Kr37StatusInitializePatch
{
    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (!Kr37Template.Is(aircraft)) return;
            foreach (UnitPart part in aircraft.partLookup)
            {
                if (part == null) continue;
                foreach (IReportDamage reporter in part.GetComponentsInChildren<IReportDamage>(true))
                {
                    if (reporter is not Component component || component.GetComponentInParent<UnitPart>(true) != part ||
                        __instance.damageReporters.Contains(reporter)) continue;
                    reporter.onReportDamage += __instance.StatusDisplay_OnReportDamage;
                    __instance.damageReporters.Add(reporter); // StatusDisplay.OnDestroy unsubscribes everything in this list
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37StatusInitializePatch), e);
        }
    }
}

// The display switches itself off 10 s after spawn, which strands queued audio callouts, and a failure inside an engine
// need not damage any part. Bring it up on a failure report, as stock does after the first part damage (DisplayDamage).
[HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.StatusDisplay_OnReportDamage))]
internal static class Kr37StatusReportPatch
{
    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (Kr37Template.Is(__instance.aircraft)) __instance.DisplayDamage();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37StatusReportPatch), e);
        }
    }
}
