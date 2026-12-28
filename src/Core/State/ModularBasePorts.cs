using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum ModularBaseGeography : byte
{
    Sea = 0,
    Flat = 1,
    Mountain = 2,
}

internal readonly struct ModularBaseView
{
    public readonly string Id;
    public readonly string Name;
    public readonly ModularBaseGeography Geography;
    public readonly byte Tier;
    public readonly byte Side;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly float FootprintRadius;
    public readonly float Integrity01;
    public readonly float StructuralCap01;
    public readonly float RepairReserve01;
    public readonly int RebuildsUsed;
    public readonly int MaxRebuilds;
    public readonly int ActiveModules;
    public readonly int TotalModules;
    public readonly bool CoreAlive;
    public readonly bool Destroyed;
    public readonly bool RepairExhausted;
    public readonly bool HasPower;
    public readonly bool HasRadar;
    public readonly bool HasRepairBay;
    public readonly bool HasMunitions;
    public readonly float SlowdownRadiusM;
    public readonly float SlowdownFactor;

    public ModularBaseView(
        string id,
        string name,
        ModularBaseGeography geography,
        byte tier,
        byte side,
        float x,
        float y,
        float z,
        float footprintRadius,
        float integrity01,
        float structuralCap01,
        float repairReserve01,
        int rebuildsUsed,
        int maxRebuilds,
        int activeModules,
        int totalModules,
        bool coreAlive,
        bool destroyed,
        bool repairExhausted,
        bool hasPower,
        bool hasRadar,
        bool hasRepairBay,
        bool hasMunitions,
        float slowdownRadiusM,
        float slowdownFactor)
    {
        Id = id ?? string.Empty;
        Name = name ?? string.Empty;
        Geography = geography;
        Tier = tier;
        Side = side;
        X = x;
        Y = y;
        Z = z;
        FootprintRadius = footprintRadius;
        Integrity01 = integrity01;
        StructuralCap01 = structuralCap01;
        RepairReserve01 = repairReserve01;
        RebuildsUsed = rebuildsUsed;
        MaxRebuilds = maxRebuilds;
        ActiveModules = activeModules;
        TotalModules = totalModules;
        CoreAlive = coreAlive;
        Destroyed = destroyed;
        RepairExhausted = repairExhausted;
        HasPower = hasPower;
        HasRadar = hasRadar;
        HasRepairBay = hasRepairBay;
        HasMunitions = hasMunitions;
        SlowdownRadiusM = slowdownRadiusM;
        SlowdownFactor = slowdownFactor;
    }
}

internal interface IModularBasePort
{
    int Count { get; }
    IReadOnlyList<ModularBaseView> Snapshot();
    float SectorSlowdownFactor(byte side, float x, float z);
}
