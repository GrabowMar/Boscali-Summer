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
