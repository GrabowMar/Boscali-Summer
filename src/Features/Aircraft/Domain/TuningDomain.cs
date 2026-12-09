using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Features.Airframes.Domain;

// What a tuning part scales on the owner-simulated airframe. Every channel maps to a native field the
// owning client reads each frame (engines, fly-by-wire, fuel tanks), so no host simulation is involved.
internal enum TuningChannel : byte { Thrust, Reheat, FuelBurn, GLimit, RollRate, FuelCapacity }

internal enum TuningSlot : byte { Engine, FlightControl, Airframe }

internal sealed class TuningPart
{
    public readonly string Id, Name;
    public readonly TuningSlot Slot;
    public readonly int Cost;
    public readonly TuningChannel[] Channels;
    public readonly float[] Factors;

    public TuningPart(string id, string name, TuningSlot slot, int cost, TuningChannel[] channels, float[] factors)
    {
        Id = id; Name = name; Slot = slot; Cost = cost; Channels = channels; Factors = factors;
    }

    public float Factor(TuningChannel channel)
    {
        for (int i = 0; i < Channels.Length; i++)
            if (Channels[i] == channel) return Factors[i];
        return 1f;
    }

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

internal static class TuningCatalog
{
    // Ace Combat style: every airframe gets the same point budget and parts cost 1-3 points.
    public const int Budget = 6;

    public static readonly TuningPart[] Parts =
    {
        new TuningPart("HPT", "HIGH-PRESSURE TURBINE", TuningSlot.Engine, 3,
            new[] { TuningChannel.Thrust, TuningChannel.FuelBurn }, new[] { 1.08f, 1.12f }),
        new TuningPart("RHI", "REHEAT INJECTORS", TuningSlot.Engine, 2,
            new[] { TuningChannel.Reheat, TuningChannel.FuelBurn }, new[] { 1.15f, 1.05f }),
        new TuningPart("LFS", "LEAN FUEL SCHEDULE", TuningSlot.Engine, 1,
            new[] { TuningChannel.FuelBurn, TuningChannel.Thrust }, new[] { 0.85f, 0.97f }),
        new TuningPart("GLM", "RELAXED G-LIMITER", TuningSlot.FlightControl, 2,
            new[] { TuningChannel.GLimit }, new[] { 1.15f }),
        new TuningPart("RRU", "ROLL-RATE UNLOCK", TuningSlot.FlightControl, 2,
            new[] { TuningChannel.RollRate }, new[] { 1.2f }),
        new TuningPart("CFC", "CONFORMAL FUEL CELLS", TuningSlot.Airframe, 2,
            new[] { TuningChannel.FuelCapacity }, new[] { 1.2f }),
    };

    public static TuningPart Find(string id)
    {
        for (int i = 0; i < Parts.Length; i++)
            if (string.Equals(Parts[i].Id, id, StringComparison.Ordinal)) return Parts[i];
        return null;
    }

    public static string Label(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => "THRUST",
        TuningChannel.Reheat => "REHEAT",
        TuningChannel.FuelBurn => "FUEL BURN",
        TuningChannel.GLimit => "G-LIMIT",
        TuningChannel.RollRate => "ROLL RATE",
        _ => "FUEL",
    };

    public static string SlotLabel(TuningSlot slot) => slot switch
    {
        TuningSlot.Engine => "ENGINE",
        TuningSlot.FlightControl => "FLIGHT CONTROL",
        _ => "AIRFRAME",
    };

    public static string Percent(float factor)
    {
        int pct = (int)Math.Round((factor - 1f) * 100f);
        return (pct >= 0 ? "+" : "-") + Math.Abs(pct).ToString(CultureInfo.InvariantCulture) + "%";
    }
}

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
        for (int i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }
}
