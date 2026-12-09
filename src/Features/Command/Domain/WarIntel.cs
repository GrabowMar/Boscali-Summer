using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Domain;

internal struct WarSideTally
{
    public int Zones;
    public int Airbases;
    public int Fronts;
    public int Regiments;
    public int Units;
    public int Offensives;
    public float Readiness01;
    public float Supply01;
}

internal readonly struct WarModifierRow
{
    public readonly string Label;
    public readonly string Effect;
    public readonly int Copies;
    public readonly float Until;
    public readonly bool OnEnemy;

    public WarModifierRow(string label, string effect, int copies, float until, bool onEnemy)
    {
        Label = label ?? string.Empty;
        Effect = effect ?? string.Empty;
        Copies = copies;
        Until = until;
        OnEnemy = onEnemy;
    }
}

internal readonly struct WarOffensiveRow
{
    public readonly int TargetZoneId;
    public readonly bool Ours;
    public readonly string Objective;
    public readonly string Phase;
    public readonly string Progress;

    public WarOffensiveRow(int targetZoneId, bool ours, string objective, string phase, string progress)
    {
        TargetZoneId = targetZoneId;
        Ours = ours;
        Objective = objective ?? string.Empty;
        Phase = phase ?? string.Empty;
        Progress = progress ?? string.Empty;
    }
}

// Read-only views of the war snapshot for the THEATER command and intel pages.
internal static class WarIntel
{
    private static readonly Comparer<WarModifierRow> ByLabel =
        Comparer<WarModifierRow>.Create((a, b) => string.CompareOrdinal(a.Label, b.Label));

