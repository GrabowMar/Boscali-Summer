using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Features.Airframes.Domain;

// What a tuning part scales on the owner-simulated airframe. Every channel maps to a verified native field
// the owning client simulates (engines, fly-by-wire, fuel tanks, pilot G-LOC, RCS, electrical bus).
internal enum TuningChannel : byte
{
    Thrust = 0,
    Reheat = 1,
    FuelBurn = 2,
    GLimit = 3,
    RollRate = 4,
    FuelCapacity = 5,
    AoaLimiter = 6,
    SpoolRate = 7,
    GTolerance = 8,
    Rcs = 9,
    PowerCap = 10,
}

internal enum TuningSlot : byte { Engine, FlightControl, Airframe }

internal sealed class TuningPart
{
    public readonly string Id, Name, Description;
    public readonly TuningSlot Slot;
    public readonly int Cost;
    public readonly TuningChannel[] Channels;
    public readonly float[] Factors;

    public TuningPart(string id, string name, TuningSlot slot, int cost, string description,
        TuningChannel[] channels, float[] factors)
    {
        Id = id;
        Name = name;
        Description = description ?? string.Empty;
        Slot = slot;
        Cost = cost;
        Channels = channels;
        Factors = factors;
    }

    public TuningPart(string id, string name, TuningSlot slot, int cost,
        TuningChannel[] channels, float[] factors)
        : this(id, name, slot, cost, string.Empty, channels, factors)
    {
    }

    public float Factor(TuningChannel channel)
    {
        for (int i = 0; i < Channels.Length; i++)
            if (Channels[i] == channel) return Factors[i];
        return 1f;
    }

    public static bool IsPositive(TuningChannel channel, float factor) =>
        TuningCatalog.IsPositive(channel, factor);

    public static bool IsTradeoff(TuningChannel channel, float factor) =>
        TuningCatalog.IsTradeoff(channel, factor);

    // "THRUST +8% · FUEL BURN +12%": signed text, never colour alone.
    public string Summary()
    {
        var sb = new StringBuilder(48);
        for (int i = 0; i < Channels.Length; i++)
        {
            if (i > 0) sb.Append(" · ");
            sb.Append(TuningCatalog.Label(Channels[i])).Append(' ').Append(TuningCatalog.Percent(Factors[i]));
        }
        return sb.ToString();
    }
}

/// <summary>
/// List of the hangar's tuning parts with point cost and effect on thrust, fuel burn, G limit, radar signature and so on,
/// the point budget, and the labels shown to the player.
/// </summary>
internal static class TuningCatalog
{
    // Ace Combat style: every airframe shares a 5-point engineering budget; parts cost 1-3 points.
    public const int Budget = 5;
    public const int ChannelCount = 11;
    public const string AoaPartId = "AOA";

