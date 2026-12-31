using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum WarResource : byte
{
    Fuel = 0,
    Munitions = 1,
    Components = 2,
    Nuclear = 3,
}

/// <summary>A resource plant as every peer sees it: the stock building the host spawned for that resource.</summary>
internal struct WarPlantView
{
    public bool Known, Standing;
    public int ZoneId;
    public float X, Z;
}

/// <summary>The fuel, munitions, components and nuclear plants on the map, and how much each yields to the side holding its zone while the plant stands.</summary>
internal static class WarResources
{
    internal const int Count = 4;

    // One plant per resource, indexed by WarResource. Theater's plant service writes it on every peer.
    internal static readonly WarPlantView[] Plants = new WarPlantView[Count];
    internal static int Revision;

    internal static string Label(WarResource kind) => kind switch
    {
        WarResource.Fuel => "Fuel",
        WarResource.Munitions => "Munitions",
        WarResource.Components => "Components",
        _ => "Nuclear",
    };

    internal static string ShortTag(WarResource kind) => kind switch
    {
        WarResource.Fuel => "FUEL",
        WarResource.Munitions => "MUN",
        WarResource.Components => "CMP",
        _ => "NUC",
    };

    internal static string PlantName(WarResource kind) => kind switch
    {
        WarResource.Fuel => "Fuel Refinery",
        WarResource.Munitions => "Munitions Depot",
        WarResource.Components => "Components Plant",
        _ => "Nuclear Complex",
    };

    internal static int Yield(WarResource kind) => kind switch
    {
        WarResource.Fuel => 12,
        WarResource.Munitions => 10,
        WarResource.Components => 6,
        _ => 4,
    };

    // The plant feeds whoever holds its territory, and nobody while it lies destroyed.
    internal static int Supply(in WarSnapshotView snap, byte side, WarResource kind)
    {
        WarPlantView plant = Plants[(int)kind];
        if (side == 0 || !plant.Standing || snap.Zones == null) return 0;
        for (int i = 0; i < snap.Zones.Count; i++)
            if (snap.Zones[i].Id == plant.ZoneId)
                return snap.Zones[i].Owner == side ? Yield(kind) : 0;
        return 0;
    }

    internal static void ClearPlants()
    {
        Array.Clear(Plants, 0, Count);
        Revision++;
    }

    public static void ResetForScene() => ClearPlants();

    public static void ClearBindings() => ClearPlants();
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
