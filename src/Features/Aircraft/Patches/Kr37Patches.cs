using System;
using System.Reflection;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Airframes.Domain;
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
    private static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition) =>
        player != null || definition == null || definition != Kr37Template.Definition || !(__instance.attachedUnit is Building pad) ||
        pad.definition == null || pad.definition.jsonKey != "Helipad";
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
            float gLoad = Vector3.Dot(aircraft.accel + Vector3.up * (Scalar.Pull / Scalar.G), aircraft.transform.up); // accel is already in G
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
            if (Kr37KanyukFlight.TryGet(__instance, out Kr37KanyukFlight flight))
                flight.StepFixedUpdate(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Kr37MissileFixedUpdatePatch), e);
        }
    }
}
