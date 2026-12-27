using System;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// Upright it is 10.5 m tall and it cannot taxi: a hangar puts it on the apron in front of its door, on its feet. A landing pad has room above it.
[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
internal static class Qv7ApronSpawnPatch
{
    [HarmonyPrefix]
    private static void Prefix(GameObject prefab, Hangar spawningHangar, ref Quaternion rotation, ref GlobalPosition globalPosition)
    {
        try
        {
            AircraftDefinition definition = Qv7Template.Definition;
            if (definition == null || prefab != definition.unitPrefab || spawningHangar == null) return;
            // Whether the caller has already turned it by restRotation is told by where the nose points.
            bool standing = (rotation * Vector3.forward).y > .7f;
            Vector3 ahead = Vector3.ProjectOnPlane(standing ? rotation * Vector3.down : rotation * Vector3.forward, Vector3.up).normalized;
            if (!standing) rotation = Quaternion.LookRotation(ahead, Vector3.up) * Quaternion.Euler(definition.restRotation);
            if (!(spawningHangar.attachedUnit is Building pad) || pad.definition == null || pad.definition.jsonKey != "Helipad")
                globalPosition += ahead * Qv7Domain.ApronM;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Qv7ApronSpawnPatch), e);
        }
    }
}

// Upright, a store would fall along the open doors: the bay lets go in level flight only. Launches of other peers were checked where they were made.
[HarmonyPatch]
internal static class Qv7BayReleasePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Unit owner)
    {
        try
        {
            if (!(owner is Aircraft aircraft) || !aircraft.LocalSim || !Qv7Template.Is(aircraft) ||
                !aircraft.TryGetComponent(out Qv7Flight flight) || Qv7Domain.MayRelease(flight.Phase, flight.NoseDeg, flight.BankDeg)) return true;
            if (SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.aircraft == aircraft)
                SceneSingleton<AircraftActionsReport>.i.ReportText("BAY LOCKED: LEVEL FLIGHT ONLY", 3f);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Qv7BayReleasePatch), e);
            return true;
        }
    }
}
