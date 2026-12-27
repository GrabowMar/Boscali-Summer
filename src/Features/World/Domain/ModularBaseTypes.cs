using System;

namespace BoscaliSummer.Features.World.Domain;

internal enum BaseGeography : byte
{
    Sea = 0,
    Flat = 1,
    Mountain = 2,
}

internal enum BaseTier : byte
{
    T1 = 1,
    T2 = 2,
    T3 = 3,
}

internal enum BaseModuleRole : byte
{
    Foundation = 0,
    CoreCitadel = 1,
    RadarEw = 2,
    PowerCore = 3,
    RepairBay = 4,
    SamVls = 5,
    CiwsGun = 6,
    VtolPad = 7,
    MunitionsVault = 8,
}

internal readonly struct BaseSectionTag
{
    public readonly int MinTier;
    public readonly BaseModuleRole Role;
    public readonly string DisplayName;
    public readonly bool HasTag;

    public BaseSectionTag(int minTier, BaseModuleRole role, string displayName, bool hasTag)
    {
        MinTier = minTier < 1 ? 1 : (minTier > 3 ? 3 : minTier);
        Role = role;
        DisplayName = displayName ?? string.Empty;
        HasTag = hasTag;
    }
}

internal readonly struct BaseTierSpec
{
    public readonly BaseTier Tier;
    public readonly string Label;
    public readonly int ExpectedOuterModules;
    public readonly float HpMultiplier;
    public readonly float ArmorMultiplier;
    public readonly float RepairReserveMultiplier;
    public readonly int MaxRebuilds;
    public readonly float[] RebuildCeilings;
    public readonly int Value;
    public readonly float Slowdown;
    public readonly float SlowdownRadiusM;

    public BaseTierSpec(
        BaseTier tier,
        string label,
        int expectedOuterModules,
        float hpMultiplier,
        float armorMultiplier,
        float repairReserveMultiplier,
        int maxRebuilds,
        float[] rebuildCeilings,
        int value,
        float slowdown,
        float slowdownRadiusM)
    {
        Tier = tier;
        Label = label ?? string.Empty;
        ExpectedOuterModules = expectedOuterModules;
        HpMultiplier = hpMultiplier;
        ArmorMultiplier = armorMultiplier;
        RepairReserveMultiplier = repairReserveMultiplier;
        MaxRebuilds = maxRebuilds;
        RebuildCeilings = rebuildCeilings ?? Array.Empty<float>();
        Value = value;
        Slowdown = slowdown;
        SlowdownRadiusM = slowdownRadiusM;
    }

    public float CeilingAtRebuild(int zeroBasedRebuildIndex)
    {
        if (RebuildCeilings == null || RebuildCeilings.Length == 0) return 0f;
        if (zeroBasedRebuildIndex < 0) return RebuildCeilings[0];
        if (zeroBasedRebuildIndex >= RebuildCeilings.Length) return RebuildCeilings[RebuildCeilings.Length - 1];
        return RebuildCeilings[zeroBasedRebuildIndex];
    }
}

internal readonly struct BaseSynergyState
{
    public readonly bool HasPower;
    public readonly bool HasRadar;
    public readonly bool HasRepairBay;
    public readonly bool HasMunitions;
    public readonly float RepairRateMultiplier;
    public readonly float RadarRangeMultiplier;
    public readonly float WeaponAmmoMultiplier;
    public readonly float WeaponReloadMultiplier;

    public BaseSynergyState(
        bool hasPower,
        bool hasRadar,
        bool hasRepairBay,
        bool hasMunitions,
        float repairRateMultiplier,
        float radarRangeMultiplier,
        float weaponAmmoMultiplier,
        float weaponReloadMultiplier)
    {
        HasPower = hasPower;
        HasRadar = hasRadar;
        HasRepairBay = hasRepairBay;
        HasMunitions = hasMunitions;
        RepairRateMultiplier = repairRateMultiplier;
        RadarRangeMultiplier = radarRangeMultiplier;
        WeaponAmmoMultiplier = weaponAmmoMultiplier;
        WeaponReloadMultiplier = weaponReloadMultiplier;
    }
}

internal readonly struct BasePresetSite
{
    public readonly string Id;
    public readonly string Name;
    public readonly BaseGeography Geography;
    public readonly BaseTier Tier;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly float Heading;
    public readonly byte Side;
    public readonly int Seed;

    public BasePresetSite(
        string id,
        string name,
        BaseGeography geography,
        BaseTier tier,
        float x,
        float y,
        float z,
        float heading,
        byte side,
        int seed)
    {
        Id = id ?? string.Empty;
        Name = name ?? string.Empty;
        Geography = geography;
        Tier = tier;
        X = x;
        Y = y;
        Z = z;
        Heading = heading;
        Side = side;
        Seed = seed;
    }
}
