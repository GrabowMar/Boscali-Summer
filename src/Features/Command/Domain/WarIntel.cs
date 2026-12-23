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
    public int Groups;
    public int Regiments; // PHASE-2C-REMOVE alias kept in sync with Groups until WarSpineTests migrates
    public int Units;
    public int AirPackages;
    public int AirAircraft;
    public int Offensives;
    public float Readiness01;
    public float Supply01;
}

internal enum NationModifierKind : byte { Trait, Focus, Doctrine, General, Event, Morale, Other, Local }

internal readonly struct NationModifierTerm
{
    public readonly string Text;
    public readonly sbyte Tone; // +1 helps the side, -1 hurts it, 0 neither

    public NationModifierTerm(string text, sbyte tone)
    {
        Text = text ?? string.Empty;
        Tone = tone;
    }
}

/// <summary>One source of modifiers on a side, like a HOI4 national spirit: where it comes from, what it does, how long it lasts.</summary>
internal readonly struct NationModifier
{
    public readonly string Source, Detail; // Detail: the front-line row's list of local effects
    public readonly NationModifierKind Kind;
    public readonly float Until; // <= 0 or infinite: standing
    public readonly int First, Count; // its terms in the shared term list

    public NationModifier(string source, string detail, NationModifierKind kind, float until, int first, int count)
    {
        Source = source ?? string.Empty;
        Detail = detail ?? string.Empty;
        Kind = kind;
        Until = until;
        First = first;
        Count = count;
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
// Callers in UI/map should pass WarState.ViewerSnapshot so FOW is enforced on host and clients alike.
internal static class WarIntel
{
    public static WarSnapshotView ReadViewerSnapshot() => WarState.ViewerSnapshot;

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

        if (snap.Groups != null && snap.Groups.Length > 0)
        {
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                WarGroupView g = snap.Groups[i];
                if (g.Side != side || g.AliveCount <= 0) continue;
                t.Groups++;
                t.Units += g.AliveCount;
                ready += Math.Clamp(g.Readiness, 0f, 1f);
            }
            t.Regiments = t.Groups;
        }
        else if (snap.Regiments != null)
        {
            // PHASE-2C-REMOVE fallback for legacy WarSpineTests fixture snapshots
            for (int i = 0; i < snap.Regiments.Count; i++)
            {
                WarRegimentView r = snap.Regiments[i];
                if (r.Side != side) continue;
                t.Regiments++;
                t.Groups++;
                t.Units += Math.Max(0, r.UnitCount);
                ready += Math.Clamp(r.Readiness, 0f, 1f);
            }
        }

        if (snap.AirPackages != null)
        {
            for (int i = 0; i < snap.AirPackages.Length; i++)
            {
                WarAirPackageView p = snap.AirPackages[i];
                if (p.Side != side || (p.AliveCount <= 0 && p.Phase != WarAirPhase.Launching)) continue;
                t.AirPackages++;
                t.AirAircraft += Math.Max(0, p.AliveCount);
            }
        }

        if (snap.Offensives != null)
            for (int i = 0; i < snap.Offensives.Count; i++)
                if (snap.Offensives[i].Side == side && snap.Offensives[i].Phase != WarOffensivePhase.Cooldown) t.Offensives++;

        t.Supply01 = t.Zones > 0 ? supply / t.Zones : 0f;
        t.Readiness01 = t.Groups > 0 ? ready / t.Groups : 0f;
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
            case WarEffectTargetKind.Group:
                if (snap.Groups != null && snap.Groups.Length > 0)
                    for (int i = 0; i < snap.Groups.Length; i++)
                        if (snap.Groups[i].Id == e.TargetId) return snap.Groups[i].Side == side;
                if (snap.Regiments != null)
                    for (int i = 0; i < snap.Regiments.Count; i++)
                        if (snap.Regiments[i].Id == e.TargetId) return snap.Regiments[i].Side == side;
                return false;
            case WarEffectTargetKind.AirPackage:
                if (snap.AirPackages != null)
                    for (int i = 0; i < snap.AirPackages.Length; i++)
                        if (snap.AirPackages[i].Id == e.TargetId) return snap.AirPackages[i].Side == side;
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

    private struct SourceSum { public string Name; public NationModifierKind Kind; public float Until; }
    private struct StatSum { public int Source; public string Stat; public WarEffectOp Op; public float Value; }

    private static readonly List<SourceSum> sourceScratch = new List<SourceSum>(16);
    private static readonly List<StatSum> statScratch = new List<StatSum>(48);
    private static readonly List<int> orderScratch = new List<int>(16);
    private static readonly List<string> localLines = new List<string>(16);
    private static readonly List<int> localCopies = new List<int>(16);

    // Every effect on a side, grouped by where it comes from. One source's stats merge the way the war spine applies them
    // (multipliers multiply, additions add). Effects on single zones, fronts, links and groups fold into one front-line row.
    // contractPay is morale's pay multiplier, which is not an effect. A live event that misses this side still gets a row.
    public static void CollectNationModifiers(in WarSnapshotView snap, byte side, float contractPay,
        List<NationModifier> rows, List<NationModifierTerm> terms)
    {
        rows.Clear();
        terms.Clear();
        if (side == 0) return;
        List<SourceSum> sources = sourceScratch;
        List<StatSum> stats = statScratch;
        sources.Clear();
        stats.Clear();
        localLines.Clear();
        localCopies.Clear();
        int local = 0;
        float now = snap.GameTime;
        if (snap.Effects != null)
            for (int i = 0; i < snap.Effects.Count; i++)
            {
                WarEffectView e = snap.Effects[i];
                if (e.UntilGameTime > 0f && e.UntilGameTime <= now) continue;
                if (!Affects(in snap, in e, side)) continue;
                if (e.TargetKind != WarEffectTargetKind.Side)
                {
                    string line = Head(e.Label, e.SourceId) + "  " + TermFor(e.Stat, e.Op, e.Factor).Text;
                    int k = localLines.IndexOf(line);
                    if (k < 0) { localLines.Add(line); localCopies.Add(1); }
                    else localCopies[k]++;
                    local++;
                    continue;
                }
                SourceOf(in snap, in e, out string name, out NationModifierKind kind);
                int s = Find(sources, kind, name);
                if (s < 0)
                {
                    s = sources.Count;
                    sources.Add(new SourceSum { Name = name, Kind = kind, Until = e.UntilGameTime });
                }
                else
                {
                    SourceSum src = sources[s];
                    src.Until = Later(src.Until, e.UntilGameTime);
                    sources[s] = src;
                }
                Merge(stats, s, e.Stat, e.Op, e.Factor);
            }
        if (MathF.Abs(contractPay - 1f) > 0.005f)
        {
            int s = Find(sources, NationModifierKind.Morale, "Morale");
            if (s < 0)
            {
                s = sources.Count;
                sources.Add(new SourceSum { Name = "Morale", Kind = NationModifierKind.Morale });
            }
            Merge(stats, s, "contract_pay", WarEffectOp.Multiply, contractPay);
        }
        WarWorldEventView ev = snap.ActiveWorldEvent;
        int evSource = ev.Active ? Find(sources, NationModifierKind.Event, ev.Title ?? string.Empty) : -1;
        if (ev.Active && evSource < 0)
        {
            evSource = sources.Count;
            sources.Add(new SourceSum { Name = ev.Title ?? string.Empty, Kind = NationModifierKind.Event, Until = ev.EndsAt });
        }

        // Insertion sort: a handful of sources, ordered by kind, then name.
        orderScratch.Clear();
        for (int s = 0; s < sources.Count; s++)
        {
            int at = orderScratch.Count;
            while (at > 0 && Before(sources[s], sources[orderScratch[at - 1]])) at--;
            orderScratch.Insert(at, s);
        }
        for (int o = 0; o < orderScratch.Count; o++)
        {
            int s = orderScratch[o], first = terms.Count;
            for (int k = 0; k < stats.Count; k++)
            {
                if (stats[k].Source != s) continue;
                NationModifierTerm t = TermFor(stats[k].Stat, stats[k].Op, stats[k].Value);
                if (t.Text.Length > 0) terms.Add(t);
            }
            if (s == evSource && terms.Count == first)
                terms.Add(new NationModifierTerm(ev.TargetSide != 0 && ev.TargetSide != side ? "Other side only" : "No effect", 0));
            if (terms.Count == first) continue; // everything it does cancelled out
            SourceSum src = sources[s];
            rows.Add(new NationModifier(src.Name, string.Empty, src.Kind, src.Until, first, terms.Count - first));
        }
        if (local > 0)
        {
            var detail = new System.Text.StringBuilder(48 * localLines.Count);
            for (int k = 0; k < localLines.Count; k++)
            {
                if (k > 0) detail.Append('\n');
                detail.Append(localLines[k]);
                if (localCopies[k] > 1) detail.Append("  x").Append(localCopies[k].ToString(CultureInfo.InvariantCulture));
            }
            terms.Add(new NationModifierTerm(local.ToString(CultureInfo.InvariantCulture) + (local == 1 ? " local effect" : " local effects"), 0));
            rows.Add(new NationModifier("Front line", detail.ToString(), NationModifierKind.Local, 0f, terms.Count - 1, 1));
        }
    }

    private static int Find(List<SourceSum> sources, NationModifierKind kind, string name)
    {
        for (int s = 0; s < sources.Count; s++)
            if (sources[s].Kind == kind && sources[s].Name == name) return s;
        return -1;
    }

    private static bool Before(SourceSum a, SourceSum b) =>
        a.Kind != b.Kind ? a.Kind < b.Kind : string.CompareOrdinal(a.Name, b.Name) < 0;

    private static void Merge(List<StatSum> stats, int source, string stat, WarEffectOp op, float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        for (int k = 0; k < stats.Count; k++)
        {
            StatSum m = stats[k];
            if (m.Source != source || m.Op != op || !string.Equals(m.Stat, stat, StringComparison.OrdinalIgnoreCase)) continue;
            m.Value = op == WarEffectOp.Add ? m.Value + value : op == WarEffectOp.Multiply ? m.Value * value : m.Value;
            stats[k] = m;
            return;
        }
        stats.Add(new StatSum { Source = source, Stat = stat ?? string.Empty, Op = op, Value = value });
    }

    private static void SourceOf(in WarSnapshotView snap, in WarEffectView e, out string name, out NationModifierKind kind)
    {
        string id = e.SourceId ?? string.Empty;
        if (id.StartsWith("trait:", StringComparison.Ordinal)) { name = "Faction trait"; kind = NationModifierKind.Trait; return; }
        if (id.StartsWith("focus:", StringComparison.Ordinal)) { name = "National focus"; kind = NationModifierKind.Focus; return; }
        if (id.StartsWith("morale:", StringComparison.Ordinal)) { name = "Morale"; kind = NationModifierKind.Morale; return; }
        if (id == "world_event")
        {
            name = !string.IsNullOrWhiteSpace(e.Label) ? e.Label.Trim() : snap.ActiveWorldEvent.Title ?? string.Empty;
            kind = NationModifierKind.Event;
            return;
        }
        name = Head(e.Label, id);
        if (id.StartsWith("doc:", StringComparison.Ordinal)) { name += " doctrine"; kind = NationModifierKind.Doctrine; return; }
        kind = id.StartsWith("cmd:gen:", StringComparison.Ordinal) ? NationModifierKind.General : NationModifierKind.Other;
    }

    // "Theater HQ (+12% Pool)" and "Fortress: +35% Defense" name their source before the numbers.
    private static string Head(string label, string fallback)
    {
        string s = string.IsNullOrWhiteSpace(label) ? fallback ?? string.Empty : label;
        int cut = s.IndexOf(" (", StringComparison.Ordinal);
        if (cut > 0) s = s.Substring(0, cut);
        cut = s.IndexOf(':');
        if (cut > 0) s = s.Substring(0, cut);
        return s.Trim();
    }

    public static NationModifierTerm TermFor(string stat, WarEffectOp op, float value)
    {
        string name = StatName(stat);
        if (op == WarEffectOp.Freeze) return new NationModifierTerm(name + " frozen", -1);
        if (op == WarEffectOp.Add)
        {
            if (MathF.Abs(value) < 0.05f) return new NationModifierTerm(string.Empty, 0);
            bool whole = MathF.Abs(value - MathF.Round(value)) < 0.05f;
            return new NationModifierTerm((value > 0f ? "+" : string.Empty) + AvNum.Fixed(value, whole ? 0 : 1) + " " + name, (sbyte)(value > 0f ? 1 : -1));
        }
        int pct = (int)MathF.Round((value - 1f) * 100f);
        if (pct == 0) return new NationModifierTerm(string.Empty, 0);
        bool better = (pct > 0) != string.Equals(stat, "ops_cost", StringComparison.OrdinalIgnoreCase);
        return new NationModifierTerm((pct > 0 ? "+" : string.Empty) + pct.ToString(CultureInfo.InvariantCulture) + "% " + name, (sbyte)(better ? 1 : -1));
    }

    private static string StatName(string stat) => (stat ?? string.Empty).ToLowerInvariant() switch
    {
        "factory_output" => "factory output",
        "factory_rate" => "factory rate",
        "resource_yield" => "resource yield",
        "light_air" => "light air output",
        "heavy_air" => "heavy air output",
        "armor_output" => "armor output",
        "sam_output" => "air defense output",
        "attack_power" => "attack",
        "trench_speed" => "entrenching",
        "pool_income" => "War Pool income",
        "ops_cost" => "OP ability cost",
        "max_offensives" => "offensive slot",
        "contract_pay" => "contract pay",
        var other => other.Replace('_', ' '),
    };

    private static bool Permanent(float until) => until <= 0f || float.IsInfinity(until);

    private static float Later(float a, float b) => Permanent(a) || Permanent(b) ? 0f : Math.Max(a, b);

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
