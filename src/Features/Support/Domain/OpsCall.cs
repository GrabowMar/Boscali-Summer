using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>What a pilot points an OPS call at.</summary>
internal enum OpsAim : byte { Place, Vehicle, Radar, AirDefence, Structure, RadarShip, Ship }

/// <summary>One mission priced for an aim point. A reason means it cannot go now.</summary>
internal readonly struct OpsQuote
{
    public readonly WarOpsActionId Action;
    public readonly string Label;
    public readonly float Cost;
    public readonly string Reason;

    public OpsQuote(WarOpsActionId action, string label, float cost, string reason)
    {
        Action = action;
        Label = label;
        Cost = cost;
        Reason = reason;
    }

    public bool Ready => Reason == null;
}

/// <summary>
/// Ranks which OPS missions suit what the pilot aims at (vehicle, radar, ship, open ground) and finds the next one that can
/// go when the call key is tapped again.
/// </summary>
internal static class OpsCall
{
    // Best mission first. The Tungsten Rod stays a deliberate release from the map.
    private static readonly WarOpsActionId[] OnPlace = { WarOpsActionId.Barrage, WarOpsActionId.WatchPost, WarOpsActionId.SmokeEmp, WarOpsActionId.JamRadar };
    private static readonly WarOpsActionId[] OnVehicle = { WarOpsActionId.Barrage, WarOpsActionId.PrecisionStrike, WarOpsActionId.Lase };
    private static readonly WarOpsActionId[] OnRadar = { WarOpsActionId.PrecisionStrike, WarOpsActionId.JamRadar, WarOpsActionId.AdNetDown, WarOpsActionId.Barrage, WarOpsActionId.Lase };
    private static readonly WarOpsActionId[] OnAirDefence = { WarOpsActionId.PrecisionStrike, WarOpsActionId.AdNetDown, WarOpsActionId.Barrage, WarOpsActionId.Lase };
    private static readonly WarOpsActionId[] OnStructure = { WarOpsActionId.PrecisionStrike, WarOpsActionId.Sabotage, WarOpsActionId.Barrage, WarOpsActionId.Lase };
    private static readonly WarOpsActionId[] OnRadarShip = { WarOpsActionId.PrecisionStrike, WarOpsActionId.JamRadar };
    private static readonly WarOpsActionId[] OnShip = { WarOpsActionId.PrecisionStrike };

    public static WarOpsActionId[] Missions(OpsAim aim) => aim switch
    {
        OpsAim.Vehicle => OnVehicle,
        OpsAim.Radar => OnRadar,
        OpsAim.AirDefence => OnAirDefence,
        OpsAim.Structure => OnStructure,
        OpsAim.RadarShip => OnRadarShip,
        OpsAim.Ship => OnShip,
        _ => OnPlace,
    };

    /// <summary>Every other round of a barrage goes for the unit the pilot marked, the rest for what stands round it.</summary>
    public static void FavourMark<T>(List<T> targets, T mark, int rounds)
    {
        for (int i = 0; i <= targets.Count && i < rounds; i += 2) targets.Insert(i, mark);
    }

    /// <summary>The next mission that can go after <paramref name="at"/>, round the list; when none can, the best one and its reason.</summary>
    public static int Next(IReadOnlyList<OpsQuote> quotes, int at)
    {
        for (int step = 1; step <= quotes.Count; step++)
        {
            int i = (at + step) % quotes.Count;
            if (quotes[i].Ready) return i;
        }
        return 0;
    }
}