    // The opposing side is whoever holds the most zones that are not ours.
    public static byte EnemyOf(in WarSnapshotView snap, byte side)
    {
        if (side == 0 || snap.Zones == null) return 0;
        Span<int> counts = stackalloc int[256];
        byte best = 0;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            byte owner = snap.Zones[i].Owner;
            if (owner == 0 || owner == side) continue;
            counts[owner]++;
            if (best == 0 || counts[owner] > counts[best]) best = owner;
        }
        if (best != 0 || snap.Fronts == null) return best;
        for (int i = 0; i < snap.Fronts.Count; i++)
            if (snap.Fronts[i].Side != 0 && snap.Fronts[i].Side != side) return snap.Fronts[i].Side;
        return 0;
    }

    public static WarSideTally Tally(in WarSnapshotView snap, byte side)
    {
        var t = new WarSideTally();
        if (side == 0) return t;
        float supply = 0f, ready = 0f;
        if (snap.Zones != null)
            for (int i = 0; i < snap.Zones.Count; i++)
            {
                WarZoneView z = snap.Zones[i];
                if (z.Owner != side) continue;
                t.Zones++;
                if (z.Kind == WarZoneKind.Airbase) t.Airbases++;
                supply += Math.Clamp(z.Supply, 0f, 1f);
            }
        if (snap.Fronts != null)
            for (int i = 0; i < snap.Fronts.Count; i++)
                if (snap.Fronts[i].Side == side) t.Fronts++;
        if (snap.Regiments != null)
            for (int i = 0; i < snap.Regiments.Count; i++)
            {
                WarRegimentView r = snap.Regiments[i];
                if (r.Side != side) continue;
                t.Regiments++;
                t.Units += Math.Max(0, r.UnitCount);
                ready += Math.Clamp(r.Readiness, 0f, 1f);
            }
        if (snap.Offensives != null)
            for (int i = 0; i < snap.Offensives.Count; i++)
                if (snap.Offensives[i].Side == side && snap.Offensives[i].Phase != WarOffensivePhase.Cooldown) t.Offensives++;
        t.Supply01 = t.Zones > 0 ? supply / t.Zones : 0f;
        t.Readiness01 = t.Regiments > 0 ? ready / t.Regiments : 0f;
        return t;
    }

    // Links sit on the front line, so a link effect counts for whoever holds either end.
    public static bool Affects(in WarSnapshotView snap, in WarEffectView e, byte side)
    {
        if (side == 0) return false;
        switch (e.TargetKind)
        {
            case WarEffectTargetKind.Side:
                return e.TargetId == side;
            case WarEffectTargetKind.Zone:
                return ZoneOwner(in snap, e.TargetId) == side;
            case WarEffectTargetKind.Front:
                if (snap.Fronts != null)
                    for (int i = 0; i < snap.Fronts.Count; i++)
                        if (snap.Fronts[i].Id == e.TargetId) return snap.Fronts[i].Side == side;
                return false;
            case WarEffectTargetKind.Regiment:
                if (snap.Regiments != null)
                    for (int i = 0; i < snap.Regiments.Count; i++)
                        if (snap.Regiments[i].Id == e.TargetId) return snap.Regiments[i].Side == side;
                return false;
            case WarEffectTargetKind.Link:
                if (snap.Links != null)
                    for (int i = 0; i < snap.Links.Count; i++)
                    {
                        WarLinkView l = snap.Links[i];
                        if (l.Id == e.TargetId) return ZoneOwner(in snap, l.ZoneA) == side || ZoneOwner(in snap, l.ZoneB) == side;
                    }
                return false;
            default:
                return false;
        }
    }

    // One row per distinct modifier, ours first, then those on the enemy; copies (two Engineer fronts) merge into one row.
    public static void CollectModifiers(in WarSnapshotView snap, byte side, byte enemy, List<WarModifierRow> into)
    {
        into.Clear();
        if (side == 0 || snap.Effects == null) return;
        float now = snap.GameTime;
        for (int pass = 0; pass < 2; pass++)
        {
            int start = into.Count;
            for (int i = 0; i < snap.Effects.Count; i++)
            {
                WarEffectView e = snap.Effects[i];
                if (e.UntilGameTime > 0f && e.UntilGameTime <= now) continue;
                bool ours = Affects(in snap, in e, side);
                if (pass == 0 ? !ours : ours || !Affects(in snap, in e, enemy)) continue;
                string label = ModifierLabel(in e), effect = EffectText(in e);
                int k = start;
                while (k < into.Count && (into[k].Label != label || into[k].Effect != effect)) k++;
                if (k == into.Count) into.Add(new WarModifierRow(label, effect, 1, e.UntilGameTime, pass == 1));
                else into[k] = new WarModifierRow(label, effect, into[k].Copies + 1, Later(into[k].Until, e.UntilGameTime), pass == 1);
            }
            into.Sort(start, into.Count - start, ByLabel);
        }
    }

    private static bool Permanent(float until) => until <= 0f || float.IsInfinity(until);

    private static float Later(float a, float b) => Permanent(a) || Permanent(b) ? 0f : Math.Max(a, b);

    public static string ModifierLabel(in WarEffectView e) =>
        (string.IsNullOrWhiteSpace(e.Label) ? e.SourceId : e.Label).Trim().ToUpperInvariant();

    public static string EffectText(in WarEffectView e)
    {
        if (e.Op == WarEffectOp.Freeze) return "FROZEN";
        string stat = (e.Stat ?? string.Empty).Replace('_', ' ').ToUpperInvariant();
        if (e.Op == WarEffectOp.Add)
        {
            bool whole = Math.Abs(e.Factor - MathF.Round(e.Factor)) < 0.01f;
            return (e.Factor >= 0f ? "+" : string.Empty) + AvNum.Fixed(e.Factor, whole ? 0 : 1) + " " + stat;
        }
        int pct = (int)MathF.Round((e.Factor - 1f) * 100f);
        return (pct >= 0 ? "+" : string.Empty) + pct.ToString(CultureInfo.InvariantCulture) + "% " + stat;
    }

    public static string TtlText(float until, float now) =>
        Permanent(until) ? "PERM" : AvNum.Clock(Math.Ceiling(Math.Max(0f, until - now)));

    // The zone an offensive fights for now: the first zone on its path it does not hold yet.
    public static int TargetZoneId(in WarSnapshotView snap, in WarOffensiveView off)
    {
        int[] path = off.PathZoneIds;
        if (path == null || path.Length == 0) return 0;
        for (int i = 0; i < path.Length; i++)
        {
            int z = ZoneIndex(in snap, path[i]);
            if (z >= 0 && snap.Zones[z].Owner != off.Side) return path[i];
        }
        return path[path.Length - 1];
    }

    // Live offensives on both sides: the enemy's first (what we defend against), then ours.
    public static void CollectOffensives(in WarSnapshotView snap, byte side, List<WarOffensiveRow> into)
    {
        into.Clear();
        if (side == 0 || snap.Offensives == null) return;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < snap.Offensives.Count; i++)
            {
                WarOffensiveView o = snap.Offensives[i];
                bool ours = o.Side == side;
                if (o.Phase == WarOffensivePhase.Cooldown || ours != (pass == 1)) continue;
                int target = TargetZoneId(in snap, in o);
                int zi = ZoneIndex(in snap, target);
                string name = zi >= 0 && !string.IsNullOrEmpty(snap.Zones[zi].Name)
                    ? snap.Zones[zi].Name.ToUpperInvariant()
                    : "ZONE " + target.ToString(CultureInfo.InvariantCulture);
                string phase = o.Phase == WarOffensivePhase.BuildUp ? "STAGING" : o.Phase == WarOffensivePhase.Attack ? "ASSAULT" : "SPENT";
                string progress = o.Phase == WarOffensivePhase.BuildUp
                    ? AvNum.Clock(Math.Ceiling(Math.Max(0f, o.BuildUpRemainingS)))
                    : AvNum.PercentWhole(Math.Clamp(o.Progress, 0f, 1f));
                into.Add(new WarOffensiveRow(target, ours, name + (o.IsAirAssault ? " · AIR" : string.Empty), phase, progress));
            }
    }

    public static byte ZoneOwner(in WarSnapshotView snap, int zoneId)
    {
        int i = ZoneIndex(in snap, zoneId);
        return i >= 0 ? snap.Zones[i].Owner : (byte)0;
    }

    private static int ZoneIndex(in WarSnapshotView snap, int zoneId)
    {
        if (zoneId == 0 || snap.Zones == null) return -1;
        for (int i = 0; i < snap.Zones.Count; i++)
            if (snap.Zones[i].Id == zoneId) return i;
        return -1;
    }
}
