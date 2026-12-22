using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>What a line of the staff report is about, most urgent first.</summary>
internal enum StrReportKind : byte
{
    TownAttacked,
    FallingBack,
    AttackWaits,
    Attack,
    LowSupply,
    Reserve,
}

/// <summary>One line of the staff report as plain values, so an unchanged line needs no new text.</summary>
internal readonly struct StrReportLine
{
    public readonly StrReportKind Kind;
    public readonly int FrontId;
    public readonly int ZoneId;
    public readonly int Count;
    public readonly string Detail;

    public StrReportLine(StrReportKind kind, int frontId, int zoneId = 0, int count = 0, string detail = "")
    {
        Kind = kind;
        FrontId = frontId;
        ZoneId = zoneId;
        Count = count;
        Detail = detail;
    }

    public bool Same(in StrReportLine other) =>
        Kind == other.Kind && FrontId == other.FrontId && ZoneId == other.ZoneId && Count == other.Count && Detail == other.Detail;
}

/// <summary>What the commander has to know now: one line for each front that has news, most urgent first.</summary>
internal static class StrStaffReport
{
    // Attacks stall a little below this.
    private const float LowSupply = 0.35f;
    private const float ReadyReserve = 0.5f;

    private static readonly Comparison<StrReportLine> ByUrgency = (a, b) =>
    {
        int c = ((int)a.Kind).CompareTo((int)b.Kind);
        if (c == 0) c = a.FrontId.CompareTo(b.FrontId);
        return c != 0 ? c : a.ZoneId.CompareTo(b.ZoneId);
    };

    /// <summary>Fills <paramref name="into"/> from the side's own fronts and groups.</summary>
    public static void Collect(
        in WarSnapshotView snap, byte side, List<WarFrontView> fronts, List<WarGroupView> groups, List<StrReportLine> into)
    {
        into.Clear();
        if (side == 0) return;
        if (snap.Zones != null)
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                WarZoneView z = snap.Zones[i];
                if (z.Owner == side && z.CandidateOwner != 0 && z.CandidateOwner != side && z.CaptureHoldSeconds > 0f)
                    AddTown(FrontOf(in snap, fronts, z.Id), z.Id, into);
            }

