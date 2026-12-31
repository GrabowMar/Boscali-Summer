using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Patches;

[HarmonyPatch(typeof(DynamicMap), "MapControls")]
internal static class CommsMapControlsPatch
{
    private static bool Prefix() => !CommsInput.HoldMapPan();
}

/// <summary>
/// Removes an AI aircraft that blocks the hangar when a player asks to spawn and no other hangar at that base is free; host
/// only, wing members are spared.
/// </summary>
[HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
internal static class PlayerSpawnPriorityPatch
{
    private static void Prefix(Hangar __instance, Player player, AircraftDefinition definition,
        GameObject ___spawnedObject, float ___clearDistance)
    {
        try
        {
            if (!MissionProfile.AllowsModule("player-spawn-priority") ||
                player == null || definition == null || !__instance.IsServer ||
                __instance.Disabled || __instance.Available || ___spawnedObject == null)
                return;

            Airbase airbase = __instance.parentAirbase;
            if (airbase == null || airbase.disabled || airbase.hangars == null) return;
            foreach (Hangar other in airbase.hangars)
                if (other != null && other != __instance && other.CanSpawnAircraft(definition))
                    return;

            if (Array.IndexOf(__instance.GetAvailableAircraft(), definition) < 0 ||
                !___spawnedObject.TryGetComponent(out Aircraft occupant))
                return;

            Transform spawn = __instance.GetSpawnTransform();
            float radius = Mathf.Max(___clearDistance, definition.length, definition.width,
                definition.height);
            if (spawn == null || !SpawnPriorityPolicy.CanEvict(player != null,
                occupant.Player == null,
                WingRosterState.IsMember(occupant.NetworkpersistentID.GetHashCode()),
                (occupant.transform.position - spawn.position).sqrMagnitude <= radius * radius))
                return;

            __instance.ServerObjectManager.Destroy(occupant.gameObject);
            // It is only gone at the end of the frame; LandingPadSpawnPatch must not count it.
            UnitRegistry.allAircraft.Remove(occupant);
            __instance.Networkavailable = true;
        }
        catch (Exception error)
        {
            PatchGuard.Report("PlayerSpawnPriority.TrySpawnAircraft", error);
        }
    }
}