    // First six entries (indices 0..5) preserve exact original IDs, order, and multipliers for saved
    // configs, player presets, and automated hangar probes.
    public static readonly TuningPart[] Parts =
    {
        new TuningPart("HPT", "Single-crystal turbine blades", TuningSlot.Engine, 3,
            "Single-crystal turbine blades raise core pressure ratio for +8% dry thrust at +12% fuel burn.",
            new[] { TuningChannel.Thrust, TuningChannel.FuelBurn }, new[] { 1.08f, 1.12f }),
        new TuningPart("RHI", "Afterburner spray bars", TuningSlot.Engine, 2,
            "High-flow spraybars boost afterburner thrust +15% at +5% fuel burn.",
            new[] { TuningChannel.Reheat, TuningChannel.FuelBurn }, new[] { 1.15f, 1.05f }),
        new TuningPart("LFS", "Economy fuel schedule", TuningSlot.Engine, 1,
            "FADEC cruise trim cuts fuel consumption 15% for longer endurance at -3% thrust.",
            new[] { TuningChannel.FuelBurn, TuningChannel.Thrust }, new[] { 0.85f, 0.97f }),
        new TuningPart("GLM", "Raised FBW G limit", TuningSlot.FlightControl, 2,
            "Recalibrates FBW load-factor stops +15% for tighter high-speed turns; watch pilot G-LOC.",
            new[] { TuningChannel.GLimit }, new[] { 1.15f }),
        new TuningPart("RRU", "High-rate aileron actuators", TuningSlot.FlightControl, 2,
            "Faster aileron and flaperon actuators raise the roll rate +20% for snappier defensive breaks and reversals.",
            new[] { TuningChannel.RollRate }, new[] { 1.2f }),
        new TuningPart("CFC", "Conformal fuel tanks", TuningSlot.Airframe, 2,
            "Low-drag saddle tanks expand internal fuel capacity +20% without using weapon stations.",
            new[] { TuningChannel.FuelCapacity }, new[] { 1.2f }),
        new TuningPart(AoaPartId, "AoA override paddle switch", TuningSlot.FlightControl, 3,
            "Raises carefree alpha ceiling +24% and unlocks FCS Paddle Override for post-stall maneuvering.",
            new[] { TuningChannel.AoaLimiter }, new[] { AoaLimiterDomain.CarefreeMultiplier }),
        new TuningPart("SPG", "Fast-spool FADEC schedule", TuningSlot.Engine, 2,
            "Aggressive compressor scheduling speeds throttle spool +35% for go-arounds and dogfights.",
            new[] { TuningChannel.SpoolRate, TuningChannel.FuelBurn }, new[] { 1.35f, 1.04f }),
        new TuningPart("CGS", "Full-coverage anti-G suit", TuningSlot.FlightControl, 1,
            "Full-coverage pneumatic G-suit raises sustained G-LOC floor +20% and speeds stamina recovery.",
            new[] { TuningChannel.GTolerance }, new[] { 1.20f }),
        new TuningPart("RAM", "Radar-absorbent coating", TuningSlot.Airframe, 3,
            "Ferrite-composite skin treatment cuts base airframe RCS 30% with added weight and fuel burn.",
            new[] { TuningChannel.Rcs, TuningChannel.FuelBurn }, new[] { 0.70f, 1.05f }),
        new TuningPart("CAP", "High-output generator", TuningSlot.Airframe, 2,
            "A stronger generator and power bus give radar and EW +35% stored power and recharge rate.",
            new[] { TuningChannel.PowerCap }, new[] { 1.35f }),
    };

    public static TuningPart Find(string id)
    {
        for (int i = 0; i < Parts.Length; i++)
            if (string.Equals(Parts[i].Id, id, StringComparison.Ordinal)) return Parts[i];
        return null;
    }

    public static bool IsLowerBetter(TuningChannel channel) =>
        channel == TuningChannel.FuelBurn || channel == TuningChannel.Rcs;

    public static bool IsPositive(TuningChannel channel, float factor) =>
        IsLowerBetter(channel) ? factor < 1f : factor > 1f;

    public static bool IsTradeoff(TuningChannel channel, float factor) =>
        IsLowerBetter(channel) ? factor > 1f : factor < 1f;

    public static string Label(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => "THRUST",
        TuningChannel.Reheat => "REHEAT",
        TuningChannel.FuelBurn => "FUEL BURN",
        TuningChannel.GLimit => "G-LIMIT",
        TuningChannel.RollRate => "ROLL RATE",
        TuningChannel.FuelCapacity => "FUEL",
        TuningChannel.AoaLimiter => "AOA LIM",
        TuningChannel.SpoolRate => "SPOOL",
        TuningChannel.GTolerance => "G-TOL",
        TuningChannel.Rcs => "RCS",
        TuningChannel.PowerCap => "POWER CAP",
        _ => "FUEL",
    };

    public static string Percent(float factor)
    {
        int pct = (int)Math.Round((factor - 1f) * 100f);
        return (pct >= 0 ? "+" : "-") + Math.Abs(pct).ToString(CultureInfo.InvariantCulture) + "%";
    }
}

// Ready-made part sets, so a budget can be spent in one click. Parts that do nothing on an aircraft are left out.
internal static class TuningKits
{
    public static readonly (string Name, string[] Parts)[] All =
    {
        ("Dogfight", new[] { "GLM", "RRU", "CGS" }),
        ("Speed", new[] { "HPT", "RHI" }),
        ("Range", new[] { "LFS", "CFC" }),
        ("Stealth", new[] { "RAM", "CFC" }),
    };

