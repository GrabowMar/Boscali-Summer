using System;
using System.Collections.Generic;
using HarmonyLib;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Patches;

/// <summary>
/// The map sends every selected vehicle to the very point clicked, where they ram each other into a heap. On the host, each
/// takes its own parking spot beside it; the first keeps the point itself.
/// </summary>
[HarmonyPatch(typeof(GroundVehicle), "UnitCommand_ProcessSetDestination")]
internal static class GroundOrderSpreadPatch
{
    private const float Near = 150f;
    private static readonly List<(float X, float Z)> taken = new List<(float X, float Z)>();

    private static void Prefix(GroundVehicle __instance, ref UnitCommand.Command command)
    {
        if (!command.FromPlayer || __instance == null || __instance.NetworkHQ == null) return;
        PlayerOrderWatch.Ordered(__instance);
        try
        {
            GlobalPosition clicked = command.position;
            taken.Clear();
            var units = __instance.NetworkHQ.factionUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (!UnitRegistry.TryGetUnit(units[i], out Unit unit) || !(unit is GroundVehicle other) || other == __instance ||
                    other.disabled || other.GetHoldPosition() ||
                    GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef == null ||
                    !GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef(other)) continue;
                GlobalPosition to = other.GetDestination();
                float dx = to.x - clicked.x, dz = to.z - clicked.z;
                if (dx * dx + dz * dz < Near * Near) taken.Add((dx, dz));
            }
            if (taken.Count == 0) return;
            GlobalPosition from = __instance.GlobalPosition();
            OrderFormation.FreeSlot(clicked.x - from.x, clicked.z - from.z, taken, out float x, out float z);
            command.position = new GlobalPosition(clicked.x + x, clicked.y, clicked.z + z);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(GroundOrderSpreadPatch), ex); }
    }
}
