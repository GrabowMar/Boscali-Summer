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
    public const float WideClashM = 0.04f;
    public const float AutoSlackM = 0.15f;
    public const float AutoSideM = 0.25f, AutoLowM = 0.35f, AutoLongM = 0.5f;

    public static bool IsVanguard(string jsonKey) => jsonKey != null && jsonKey.StartsWith("VG_", StringComparison.Ordinal);

    /// <summary>Minimum centre-to-centre spacing for wide folded drone racks. Zero leaves adjacent hardpoints free.</summary>
    public static float RackSpacingM(string jsonKey) => jsonKey switch
    {
        "VG_Remora_ARM1_single" => 1.80f,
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

    /// <summary>Stores whose carriers are chosen by a rule of their own, or that fill a cargo hold: never fitted automatically.</summary>
    public static bool HasOwnRule(string jsonKey) =>
        jsonKey.StartsWith("VG_Remora", StringComparison.Ordinal) || jsonKey.StartsWith("VG_Manta", StringComparison.Ordinal) ||
        jsonKey.StartsWith("VG_Kestrel", StringComparison.Ordinal) || jsonKey.StartsWith("VG_Skywell", StringComparison.Ordinal) ||
        jsonKey.StartsWith("VG_Hamilcar", StringComparison.Ordinal) || jsonKey == "VG_Hadrian_Pallet";

    /// <summary>The Brawler's centre pylon (1; 0 is its built-in cannon) hangs behind the deeper nose: a gun there could only shoot into the cockpit.</summary>
    public static bool ShootsItsOwnNose(string jsonKey, string aircraftKey, int setIndex) =>
        aircraftKey == "CAS1" && setIndex == 1 && jsonKey is "VG_Lance_Pod" or VanguardMountMetadata.HailstormKey;

    /// <summary>Stores that run on the aircraft's electrical supply.</summary>
    public static bool NeedsPower(string jsonKey) => jsonKey is "VG_Sunspear" or "VG_Stormcell" or "VG_Watchtower" or "VG_Lance_Pod";

    /// <summary>
    /// Whether a store may be offered on a station that no carrier list names: within the weight the carrier lists allow, and
    /// inside the space the stock stores take up. An open pylon has some room to spare along and beside them, and below them too
    /// where the height above the runway is known; the wing above it and a closed bay have next to none.
    /// </summary>
    public static bool AutoFits(StoreBox store, float storeMass, StoreBox stock, float heaviestStock, bool closedBay, bool groundKnown)
    {
        float side = closedBay ? AutoSlackM : AutoSideM, along = closedBay ? AutoSlackM : AutoLongM, low = closedBay || !groundKnown ? AutoSlackM : AutoLowM;
        return heaviestStock > 0f && MassFits(storeMass, heaviestStock) &&
            store.MinX >= stock.MinX - side && store.MaxX <= stock.MaxX + side &&
            store.MinY >= stock.MinY - low && store.MaxY <= stock.MaxY + AutoSlackM &&
            store.MinZ >= stock.MinZ - along && store.MaxZ <= stock.MaxZ + along;
    }

    /// <summary>Two boxes in one frame overlap when they share more than <see cref="OverlapM"/> on every axis.</summary>
    public static bool Overlaps(StoreBox a, StoreBox b) =>
        Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > OverlapM &&
        Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > OverlapM &&
        Math.Min(a.MaxZ, b.MaxZ) - Math.Max(a.MinZ, b.MinZ) > OverlapM;

    /// <summary>True when a wide drone rack overlaps an adjacent station's hung store past <see cref="WideClashM"/> on every axis.</summary>
    public static bool Clashes(StoreBox a, StoreBox b) =>
        Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > WideClashM &&
        Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > WideClashM &&
        Math.Min(a.MaxZ, b.MaxZ) - Math.Max(a.MinZ, b.MinZ) > WideClashM;
}

/// <summary>
/// Fighter and strike underwing carriage policy for the flattened XQ-58V Remora (<c>VG_Remora_ARM1_single</c>),
/// plus MQ-14 Saker articulated rig constants verified against the Unity store bundle.
/// </summary>
internal static class RemoraCarrierRules
{
    public const string MountKey = "VG_Remora_ARM1_single";
    public const float SakerTailSlideM = 0.63f;
    public const float SakerCanardFoldDeg = 82f;

    public static bool IsAddedFighterStation(string aircraftKey, int setIndex) => aircraftKey switch
    {
        "BS_KR37Rosomakha" => setIndex == 3 || setIndex == 10,  // ST2 / ST9 outer wing pylons (scale 1.2, 2.46 m clearance, 2.16 m pitch)
        "BS_HX42Lingfeng" => setIndex == 8 || setIndex == 9,    // Port / Stbd outer wing pylons (2.07 m clearance; inner blocked when loaded)
        "CAS1" => setIndex == 4,                                // A-19 Brawler inner wing pylons (1000 kg, 1.51 m vanilla width envelope)
        "trainer" => setIndex == 1,                             // T/A-30 Compass inner wing pylons (750 kg, 2.14 m clearance)
        _ => false,
    };

    public static bool ShouldPruneStation(string aircraftKey, int setIndex) =>
        aircraftKey == "SmallFighter1" && setIndex == 4;        // FS-20 Vortex narrow outboard pylon; keeps [3] Inner wing pylons
}
