using System;

namespace BoscaliSummer.Core.State;

/// <summary>
/// Unified sector archetype. Partitioner assigns structural archetypes (None, IndustrialHub,
/// AirHub, LogisticsNexus, FortifiedGate); economy overlays standing plant archetypes (1..4).
/// </summary>
internal enum WarSectorArchetype : byte
{
    None = 0,
    NuclearComplex = 1,
    FuelBasin = 2,
    MunitionsDepot = 3,
    ComponentsPlant = 4,
    IndustrialHub = 5,
    AirHub = 6,
    LogisticsNexus = 7,
    FortifiedGate = 8,
    CivicCenter = 9,
}

internal enum WarSectorOrderKind : byte
{
    Garrison = 0,
    Attack = 1,
    Reserve = 2,
}

internal enum WarSectorAnchorKind : byte
{
    Airfield = 0,
    Fortress = 1,
}

internal static class WarSectorArchetypeInfo
{
    public static string DefaultBonusTag(WarSectorArchetype archetype) => archetype switch
    {
        WarSectorArchetype.NuclearComplex => "NUC +25%",
        WarSectorArchetype.FuelBasin => "FUEL +20%",
        WarSectorArchetype.MunitionsDepot => "MUN +20%",
        WarSectorArchetype.ComponentsPlant => "CMP +20%",
        WarSectorArchetype.IndustrialHub => "IND +20%",
        WarSectorArchetype.AirHub => "AIR +15%",
        WarSectorArchetype.LogisticsNexus => "LOG +20%",
        WarSectorArchetype.FortifiedGate => "FORT +25%",
        WarSectorArchetype.CivicCenter => "CIV +25% MP",
        _ => string.Empty,
    };

    public static string BonusSummary(WarSectorArchetype archetype) => archetype switch
    {
        WarSectorArchetype.NuclearComplex => "+25% NUC | +10% CASH",
        WarSectorArchetype.FuelBasin => "+20% FUEL | +10% AIR PROD",
        WarSectorArchetype.MunitionsDepot => "+20% MUNITIONS | +10% ARMOR",
        WarSectorArchetype.ComponentsPlant => "+20% COMP | +15% SAM/AD",
        WarSectorArchetype.IndustrialHub => "+20% FACTORY | +10% CASH",
        WarSectorArchetype.AirHub => "+15% AIR PROD | AIRFIELD HUB",
        WarSectorArchetype.LogisticsNexus => "+20% SUPPLY | -5% OPS COST",
        WarSectorArchetype.FortifiedGate => "+25% GARRISON DEF",
        WarSectorArchetype.CivicCenter => "+25% MANPOWER | +10% CASH",
        _ => string.Empty,
    };

    public static bool IsPlantArchetype(WarSectorArchetype archetype) =>
        archetype is WarSectorArchetype.NuclearComplex
            or WarSectorArchetype.FuelBasin
            or WarSectorArchetype.MunitionsDepot
            or WarSectorArchetype.ComponentsPlant;
}

