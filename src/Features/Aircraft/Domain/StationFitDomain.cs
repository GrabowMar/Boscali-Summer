using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Axis-aligned box in a station's frame (x right, y up, z forward), metres.</summary>
internal readonly struct StoreBox
{
    public readonly float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

    public StoreBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
    {
        MinX = minX; MinY = minY; MinZ = minZ;
        MaxX = maxX; MaxY = maxY; MaxZ = maxZ;
    }

    public StoreBox Union(StoreBox o) => new StoreBox(Math.Min(MinX, o.MinX), Math.Min(MinY, o.MinY), Math.Min(MinZ, o.MinZ),
        Math.Max(MaxX, o.MaxX), Math.Max(MaxY, o.MaxY), Math.Max(MaxZ, o.MaxZ));
}

/// <summary>
/// Whether a Vanguard store offered by carrier matching suits a station, judged against the stock stores that station
/// already carries: no heavier than 1.7x the heaviest of them, clear of the runway, and inside the stock envelope of a
/// closed bay. Hand-built offers (Groza, presets) never pass through here.
/// </summary>
internal static class StationFit
{
    public const float MaxMassRatio = 1.7f;
    public const float GroundClearanceM = 0.25f;
    public const float BaySlackM = 0.3f;
    public const float OverlapM = 0.25f;

    public static bool IsVanguard(string jsonKey) => jsonKey != null && jsonKey.StartsWith("VG_", StringComparison.Ordinal);

    /// <summary>Minimum centre-to-centre spacing for wide folded drone racks. Zero leaves adjacent hardpoints free.</summary>
    public static float RackSpacingM(string jsonKey) => jsonKey switch
    {
        "VG_Remora_ARM1_single" => 2.1f,
        "VG_Manta_Wing" => 3.0f,
        _ => 0f,
    };

    public static bool MassFits(float storeMass, float heaviestStock) => heaviestStock <= 0f || storeMass <= heaviestStock * MaxMassRatio;

    /// <summary>Lowest points and ground are heights in the aircraft's frame; ground is NaN when the gear is not trusted.</summary>
    public static bool ClearsGround(float storeLowest, float stockLowest, float ground) =>
        float.IsNaN(ground) || storeLowest >= stockLowest || storeLowest >= ground + GroundClearanceM;

    /// <summary>The prefab gear is trusted only if every stock store clears it (some prefabs keep their gear stowed).</summary>
    public static bool GearTrusted(float ground, float lowestStockAnywhere) => !float.IsNaN(ground) && lowestStockAnywhere >= ground;

    /// <summary>Doors close over a bay, so a store must not reach past the stock envelope below or along the sides.</summary>
    public static bool FitsBay(StoreBox store, StoreBox stock) =>
        store.MinX >= stock.MinX - BaySlackM && store.MaxX <= stock.MaxX + BaySlackM &&
        store.MinZ >= stock.MinZ - BaySlackM && store.MaxZ <= stock.MaxZ + BaySlackM &&
        store.MinY >= stock.MinY - BaySlackM;

    /// <summary>Two boxes in one frame overlap when they share more than <see cref="OverlapM"/> on every axis.</summary>
    public static bool Overlaps(StoreBox a, StoreBox b) =>
        Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > OverlapM &&
        Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > OverlapM &&
        Math.Min(a.MaxZ, b.MaxZ) - Math.Max(a.MinZ, b.MinZ) > OverlapM;
}
