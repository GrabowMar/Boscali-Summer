using System;
using HarmonyLib;

namespace BoscaliSummer.Features.Multiplayer.Patches;

[HarmonyPatch(typeof(GroundVehicle), nameof(GroundVehicle.OnStationaryChanged))]
internal static class StationaryVehiclePosePatch
{
    private static void Postfix(GroundVehicle __instance, bool nowStationary)
    {
        try
        {
            if (!nowStationary || GameManager.gameState != GameState.Multiplayer ||
                __instance == null || !__instance.IsServer || __instance.disabled ||
                __instance.rb == null || !__instance.rb.isKinematic) return;

            // Surface attachment refreshes startPosition, but kinematic vehicles stop sending transforms.
            // Keep the matching rotation for future spawns without dirtying the SyncVar for existing peers.
            __instance.startRotation = __instance.transform.rotation;
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(StationaryVehiclePosePatch), error);
        }
    }
}
