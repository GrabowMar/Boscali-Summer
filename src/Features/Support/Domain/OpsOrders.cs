using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>Mode zero is the default for AI and radial calls. The panel and the host price the same order
/// before applying the owner's mastery, branch and faction modifiers. Peers never supply multipliers.</summary>
internal static class OpsOrders
{
    public const float DropSeconds = 6f;
    public const float ArmSeconds = 1.5f;
    /// <summary>Least reach of an area mission: a sector is often smaller than what a salvo or a jammer covers.</summary>
    public const float MinRadiusM = 5000f;
    /// <summary>How long an SOF team stays hidden where it stands once its job is done, waiting for the next call.</summary>
    public const float TeamHoldS = 240f;
    /// <summary>From the charge being set to the blast: a team killed in between never blows it.</summary>
    public const float ChargeFuseS = 12f;

    /// <summary>How far from where it stands a team in the field takes the next call, for the reach its helicopter has.</summary>
    public static float TeamReachM(float heliRangeM) => heliRangeM * 0.2f;

    public static bool Valid(WarOpsActionId action, byte mode) =>
        OpsDefinitions.TryGetAction(action, out _) && (mode == 0 || mode == 1 && action is not (WarOpsActionId.AsatLaunch or WarOpsActionId.DropPod));

    public static OpsActionDef Configure(OpsActionDef stock, byte mode)
    {
        if (mode == 0) return stock;
        if (!Valid(stock.ActionId, mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        OpsActionDef Alt(float cost, float duration, float cooldown, string note, float? factor = null) =>
            new OpsActionDef(stock.ActionId, stock.Family, stock.RequiredSite, stock.Label,
                cost, duration, cooldown, stock.RangeM, stock.EffectStat, stock.EffectOp, factor ?? stock.EffectFactor,
                stock.EffectTag, note, stock.MinTier, stock.Enabled, mode);
        return stock.ActionId switch
        {
            WarOpsActionId.ReconPass => Alt(10, 20, 30, "Single wide frame across footprint"),
            WarOpsActionId.MoverTracking => Alt(26, 45, 70, "Lock onto nearest moving convoy"),
            WarOpsActionId.TungstenRod => Alt(65, 25, 85, "3-rod Starfall cluster disrupts supply links", -0.15f),
            WarOpsActionId.JamRadar => Alt(12, 18, 30, "Brief pulse with double coverage"),
            WarOpsActionId.CommsBlackout => Alt(34, 20, 30, "Also cut a linked enemy sector"),
            WarOpsActionId.AdNetDown => Alt(48, 18, 30, "Cut both launch and data services"),
            WarOpsActionId.WatchPost => Alt(15, 300, 80, "Report moving patrols over a wider area"),
            WarOpsActionId.Lase => Alt(16, 150, 45, "Prioritize moving ground vehicles"),
            WarOpsActionId.Sabotage => Alt(24, 75, 80, "Cut supply routes only, spare the site", 0.30f),
            WarOpsActionId.Barrage => Alt(12, 14, 30, "Four rounds with a shorter recovery", -0.10f),
            WarOpsActionId.SmokeEmp => Alt(20, 50, 60, "Smaller, longer lasting screen"),
            WarOpsActionId.PrecisionStrike => Alt(28, 10, 50, "Strike the sector marker instead of auto-selecting"),
            _ => throw new ArgumentOutOfRangeException(nameof(stock)),
        };
    }

    public static float Radius(in OpsActionDef def, float radius)
    {
        if (def.Mode == 0) return radius;
        return def.ActionId switch
        {
            WarOpsActionId.JamRadar => radius * 2f,
            WarOpsActionId.WatchPost => radius * 1.5f,
            WarOpsActionId.SmokeEmp => radius * 0.5f,
            _ => radius,
        };
    }

    /// <summary>The area an order works on around its aim point, as the host applies it and the panel draws it.</summary>
    public static float EffectRadiusM(in OpsActionDef def, float zoneRadiusM) => Radius(def, MathF.Max(zoneRadiusM, MinRadiusM));

    /// <summary>How long a Fires mission's rounds are in the air (mean ground speed 900 m/s, guided 1100); 0 when it fires none.</summary>
    public static float FlightSeconds(WarOpsActionId action, float rangeM) => action switch
    {
        WarOpsActionId.Barrage or WarOpsActionId.SmokeEmp => Math.Clamp(rangeM / 900f, 8f, 26f),
        WarOpsActionId.PrecisionStrike => Math.Clamp(rangeM / 1100f, 8f, 26f),
        _ => 0f,
    };

    // The nearest connected enemy sector is the second node in a relay blackout. Stable id breaks distance ties.
    public static bool TryRelay(in WarSnapshotView snap, byte side, in WarZoneView origin, out WarZoneView relay)
    {
        relay = default;
        float best = float.MaxValue;
        if (snap.Links == null || snap.Zones == null) return false;
        for (int i = 0; i < snap.Links.Count; i++)
        {
            WarLinkView link = snap.Links[i];
            int other = link.ZoneA == origin.Id ? link.ZoneB : link.ZoneB == origin.Id ? link.ZoneA : 0;
            if (other == 0) continue;
            for (int j = 0; j < snap.Zones.Count; j++)
            {
                WarZoneView z = snap.Zones[j];
                if (z.Id != other || z.Owner == 0 || z.Owner == side) continue;
                float x = z.X - origin.X, d = z.Z - origin.Z, distance = x * x + d * d;
                if (distance < best || distance == best && other < relay.Id) { relay = z; best = distance; }
                break;
            }
        }
        return best < float.MaxValue;
    }

    public static bool Hostile(byte side, in WarZoneView z) => side != 0 && z.Owner != side && z.Owner != 0;
}
