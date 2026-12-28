using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>What a line of the staff report is about, most urgent first.</summary>
internal enum StrReportKind : byte
{
    FallingBack,
    LowSupply,
    Reserve,
}

/// <summary>One line of the staff report as plain values, so an unchanged line needs no new text.</summary>
internal readonly struct StrReportLine
{
    public readonly StrReportKind Kind;
    public readonly int ZoneId;
    public readonly int Count;

    public StrReportLine(StrReportKind kind, int zoneId, int count)
    {
        Kind = kind;
        ZoneId = zoneId;
        Count = count;
    }

    public bool Same(in StrReportLine other) => Kind == other.Kind && ZoneId == other.ZoneId && Count == other.Count;
}

/// <summary>What the commander has to know and the objective list does not show, most urgent first.</summary>
internal static class StrStaffReport
{
    // Attacks stall a little below this.
    private const float LowSupply = 0.35f;
    private const float ReadyReserve = 0.5f;

    /// <summary>Fills <paramref name="into"/> from the side's own objectives and groups.</summary>
    public static void Collect(in WarSnapshotView snap, List<StrObjectiveRow> objectives, List<WarGroupView> groups, List<StrReportLine> into)
    {
        into.Clear();
        float lowest = LowSupply;
        int starved = 0;
        for (int i = 0; i < objectives.Count; i++)
        {
            StrObjectiveRow row = objectives[i];
            int town = row.View.ZoneId, back = 0;
            // A retreat that was ordered is no news.
            for (int k = 0; k < groups.Count && row.State != WarObjectiveState.Withdrawing; k++)
                if (groups[k].TargetZoneId == town && groups[k].Activity == WarGroupActivity.Withdraw) back++;
            if (back > 0) into.Add(new StrReportLine(StrReportKind.FallingBack, town, back));
            if (WarMapRoute.TryZone(in snap, town, out WarZoneView zone) && zone.Owner == row.View.Side && zone.Supply < lowest)
            {
                lowest = zone.Supply;
                starved = town;
            }
        }
        if (starved != 0) into.Add(new StrReportLine(StrReportKind.LowSupply, starved, (int)MathF.Round(lowest * 100f)));

        int idle = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            WarGroupView g = groups[i];
            if (g.Mission == WarGroupMission.Reserve && g.Activity == WarGroupActivity.Hold && g.Readiness >= ReadyReserve &&
                StrGeneralSeatModel.IsCombatGroup(g.Template) && !StrGeneralSeatModel.HeavyLosses(in g))
                idle++;
        }
        if (idle > 0) into.Add(new StrReportLine(StrReportKind.Reserve, 0, idle));
    }

    public static string Format(in WarSnapshotView snap, in StrReportLine line)
    {
        string town = StrGeneralSeatModel.ZoneName(in snap, line.ZoneId).ToUpperInvariant();
        return line.Kind switch
        {
            StrReportKind.FallingBack => town + " · " + Number(line.Count) + (line.Count == 1 ? " GROUP" : " GROUPS") + " FALLING BACK",
            StrReportKind.LowSupply => town + " · SUPPLY " + Number(line.Count) + "%",
            _ => Number(line.Count) + (line.Count == 1 ? " RESERVE GROUP" : " RESERVE GROUPS") + " READY",
        };
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
