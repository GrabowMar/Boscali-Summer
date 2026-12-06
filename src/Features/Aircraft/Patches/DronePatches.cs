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
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(PilotPlayerState), nameof(PilotPlayerState.FixedUpdateState), new[] { typeof(Pilot) });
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
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(PilotPlayerState), nameof(PilotPlayerState.UpdateState), new[] { typeof(Pilot) });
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
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(Missile), "Steering");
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
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(ClientObjectManager), "GetSpawnHandler", new[] { typeof(int) });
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
                if (drone == null || drone.unitPrefab == null || !VanguardKeys.IsSteerable(VanguardKeys.RoleOf(drone.jsonKey)) ||
                    !drone.unitPrefab.TryGetComponent(out NetworkIdentity identity) || identity.PrefabHash != prefabHash) continue;
                __instance.RegisterPrefab(identity);
                __result = new SpawnHandler(identity);
                return null;
            }
        }
        catch (Exception error) { PatchGuard.Report("Vanguard.DronePrefabRegistration", error); }
        return __exception;
    }
}

[HarmonyPatch]
internal static class RetiredGlaiveLoadoutPatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponManager), "SpawnWeapons");
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(WeaponManager __instance, Aircraft ___aircraft)
    {
        try { GlaiveRoster.Sanitize(___aircraft, __instance); }
        catch (Exception error) { PatchGuard.Report("Vanguard.RetiredGlaiveLoadout", error); }
    }
}
