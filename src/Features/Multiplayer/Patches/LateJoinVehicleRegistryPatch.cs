using System;
using HarmonyLib;

namespace BoscaliSummer.Features.Multiplayer.Patches;

/// <summary>
/// Takes vehicles that were already destroyed off a late joiner's list of active units while their wrecks stay; runs on
/// clients after the game registers a unit.
/// </summary>
[HarmonyPatch(typeof(UnitRegistry), nameof(UnitRegistry.RegisterUnit))]
internal static class LateJoinVehicleRegistryPatch
{
    private static void Postfix(Unit unit)
    {
        try
        {
            // Mirage reads the initial disabled flag before StartClient registers the vehicle.
            // The registry missed that event. Remove only the new active-list entry, leaving
            // the wreck, its persistent ID and its network identity under native ownership.
            if (unit == null || !unit.disabled || !(unit is GroundVehicle) ||
                unit.Identity == null || unit.NetId == 0 || !unit.IsClientOnly) return;
            var manager = GameAccess.NetworkManagerOrNull;
            if (manager == null || manager.Client == null || !manager.Client.IsConnected ||
                !ReferenceEquals(unit.Client, manager.Client)) return;
            UnitRegistry.UnregisterUnit(unit);
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(LateJoinVehicleRegistryPatch), error);
        }
    }
}
