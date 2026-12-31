using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// Keeps the HC-90 Albatross welded to one simplePhysics Rigidbody (matching KY-44 Groza)
/// so PhysX never splits 54 AeroParts into separate Rigidbodies that snap bridge trusses or dive,
/// and shields donor QuadVTOL1 WingAngleGauge UI widgets from null TiltWingController lookups.
/// </summary>
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
internal static class Hc90PhysicsLodPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try
        {
            if (!Hc90Template.Is(__instance)) return true;
            __instance.simplePhysics = true;
            Rigidbody rb = __instance.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.mass = Hc90Domain.EmptyMassKg;
                rb.ResetCenterOfMass();
                rb.ResetInertiaTensor();
            }
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90PhysicsLodPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Hc90SimplePhysicsBreakGuardPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartHasSimplePhysics;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(AeroPart __instance, ref bool __result)
    {
        try
        {
            if (__instance == null || !Hc90Template.Is(__instance.parentUnit as Aircraft)) return true;
            __result = false;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90SimplePhysicsBreakGuardPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Hc90ParentDetachPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnParentDetach;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(AeroPart __instance, ref bool ___simplePhysics, out bool __state)
    {
        __state = false;
        try
        {
            if (!___simplePhysics || __instance == null || !Hc90Template.Is(__instance.parentUnit as Aircraft)) return;
            ___simplePhysics = false;
            __state = true;
        }
        catch (Exception e) { PatchGuard.Report(nameof(Hc90ParentDetachPatch), e); }
    }

    private static void Finalizer(ref bool ___simplePhysics, bool __state)
    {
        if (__state) ___simplePhysics = true;
    }
}

[HarmonyPatch]
internal static class Hc90ShockwaveBreakGuardPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartTakeShockwave;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(AeroPart __instance, ref bool ___simplePhysics, out bool __state)
    {
        __state = false;
        try
        {
            if (!___simplePhysics || __instance == null || !Hc90Template.Is(__instance.parentUnit as Aircraft)) return;
            ___simplePhysics = false;
            __state = true;
        }
        catch (Exception e) { PatchGuard.Report(nameof(Hc90ShockwaveBreakGuardPatch), e); }
    }

    private static void Finalizer(ref bool ___simplePhysics, bool __state)
    {
        if (__state) ___simplePhysics = true;
    }
}

/// <summary>
/// UnitPart.ModifyMass (fuel drain/refuel) writes a single part's mass onto the shared simplePhysics body.
/// Pin HC-90 back to EmptyMassKg matching Hc90PhysicsLodPatch and Hc90Domain.TotalPartMassKg.
/// </summary>
[HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
internal static class Hc90MassPatch
{
    private static void Postfix(UnitPart __instance)
    {
        try
        {
            if (__instance == null || !Hc90Template.Is(__instance.parentUnit as Aircraft)) return;
            Rigidbody body = __instance.rb;
            if (body != null && body == __instance.parentUnit.rb)
                body.mass = Hc90Domain.EmptyMassKg;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90MassPatch), e);
        }
    }
}

/// <summary>The game's launchers fire whatever stands in front of them; the HC-90's hold their round while its own rotor does.</summary>
[HarmonyPatch(typeof(MissileLauncher), nameof(MissileLauncher.Fire))]
internal static class Hc90LaunchInterlockPatch
{
    private static bool Prefix(MissileLauncher __instance, Unit owner)
    {
        try
        {
            if (owner is not Aircraft ship || !ship.LocalSim || !Hc90Template.Is(ship) || !ship.TryGetComponent(out Hc90Flight flight)) return true;
            Transform[] cells = __instance.launchTransforms;
            Transform rail = cells != null && cells.Length > 0 ? cells[0] : __instance.launchTransform;
            return rail == null || !flight.RotorAhead(rail.position, rail.forward);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90LaunchInterlockPatch), e);
            return true;
        }
    }
}