internal readonly struct WarSectorView
{
    public readonly int Id;
    public readonly string Code;
    public readonly string Name;
    public readonly WarSectorArchetype Archetype;
    public readonly string BonusTag;
    public readonly byte ResourceMask;
    public readonly byte Owner;
    public readonly byte ContenderOwner;
    public readonly float CaptureProgress01;
    public readonly bool IsContested;
    public readonly int AnchorZoneId;
    public readonly int[] ZoneIds;
    public readonly int[] NeighborSectorIds;
    public readonly float CenterX;
    public readonly float CenterZ;
    public readonly float Supply01;
    public readonly float Strength01;
    public readonly int FriendlyZones;
    public readonly int TotalZones;
    public readonly int AirbaseCount;
    public readonly int FactoryCount;
    public readonly int PortCount;
    public readonly int FriendlyGroupCount;
    public readonly int FriendlyUnitCount;
    public readonly int SpottedEnemyGroupCount;
    public readonly int AssignedGeneralId;
    public readonly WarSectorOrderKind Order;
    public readonly byte UrbanTier;
    public readonly bool HasTrenchLine;
    public readonly byte PlantMask;
    public readonly byte PlantStandingMask;
    public readonly short PlantRebuildSec;
    public readonly int Fuel;
    public readonly int Munitions;
    public readonly int Components;
    public readonly int Nuclear;
    public readonly int GdpMillions;
    public readonly int ManpowerPerMin;
    public readonly byte FactoryIntact;
    public readonly byte FactoryDamaged;
    public readonly float EconEfficiency01;
    public readonly bool UnderInterdiction;
    public readonly int CashPerMin;
    public readonly WarSectorAnchorKind AnchorKind;
    public readonly bool FortressIntact;
    public readonly float FortressX;
    public readonly float FortressZ;
    public readonly short FortressRebuildSec;

    public bool Exists => Id > 0;

    public WarSectorView(
        int id,
        string code,
        string name,
        WarSectorArchetype archetype,
        string bonusTag,
        byte resourceMask,
        byte owner,
        byte contenderOwner,
        float captureProgress01,
        bool isContested,
        int anchorZoneId,
        int[] zoneIds,
        int[] neighborSectorIds,
        float centerX,
        float centerZ,
        float supply01,
        float strength01,
        int friendlyZones,
        int totalZones,
        int airbaseCount,
        int factoryCount,
        int portCount,
        int friendlyGroupCount = 0,
        int friendlyUnitCount = 0,
        int spottedEnemyGroupCount = 0,
        int assignedGeneralId = 0,
        WarSectorOrderKind order = WarSectorOrderKind.Garrison,
        byte urbanTier = 0,
        bool hasTrenchLine = false,
        byte plantMask = 0,
        byte plantStandingMask = 0,
        short plantRebuildSec = 0,
        int fuel = 0,
        int munitions = 0,
        int components = 0,
        int nuclear = 0,
        int gdpMillions = 0,
        int manpowerPerMin = 0,
        byte factoryIntact = 0,
        byte factoryDamaged = 0,
        float econEfficiency01 = 1f,
        bool underInterdiction = false,
        int cashPerMin = 0,
        WarSectorAnchorKind anchorKind = WarSectorAnchorKind.Airfield,
        bool fortressIntact = false,
        float fortressX = 0f,
        float fortressZ = 0f,
        short fortressRebuildSec = 0)
    {
        Id = id;
        Code = code ?? string.Empty;
        Name = name ?? string.Empty;
        Archetype = archetype;
        BonusTag = bonusTag ?? string.Empty;
        ResourceMask = resourceMask;
        Owner = owner;
        ContenderOwner = contenderOwner;
        CaptureProgress01 = captureProgress01;
        IsContested = isContested;
        AnchorZoneId = anchorZoneId;
        ZoneIds = zoneIds ?? Array.Empty<int>();
        NeighborSectorIds = neighborSectorIds ?? Array.Empty<int>();
        CenterX = centerX;
        CenterZ = centerZ;
        Supply01 = supply01;
        Strength01 = strength01;
        FriendlyZones = friendlyZones;
        TotalZones = totalZones;
        AirbaseCount = airbaseCount;
        FactoryCount = factoryCount;
        PortCount = portCount;
        FriendlyGroupCount = friendlyGroupCount;
        FriendlyUnitCount = friendlyUnitCount;
        SpottedEnemyGroupCount = spottedEnemyGroupCount;
        AssignedGeneralId = assignedGeneralId;
        Order = order;
        UrbanTier = urbanTier;
        HasTrenchLine = hasTrenchLine;
        PlantMask = plantMask;
        PlantStandingMask = plantStandingMask;
        PlantRebuildSec = plantRebuildSec;
        Fuel = fuel;
        Munitions = munitions;
        Components = components;
        Nuclear = nuclear;
        GdpMillions = gdpMillions;
        ManpowerPerMin = manpowerPerMin;
        FactoryIntact = factoryIntact;
        FactoryDamaged = factoryDamaged;
        EconEfficiency01 = econEfficiency01;
        UnderInterdiction = underInterdiction;
        CashPerMin = cashPerMin;
        AnchorKind = anchorKind;
        FortressIntact = fortressIntact;
        FortressX = fortressX;
        FortressZ = fortressZ;
        FortressRebuildSec = fortressRebuildSec;
    }
}

internal readonly struct WarSectorLinkView
{
    public readonly int Id;
    public readonly int SectorA;
    public readonly int SectorB;
    public readonly float LengthM;
    public readonly float SupplyFlow01;
    public readonly bool IsSeaOrAirOnly;
    public readonly bool IsFrontline;
    public readonly float EntrenchProgress01;
    public readonly int[] ZoneLinkIds;
    public readonly float InterdictedUntil;
    public readonly bool HasActiveConvoy;
    public readonly byte ActiveConvoySide;

    public WarSectorLinkView(
        int id,
        int sectorA,
        int sectorB,
        float lengthM,
        float supplyFlow01,
        bool isSeaOrAirOnly,
        bool isFrontline,
        float entrenchProgress01,
        int[] zoneLinkIds,
        float interdictedUntil = 0f,
        bool hasActiveConvoy = false,
        byte activeConvoySide = 0)
    {
        Id = id;
        SectorA = sectorA;
        SectorB = sectorB;
        LengthM = lengthM;
        SupplyFlow01 = supplyFlow01;
        IsSeaOrAirOnly = isSeaOrAirOnly;
        IsFrontline = isFrontline;
        EntrenchProgress01 = entrenchProgress01;
        ZoneLinkIds = zoneLinkIds ?? Array.Empty<int>();
        InterdictedUntil = interdictedUntil;
        HasActiveConvoy = hasActiveConvoy;
        ActiveConvoySide = activeConvoySide;
    }
}

/// <summary>Client-derived sector frontier edge (pure geometry; not transmitted on the wire).</summary>
internal readonly struct WarSectorBorderEdge
{
    public readonly float Ax;
    public readonly float Az;
    public readonly float Bx;
    public readonly float Bz;
    public readonly int SectorA;
    public readonly int SectorB;
    public readonly bool IsCoast;

    public WarSectorBorderEdge(float ax, float az, float bx, float bz, int sectorA, int sectorB, bool isCoast)
    {
        Ax = ax;
        Az = az;
        Bx = bx;
        Bz = bz;
        SectorA = sectorA;
        SectorB = sectorB;
        IsCoast = isCoast;
    }
}
