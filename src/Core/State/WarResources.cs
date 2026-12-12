using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum WarResource : byte { Oil, Aluminium, RareEarths, Steel }

internal static class WarResources
{
    internal static string Label(WarResource kind) => kind switch
    {
        WarResource.Oil => "Oil",
        WarResource.Aluminium => "Aluminium",
        WarResource.RareEarths => "Rare earths",
        _ => "Steel",
    };

    // Deposits belong to the territory. Ownership, time, language and the local random
    // stream never enter the assignment, so a captured site keeps the same material.
    internal static bool TryDeposit(in WarZoneView zone, out WarResource kind, out int amount)
    {
        kind = default;
        amount = 0;
        if (zone.Id <= 0 || !float.IsFinite(zone.X) || !float.IsFinite(zone.Z)) return false;
        int n = zone.Id - 1;
        kind = (WarResource)((n + n / 4) % 4);
        int size = (n / 4 * 5 + n) % 3;
        amount = kind switch
        {
            WarResource.Oil => 6 + size,
            WarResource.Aluminium => 3 + size / 2,
            WarResource.RareEarths => 2 + size / 2,
            _ => 3 + size,
        };
        return true;
    }

    // One oil plus one material per active line. Long-cycle ground products use rare earths.
    internal static WarResource Needs(bool aircraft, string productKey, float nominalInterval) =>
        aircraft ? WarResource.Aluminium : nominalInterval >= 600f ? WarResource.RareEarths : WarResource.Steel;

    internal static int Supply(in WarSnapshotView snap, byte side, WarResource kind)
    {
        if (side == 0 || snap.Zones == null) return 0;
        int total = 0;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            if (z.Owner == side && TryDeposit(in z, out WarResource material, out int units) && material == kind)
                total += units;
        }
        return total;
    }

    internal static int Demand(IReadOnlyList<WarFactoryView> lines, WarResource kind)
    {
        int count = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            WarFactoryView line = lines[i];
            if (line.Idle) continue;
            if (kind == WarResource.Oil || kind == Needs(line.Aircraft, line.OutputKey, line.NominalInterval)) count++;
        }
        return count;
    }

    private static float Coverage(in WarSnapshotView snap, byte side, IReadOnlyList<WarFactoryView> lines, WarResource kind)
    {
        int demand = Demand(lines, kind);
        if (demand == 0) return 1f;
        return System.Math.Min(1f, (float)Supply(in snap, side, kind) / demand);
    }

    internal static float Rate(in WarSnapshotView snap, byte side, IReadOnlyList<WarFactoryView> lines, WarProductView product)
    {
        WarResource material = Needs(product.Aircraft, product.Key, product.MinInterval);
        float coverage = System.Math.Min(Coverage(in snap, side, lines, WarResource.Oil), Coverage(in snap, side, lines, material));
        return 0.5f + 0.5f * coverage;
    }
}

internal static class WarProduction
{
    internal static int Count(IReadOnlyList<WarFactoryView> lines, string key)
    {
        int n = 0;
        for (int i = 0; i < lines.Count; i++) if (!lines[i].Idle && lines[i].OutputKey == key) n++;
        return n;
    }

    internal static int Free(IReadOnlyList<WarFactoryView> lines)
    {
        int n = 0;
        for (int i = 0; i < lines.Count; i++) if (lines[i].Idle) n++;
        return n;
    }

    internal static int ChooseLine(IReadOnlyList<WarFactoryView> lines, string key, int delta)
    {
        if (string.IsNullOrEmpty(key) || (delta != -1 && delta != 1)) return -1;
        // Reuse a paused line first. Otherwise borrow only duplicates, preferring
        // a product already in reserve and the least progress lost.
        int best = -1;
        (int rank, int stock, float left, int tie) bestScore = default;
        for (int i = 0; i < lines.Count; i++)
        {
            WarFactoryView line = lines[i];
            bool same = line.OutputKey == key;
            if (delta < 0 && (line.Idle || !same)) continue;
            if (delta > 0 && !line.Idle && (same || Count(lines, line.OutputKey) <= 1)) continue;
            int rank = line.Idle ? same ? 3 : 2 : 1;
            float left = line.Remaining / System.Math.Max(1f, line.Interval);
            var score = (rank, line.Stock, left, -line.Id);
            if (best >= 0 && score.CompareTo(bestScore) <= 0) continue;
            best = i;
            bestScore = score;
        }
        return best;
    }
}