/// <summary>Air-starts the 180 m x 178 m HC-90 safely above the airbase instead of spawning inside a hangar.</summary>
[HarmonyPatch(typeof(Hangar), "SpawnAircraft")]
internal static class Hc90HangarAirStartPatch
{
    [HarmonyAfter("com.marci.boscalisummer.module.mission")]
    private static bool Prefix(
        Hangar __instance,
        NuclearOption.Networking.Player player,
        AircraftDefinition definition,
        Loadout loadout,
        float fuelLevel,
        LiveryKey livery,
        Transform ___spawnTransform,
        ref GameObject ___spawnedObject,
        bool __runOriginal)
    {
        try
        {
            if (!__runOriginal || __instance == null || definition == null || definition.jsonKey != Hc90Template.Key)
                return true;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null) return true;

            Transform at = ___spawnTransform != null ? ___spawnTransform : __instance.transform;
            Vector3 forward = Vector3.ProjectOnPlane(at.forward, Vector3.up);
            Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward, Vector3.up);

            GlobalPosition spawnGlobal = at.GlobalPosition();
            spawnGlobal.y = Mathf.Max(spawnGlobal.y, 0f) + Hc90Domain.AirStartHeightM;
            if (player != null && player.IsLocalPlayer && FloatingOrigin.Instance != null)
                FloatingOrigin.Instance.OriginShift(spawnGlobal.ToLocalPosition());

            FactionHQ hq = __instance.attachedUnit != null ? __instance.attachedUnit.NetworkHQ : null;
            Aircraft aircraft = spawner.SpawnAircraft(
                player, definition.unitPrefab, loadout, fuelLevel, livery,
                spawnGlobal, rotation, rotation * Vector3.forward * Hc90Domain.AirStartSpeedMs,
                null, hq, null, 1f, 0.5f);
            if (aircraft == null) return false;
            if (loadout == null && aircraft.weaponManager != null)
                aircraft.Networkloadout = aircraft.weaponManager.SelectAIAircraftWeapons(__instance.parentAirbase);
            ___spawnedObject = aircraft.gameObject;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90HangarAirStartPatch), e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(WingAngleGauge), nameof(WingAngleGauge.Initialize))]
internal static class Hc90WingAngleGaugeInitPatch
{
    private static bool Prefix(WingAngleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Hc90Template.Is(aircraft)) return true;
            if (aircraft.gameObject.GetComponent<IWingAngleGauge>() == null)
            {
                __instance.enabled = false;
                __instance.gameObject.SetActive(false);
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90WingAngleGaugeInitPatch), e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(WingAngleGauge), nameof(WingAngleGauge.Refresh))]
internal static class Hc90WingAngleGaugeRefreshPatch
{
    // Null-only guard: avoids NRE when a gauge initialized without an IWingAngleGauge (no-op for valid gauges).
    private static bool Prefix(IWingAngleGauge ___wingAngleInterface) => ___wingAngleInterface != null;
}

[HarmonyPatch(typeof(PhysicalWingAngleGauge), nameof(PhysicalWingAngleGauge.Initialize))]
internal static class Hc90PhysicalWingAngleGaugePatch
{
    private static void Postfix(PhysicalWingAngleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (Hc90Template.Is(aircraft) && __instance != null)
                __instance.gameObject.SetActive(false);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90PhysicalWingAngleGaugePatch), e);
        }
    }
}

[HarmonyPatch(typeof(StatusGauges), nameof(StatusGauges.Refresh))]
internal static class Hc90StatusGaugesRefreshPatch
{
    // Null-only guard: avoids NRE when StatusGauges refreshes before an IRSource is bound.
    private static bool Prefix(IRSource ___irSource) => ___irSource != null;
}

/// <summary>Puts the ship's fixed turrets on the station list, which the game rebuilds from the loadout.</summary>
[HarmonyPatch(typeof(WeaponManager), "OrganizeWeaponStations")]
internal static class Hc90TurretPatch
{
    private static void Prefix(WeaponManager __instance)
    {
        try
        {
            if (Hc90Template.Is(__instance.aircraft)) Hc90Weapons.Register(__instance.aircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hc90TurretPatch), e);
        }
    }
}