    public static List<string> For(int kit, Func<TuningPart, bool> applies)
    {
        var ids = new List<string>(4);
        foreach (string id in All[kit].Parts)
            if (applies(TuningCatalog.Find(id))) ids.Add(id);
        return ids;
    }

    // Parts can be fitted in any order.
    public static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!TuningRules.Contains(b, a[i])) return false;
        return true;
    }
}

/// <summary>
/// Rules for fitting tuning parts: whether a part fits the point budget, the combined multiplier per effect, dropping
/// invalid parts, and reading and writing the saved setups.
/// </summary>
internal static class TuningRules
{
    public static int Cost(IReadOnlyList<string> ids)
    {
        int cost = 0;
        if (ids == null) return 0;
        for (int i = 0; i < ids.Count; i++) cost += TuningCatalog.Find(ids[i])?.Cost ?? 0;
        return cost;
    }

    public static bool CanEquip(IReadOnlyList<string> ids, string id, int budget = TuningCatalog.Budget)
    {
        TuningPart part = TuningCatalog.Find(id);
        if (part == null) return false;
        if (ids != null && Contains(ids, id)) return true;
        return Cost(ids) + part.Cost <= budget;
    }

    public static float Multiplier(IReadOnlyList<string> ids, TuningChannel channel)
    {
        float m = 1f;
        if (ids == null) return m;
        for (int i = 0; i < ids.Count; i++)
        {
            TuningPart part = TuningCatalog.Find(ids[i]);
            if (part != null) m *= part.Factor(channel);
        }
        return m;
    }

    // Drops unknown and repeated ids and anything past the budget, keeping the player's order.
    public static List<string> Sanitize(IEnumerable<string> ids, int budget = TuningCatalog.Budget)
    {
        var kept = new List<string>(TuningCatalog.Parts.Length);
        if (ids == null) return kept;
        int cost = 0;
        foreach (string raw in ids)
        {
            string id = raw?.Trim();
            TuningPart part = TuningCatalog.Find(id);
            if (part == null || kept.Contains(part.Id) || cost + part.Cost > budget) continue;
            kept.Add(part.Id);
            cost += part.Cost;
        }
        return kept;
    }

    // Drops only what is past the budget. Unknown ids stay, so the hangar can still say that a saved part is gone.
    public static string[] TrimToBudget(string[] ids)
    {
        int cost = 0;
        return Array.FindAll(ids, id =>
        {
            int next = cost + (TuningCatalog.Find(id)?.Cost ?? 0);
            if (next > TuningCatalog.Budget) return false;
            cost = next;
            return true;
        });
    }

    // Persisted as "jsonKey=HPT+GLM;jsonKey2=CFC". Aircraft keys never contain '=', ';' or '+'.
    public static Dictionary<string, List<string>> Parse(string raw)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(raw)) return map;
        foreach (string entry in raw.Split(';'))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            string key = entry.Substring(0, eq).Trim();
            List<string> ids = Sanitize(entry.Substring(eq + 1).Split('+'));
            if (key.Length > 0 && ids.Count > 0) map[key] = ids;
        }
        return map;
    }

    public static string Format(Dictionary<string, List<string>> map)
    {
        if (map == null || map.Count == 0) return "";
        var keys = new List<string>(map.Keys);
        keys.Sort(StringComparer.Ordinal);
        var sb = new StringBuilder(64);
        foreach (string key in keys)
        {
            List<string> ids = map[key];
            if (ids == null || ids.Count == 0 || key.IndexOf('=') >= 0 || key.IndexOf(';') >= 0) continue;
            if (sb.Length > 0) sb.Append(';');
            sb.Append(key).Append('=').Append(string.Join("+", ids));
        }
        return sb.ToString();
    }

    public static bool Contains(IReadOnlyList<string> ids, string id)
    {
        if (ids == null || id == null) return false;
        for (int i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }

    public static bool HasAoaLimiter(IReadOnlyList<string> ids) =>
        Contains(ids, TuningCatalog.AoaPartId);
}