        float lowest = LowSupply;
        WarZoneView starved = default;
        int starvedFront = 0;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.IsFallbackLine || LineOf(into, f.Id) >= 0) continue;
            // A retreat that was ordered is no news.
            int back = f.Posture == WarPosture.FallBack ? 0 : CountFallingBack(groups, f.Id);
            if (back > 0) into.Add(new StrReportLine(StrReportKind.FallingBack, f.Id, count: back));
            else if (TryAttack(in snap, in f, out StrReportLine attack)) into.Add(attack);
            else if (TryZone(in snap, f.HqZoneId, out WarZoneView hq) && hq.Owner == side && hq.Supply < lowest)
            {
                lowest = hq.Supply;
                starved = hq;
                starvedFront = f.Id;
            }
        }
        if (starvedFront != 0)
            into.Add(new StrReportLine(StrReportKind.LowSupply, starvedFront, starved.Id, (int)MathF.Round(lowest * 100f)));

        int idle = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            WarGroupView g = groups[i];
            if (g.Mission == WarGroupMission.Reserve && g.Activity == WarGroupActivity.Hold && g.Readiness >= ReadyReserve &&
                StrGeneralSeatModel.IsCombatGroup(g.Template) && !StrGeneralSeatModel.HeavyLosses(in g))
                idle++;
        }
        if (idle > 0) into.Add(new StrReportLine(StrReportKind.Reserve, 0, count: idle));
        into.Sort(ByUrgency);
    }

    public static string Format(in WarSnapshotView snap, in StrReportLine line)
    {
        string front = line.FrontId > 0 ? "#" + Number(line.FrontId) + " " : string.Empty;
        string zone = StrGeneralSeatModel.ZoneName(in snap, line.ZoneId).ToUpperInvariant();
        return line.Kind switch
        {
            StrReportKind.TownAttacked =>
                front + zone + (line.Count > 1 ? " AND " + Number(line.Count - 1) + " MORE" : string.Empty) + " UNDER ATTACK",
            StrReportKind.FallingBack => front + Number(line.Count) + (line.Count == 1 ? " GROUP" : " GROUPS") + " FALLING BACK",
            StrReportKind.LowSupply => front + zone + " SUPPLY " + Number(line.Count) + "%",
            StrReportKind.Reserve => Number(line.Count) + (line.Count == 1 ? " RESERVE GROUP" : " RESERVE GROUPS") + " READY",
            _ => front + (zone.Length > 0 ? "→ " + zone + " · " : string.Empty) + line.Detail.ToUpperInvariant().Replace("->", "→"),
        };
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // A front with several towns under attack keeps one line that counts them.
    private static void AddTown(int frontId, int zoneId, List<StrReportLine> into)
    {
        int at = frontId > 0 ? LineOf(into, frontId) : -1;
        if (at < 0) into.Add(new StrReportLine(StrReportKind.TownAttacked, frontId, zoneId, 1));
        else into[at] = new StrReportLine(StrReportKind.TownAttacked, frontId, into[at].ZoneId, into[at].Count + 1);
    }

    private static bool TryAttack(in WarSnapshotView snap, in WarFrontView front, out StrReportLine line)
    {
        line = default;
        WarDirective plan = front.Directive;
        if (!plan.AllowsOffensive) return false;
        if (snap.Offensives != null)
            for (int i = 0; i < snap.Offensives.Count; i++)
            {
                WarOffensiveView o = snap.Offensives[i];
                if (o.Side != front.Side || o.FrontId != front.Id) continue;
                bool preparing = o.Phase == WarOffensivePhase.BuildUp, attacking = o.Phase == WarOffensivePhase.Attack;
                WarAttackWait wait = preparing && !front.ExecutePlan ? WarAttackWait.Paused : o.Wait;
                int target = preparing || attacking ? WarIntel.TargetZoneId(in snap, in o) : 0;
                bool taking = attacking && TryZone(in snap, target, out WarZoneView town) &&
                    town.CandidateOwner == front.Side && town.CaptureHoldSeconds > 0f;
                line = new StrReportLine(
                    (preparing || attacking) && wait is not (WarAttackWait.None or WarAttackWait.Assembling) ? StrReportKind.AttackWaits : StrReportKind.Attack,
                    front.Id,
                    target,
                    detail: taking ? "CAPTURING" : WarAttackText.Describe(o.Phase, wait, o.Assembled));
                return true;
            }

        if (!front.ExecutePlan)
            line = new StrReportLine(StrReportKind.AttackWaits, front.Id, plan.ObjectiveId, detail: WarAttackText.Paused);
        // The host says in the plan sentence why an ordered attack has not begun; the bare posture word is no news.
        else if (plan.Intent is WarIntent.Secure or WarIntent.Advance && front.PlanSentence.Length > 0 &&
                 !string.Equals(front.PlanSentence, StrGeneralSeatModel.PostureLabel(front.Posture), StringComparison.OrdinalIgnoreCase))
            line = new StrReportLine(StrReportKind.AttackWaits, front.Id, detail: front.PlanSentence);
        else return false;
        return true;
    }

    private static int CountFallingBack(List<WarGroupView> groups, int frontId)
    {
        int n = 0;
        for (int i = 0; i < groups.Count; i++)
            if (groups[i].FrontId == frontId && groups[i].Activity == WarGroupActivity.Withdraw) n++;
        return n;
    }

    private static int LineOf(List<StrReportLine> lines, int frontId)
    {
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].FrontId == frontId) return i;
        return -1;
    }

    private static bool TryZone(in WarSnapshotView snap, int zoneId, out WarZoneView zone)
    {
        if (snap.Zones != null)
            for (int i = 0; i < snap.Zones.Count; i++)
                if (snap.Zones[i].Id == zoneId) { zone = snap.Zones[i]; return true; }
        zone = default;
        return false;
    }

    // The front that holds the town: its headquarters or an end of one of its contested roads.
    private static int FrontOf(in WarSnapshotView snap, List<WarFrontView> fronts, int zoneId)
    {
        for (int i = 0; i < fronts.Count; i++)
            if (!fronts[i].IsFallbackLine && (fronts[i].HqZoneId == zoneId || Touches(in snap, fronts[i].ComponentId, zoneId)))
                return fronts[i].Id;
        return 0;
    }

    private static bool Touches(in WarSnapshotView snap, int componentId, int zoneId)
    {
        if (componentId == 0 || snap.FrontLines == null || snap.Links == null) return false;
        for (int i = 0; i < snap.FrontLines.Count; i++)
        {
            WarFrontLineView border = snap.FrontLines[i];
            if (border.ComponentId != componentId) continue;
            for (int k = 0; k < snap.Links.Count; k++)
                if ((snap.Links[k].ZoneA == zoneId || snap.Links[k].ZoneB == zoneId) && Array.IndexOf(border.LinkIds, snap.Links[k].Id) >= 0)
                    return true;
        }
        return false;
    }
}
