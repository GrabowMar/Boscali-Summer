using System.Reflection;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using Mirage;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]

[HarmonyAfter("com.marci.boscalisummer.module.cockpit")]
internal static class DronePilotAxesPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateFixedUpdateState;
    private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

    private static bool Prefix(Pilot pilot)
    {
        DronePilot station = DronePilot.Active;
        if (station == null || !station.Holds(pilot)) return true;
        try { station.HoldAircraft(); return false; }
        catch (Exception error) { PatchGuard.Report(nameof(DronePilotAxesPatch), error); station.Release(); return true; }
    }
}

[HarmonyPatch]
internal static class DronePilotActionsPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateUpdateState;
    private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

    private static bool Prefix(Pilot pilot)
    {
        DronePilot station = DronePilot.Active;
        return station == null || !station.Holds(pilot);
    }
}

[HarmonyPatch]
internal static class DronePilotSteeringPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileSteering;
    private static bool Prepare() => TargetMethod() != null && DronePilot.Supported;

    private static bool Prefix(Missile __instance, ref Vector3 ___inputs, ref Vector3 ___localAngularVel)
    {
        try { return !DronePilot.ApplySteering(__instance, ref ___inputs, ref ___localAngularVel); }
        catch (Exception error) { PatchGuard.Report(nameof(DronePilotSteeringPatch), error); return true; }
    }
}

/// <summary>
/// Lets a client spawn Vanguard drones the game has not registered: when the network finds no prefab for the hash, it
/// registers the drone or drone airframe and returns its handler.
/// </summary>
[HarmonyPatch]
internal static class DronePrefabRegistrationPatch
{
    private static MethodBase TargetMethod() => GameRefs.MirageRefs.ClientObjectManagerGetSpawnHandler;
    private static bool Prepare() => TargetMethod() != null;

    private static Exception Finalizer(ClientObjectManager __instance, int prefabHash, ref SpawnHandler __result, Exception __exception)
    {
        if (__exception is not SpawnObjectException || prefabHash == 0) return __exception;
        try
        {
            if (DroneAirframeTemplate.TryRegisterPrefab(__instance, prefabHash, out __result)) return null;
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (encyclopedia == null) return __exception;
            foreach (MissileDefinition drone in encyclopedia.missiles)
            {
                if (drone == null || drone.unitPrefab == null) continue;
                VanguardRole role = VanguardKeys.RoleOf(drone.jsonKey);
                if (!VanguardKeys.IsSteerable(role) && role != VanguardRole.Dispenser && role != VanguardRole.Swarm) continue;
                if (!drone.unitPrefab.TryGetComponent(out NetworkIdentity identity) || identity.PrefabHash != prefabHash) continue;
                __instance.RegisterPrefab(identity);
                __result = new SpawnHandler(identity);
                return null;
            }
        }
        catch (Exception error) { PatchGuard.Report("Vanguard.DronePrefabRegistration", error); }
        return __exception;
    }
}

// A drone flying as its airframe rides parked inside it: no thrust, steering or collision checks of its own.
[HarmonyPatch]
internal static class DroneParkedMissilePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Missile __instance) => !DroneAirframe.Parked(__instance);
}

// Nobody is aboard a drone airframe: Eject hands the drone back to its own flight instead.
[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
internal static class DroneAirframeEjectPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        if (!DroneAirframe.Is(__instance)) return true;
        try
        {
            DronePilot station = DronePilot.Active;
            if (station != null && DroneAirframeView.Frame == __instance) station.RequestReturn();
        }
        catch (Exception error) { PatchGuard.Report(nameof(DroneAirframeEjectPatch), error); }
        return false;
    }
}

// Drone airframes have no Player owner, so GameManager.IsLocalAircraft returns false; suppress vanilla
// 3rd-person orbit/chase WASD free-cam detach while flying a linked drone airframe.
[HarmonyPatch]
internal static class DroneAirframeOrbitMovePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.CameraOrbitStateAnyMoveInput;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ref bool __result)
    {
        if (DroneAirframeView.Frame == null) return true;
        __result = false;
        return false;
    }
}

[HarmonyPatch]
internal static class DroneAirframeChaseMovePatch
{
    private static MethodBase TargetMethod() => GameRefs.UnitControlRefs.CameraChaseStateAnyMoveInput;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ref bool __result)
    {
        if (DroneAirframeView.Frame == null) return true;
        __result = false;
        return false;
    }
}
