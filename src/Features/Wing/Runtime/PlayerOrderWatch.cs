using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Host: the game never ends an order a player gave a vehicle, so it would stand where it was sent for the rest of the
/// mission. After a rest there it is free again and the war or the game's own AI steers it. HOLD still keeps it in place.
/// </summary>
internal static class PlayerOrderWatch
{
    private const float StepS = 2f;
    private static readonly Dictionary<GroundVehicle, float> standing = new Dictionary<GroundVehicle, float>();
    private static readonly List<GroundVehicle> watched = new List<GroundVehicle>();

    public static void Install(ModuleContext ctx)
    {
        ctx.Every(StepS, Step, subsystem: "unit-control", label: "PlayerOrderWatch");
        ctx.OnTeardown(standing.Clear);
    }

    public static void Ordered(GroundVehicle vehicle) => standing[vehicle] = 0f;

    private static void Step()
    {
        if (standing.Count == 0 || GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef == null) return;
        watched.Clear();
        watched.AddRange(standing.Keys);
        foreach (GroundVehicle v in watched)
        {
            // A take-over, a hold or an order of the mission's own ends the player's order by itself.
            if (v == null || v.disabled || !v.IsServer || v.GetHoldPosition() ||
                !GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef(v))
            {
                standing.Remove(v);
                continue;
            }
            float still = v.IsSlung() || UnitControlState.IsUnitPossessed(v.persistentID) ? 0f
                : PlayerOrderRules.Standing(standing[v], v.speed, StepS);
            standing[v] = still;
            if (!PlayerOrderRules.Rejoins(still, FastMath.Distance(v.GlobalPosition(), v.GetDestination()))) continue;
            GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef(v) = false;
            standing.Remove(v);
        }
    }
}
