using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

// Lightest first: only something heavier than the last line is worth a new one.
internal enum GroupReportKind : byte { None, Contact, HeavyLosses, FallingBack, TownAttacked, Lost }

internal readonly struct GroupReport
{
    public readonly GroupReportKind Kind;
    public readonly string Name;
    public readonly int Alive;
    public readonly float X, Z;

    public GroupReport(GroupReportKind kind, string name, int alive, float x, float z)
    {
        Kind = kind;
        Name = name;
        Alive = alive;
        X = x;
        Z = z;
    }

    /// <param name="place">The town nearest to the report; for a town, the town itself.</param>
    public string Line(string place)
    {
        string left = Alive.ToString(CultureInfo.InvariantCulture);
        return Kind switch
        {
            GroupReportKind.TownAttacked => "COMMAND: " + place + " is under attack.",
            GroupReportKind.Lost => "COMMAND: Lost contact with " + Name + " near " + place + ".",
            GroupReportKind.Contact => Name.ToUpperInvariant() + ": Contact near " + place + ".",
            GroupReportKind.HeavyLosses => Name.ToUpperInvariant() + ": Heavy losses near " + place + ". " + left + " left.",
            _ => Name.ToUpperInvariant() + ": Falling back near " + place + ". " + left + " left.",
        };
    }
}

/// <summary>
/// Turns what the map shows of a side's own groups and towns into radio lines: one a minute for each group or town,
/// one every eight seconds in all, the heaviest first. News that is no longer true is dropped, not sent late.
/// </summary>
internal sealed class GroupReports
{
    public const float SourceGapS = 60f;
    public const float LineGapS = 8f;

    private sealed class Source
    {
        public string Name;
        public float X, Z, BusyAt, SaidAt = float.NegativeInfinity;
        public int Alive, AliveTold, Pass;
        public int[] UnitIds;
        public GroupReportKind Now, Told;
    }

    // Groups by their id, towns by minus their id.
    private readonly Dictionary<int, Source> sources = new Dictionary<int, Source>(96);
    private readonly List<int> gone = new List<int>(8);
    private float saidAt = float.NegativeInfinity;
    private int pass;

    public void Reset()
    {
        sources.Clear();
        saidAt = float.NegativeInfinity;
    }

    public void Group(in WarGroupView g)
    {
        Source s = See(g.Id, g.AliveCount <= 0 ? GroupReportKind.None : g.Activity switch
        {
            WarGroupActivity.Withdraw => GroupReportKind.FallingBack,
            WarGroupActivity.Fight or WarGroupActivity.Assault => GroupReportKind.Contact,
            _ => GroupReportKind.None,
        });
        s.Name = g.Name;
        s.Alive = g.AliveCount;
        s.AliveTold = Math.Max(s.AliveTold, s.Alive);
        if (s.Alive <= 0) return;
        s.X = g.X;
        s.Z = g.Z;
        s.UnitIds = g.UnitIds;
    }

    public void Town(in WarZoneView z)
    {
        bool attacked = z.CandidateOwner != z.Owner && z.CaptureHoldSeconds > 0f;
        Source s = See(-z.Id, attacked ? GroupReportKind.TownAttacked : GroupReportKind.None);
        s.X = z.X;
        s.Z = z.Z;
    }

    private Source See(int key, GroupReportKind now)
    {
        // What already goes on at first sight is not news.
        if (!sources.TryGetValue(key, out Source s)) sources[key] = s = new Source { Told = now };
        s.Now = now;
        s.Pass = pass;
        return s;
    }

    /// <summary>Call once after all own groups and towns were passed in.</summary>
    public bool TryTake(float now, out GroupReport report)
    {
        report = default;
        Source pick = null;
        int pickKey = 0;
        GroupReportKind kind = GroupReportKind.None;
        gone.Clear();
        foreach (KeyValuePair<int, Source> entry in sources)
        {
            Source s = entry.Value;
            if (s.Pass != pass && s.Now != GroupReportKind.Lost)
            {
                if (entry.Key < 0 || s.AliveTold == 0 || Merged(s)) { gone.Add(entry.Key); continue; }
                s.Now = GroupReportKind.Lost;
            }
            // A fight that flickers is one fight: only a calm minute ends it.
            if (s.Now != GroupReportKind.None) s.BusyAt = now;
            else if (now - s.BusyAt >= SourceGapS) s.Told = GroupReportKind.None;

            GroupReportKind due = s.Now > s.Told ? s.Now : GroupReportKind.None;
            if (due < GroupReportKind.HeavyLosses && s.Alive > 0 && (s.AliveTold - s.Alive) * 3 > s.AliveTold) due = GroupReportKind.HeavyLosses;
            if (due <= kind || now - s.SaidAt < SourceGapS) continue;
            pick = s;
            pickKey = entry.Key;
            kind = due;
        }
        for (int i = 0; i < gone.Count; i++) sources.Remove(gone[i]);
        pass++;
        if (pick == null || now - saidAt < LineGapS) return false;

        report = new GroupReport(kind, pick.Name, pick.Alive, pick.X, pick.Z);
        saidAt = pick.SaidAt = now;
        pick.Told = pick.Now;
        pick.AliveTold = pick.Alive;
        if (kind == GroupReportKind.Lost) sources.Remove(pickKey);
        return true;
    }

    // A group whose vehicles turn up in another one was merged, not lost.
    private bool Merged(Source vanished)
    {
        foreach (KeyValuePair<int, Source> entry in sources)
        {
            Source s = entry.Value;
            if (s.Pass != pass || s.UnitIds == null) continue;
            for (int i = 0; i < s.UnitIds.Length; i++)
                if (Array.IndexOf(vanished.UnitIds, s.UnitIds[i]) >= 0) return true;
        }
        return false;
    }
}
