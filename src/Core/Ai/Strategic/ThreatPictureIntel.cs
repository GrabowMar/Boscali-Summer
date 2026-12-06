using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ai.Strategic;

internal enum ForceRole : byte
{
    Other = 0,
    Mbt,
    Ifv,
    Apc,
    AntiTank,
    AirDefence,
    Artillery,
    Truck,
    Emplacement,
}

internal static class ForceRoles
{
    public static ForceRole Classify(string code, bool building, float antiSurface, float antiAir)
    {
        switch (code)
        {
            case "MBT": return ForceRole.Mbt;
            case "IFV": return ForceRole.Ifv;
            case "APC":
            case "MRAP": return ForceRole.Apc;
            case "AT":
            case "ATGM": return ForceRole.AntiTank;
            case "SAM IR":
            case "SAM R":
            case "SPAAG":
            case "AA":
            case "AAA":
            case "MANPADS":
            case "LADS": return ForceRole.AirDefence;
            case "ARTY":
            case "MLRS":
            case "TBM": return ForceRole.Artillery;
            case "TRK":
            case "AMMO":
            case "FUEL":
            case "CMD":
            case "RDR":
            case "CEV": return ForceRole.Truck;
        }
        if (building) return ForceRole.Emplacement;
        if (antiSurface >= 0.5f) return ForceRole.AntiTank;
        if (antiAir >= 0.5f) return ForceRole.AirDefence;
        return ForceRole.Other;
    }

    public static float GroundWeight(ForceRole role)
    {
        switch (role)
        {
            case ForceRole.Mbt: return 1.2f;
            case ForceRole.Ifv: return 1.0f;
            case ForceRole.Apc: return 0.6f;
            case ForceRole.AntiTank: return 1.0f;
            case ForceRole.AirDefence: return 0.8f;
            case ForceRole.Artillery: return 0.5f;
            case ForceRole.Truck: return 0.1f;
            case ForceRole.Emplacement: return 0.5f;
            default: return 0.3f;
        }
    }
}

internal enum UnitClass : byte
{
    Other = 0,
    Aircraft = 1,
    GroundVehicle = 2,
    Ship = 3,
    Building = 4,
    Missile = 5,
}

internal enum UpsertResult : byte
{
    Added = 0,
    Updated = 1,
    Ignored = 2,
    Evicted = 3,
    Refused = 4,
}

internal static class KnownHostileFilter
{
    public const byte PriorityStatic = 0;
    public const byte PriorityMobile = 1;
    public const byte PriorityAirDefence = 2;
    public const int ReseedDrift = 16;
    public const int MaximumSeedEnumeration = 1024;

    public static bool Admits(UnitClass unitClass, bool hasWeaponOrRadar)
    {
        switch (unitClass)
        {
            case UnitClass.Aircraft:
            case UnitClass.GroundVehicle:
            case UnitClass.Ship:
                return true;
            case UnitClass.Building:
                return hasWeaponOrRadar;
            default:
                return false;
        }
    }

    public static bool IsSurface(UnitClass unitClass) =>
        unitClass == UnitClass.GroundVehicle || unitClass == UnitClass.Ship || unitClass == UnitClass.Building;

    public static byte Priority(bool airDefence, bool isStatic) =>
        airDefence ? PriorityAirDefence : isStatic ? PriorityStatic : PriorityMobile;

    public static bool NeedsReseed(int expected, int actual) => System.Math.Abs(actual - expected) > ReseedDrift;
}

internal struct KnownHostile
{
    public uint Id;
    public float X;
    public float Z;
    public float SpottedAt;
    public byte Priority;
    public bool Static;
    public UnitClass Class;
    public ForceRole Role;
    public short Profile;
    public bool PreWar;
    public bool Confirmed;
    public bool Emitting;
    public float DeadSince;
}

internal sealed class KnownHostileTable
{
    public const int DefaultCapacity = 768;

    private readonly KnownHostile[] entries;
    private readonly int[] touched;
    private readonly Dictionary<uint, int> slots;
    private int count;
    private int generation;

    public KnownHostileTable(int capacity = DefaultCapacity)
    {
        if (capacity < 1) capacity = 1;
        entries = new KnownHostile[capacity];
        touched = new int[capacity];
        slots = new Dictionary<uint, int>(capacity);
    }

    public int Count => count;
    public int Capacity => entries.Length;
    public ref KnownHostile this[int index] => ref entries[index];
    public bool TryFind(uint id, out int slot) => slots.TryGetValue(id, out slot);

    public UpsertResult Upsert(in KnownHostile incoming)
    {
        if (slots.TryGetValue(incoming.Id, out int slot))
        {
            touched[slot] = generation;
            ref KnownHostile existing = ref entries[slot];

            if (incoming.PreWar && !existing.PreWar) return UpsertResult.Ignored;
            bool preWar = existing.PreWar || incoming.PreWar;
            bool confirmed = existing.Confirmed || incoming.Confirmed;
            existing = incoming;
            existing.PreWar = preWar;
            existing.Confirmed = confirmed;
            return UpsertResult.Updated;
        }
        if (count < entries.Length)
        {
            Place(count++, incoming);
            return UpsertResult.Added;
        }
        int victim = LowestRankOldest();
        ref KnownHostile weakest = ref entries[victim];
        if (weakest.Priority > incoming.Priority ||
            (weakest.Priority == incoming.Priority && !(weakest.SpottedAt < incoming.SpottedAt)))
            return UpsertResult.Refused;
        slots.Remove(weakest.Id);
        Place(victim, incoming);
        return UpsertResult.Evicted;
    }

    public bool Remove(uint id)
    {
        if (!slots.TryGetValue(id, out int slot)) return false;
        slots.Remove(id);
        int last = --count;
        if (slot != last)
        {
            entries[slot] = entries[last];
            touched[slot] = touched[last];
            slots[entries[slot].Id] = slot;
        }
        entries[last] = default;
        return true;
    }

    public void BeginSweep() => generation++;

    public int SweepUnseenConfirmed()
    {
        int removed = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            if (!entries[i].Confirmed || touched[i] == generation) continue;
            Remove(entries[i].Id);
            removed++;
        }
        return removed;
    }

    public void Clear()
    {
        Array.Clear(entries, 0, count);
        slots.Clear();
        count = 0;
    }

    private void Place(int slot, in KnownHostile entry)
    {
        entries[slot] = entry;
        touched[slot] = generation;
        slots[entry.Id] = slot;
    }

    private int LowestRankOldest()
    {
        int best = 0;
        for (int i = 1; i < count; i++)
        {
            if (entries[i].Priority < entries[best].Priority ||
                (entries[i].Priority == entries[best].Priority && entries[i].SpottedAt < entries[best].SpottedAt))
                best = i;
        }
        return best;
    }
}

internal sealed class ObservationGrid
{
    public const float CellMetres = 2000f;
    public const int DefaultCapacity = 4096;
    public const float ScoutedSeconds = 240f;
    public const float GroundRadius = 6000f;
    public const float AircraftRadius = 10000f;
    public const float RadarRadius = 15000f;

    private readonly Dictionary<int, float> stamps;
    private readonly HashSet<long> passSources = new HashSet<long>();
    private readonly int capacity;

    public ObservationGrid(int capacity = DefaultCapacity)
    {
        this.capacity = capacity < 1 ? 1 : capacity;
        stamps = new Dictionary<int, float>(this.capacity);
    }

    public bool Overflowed { get; private set; }

    public static int CellOf(float metres) => (int)MathF.Floor(metres / CellMetres);

    public void BeginPass() => passSources.Clear();

    public void Stamp(float x, float z, float radius, float now)
    {
        if (float.IsNaN(x) || float.IsNaN(z) || float.IsNaN(now) || !(radius > 0f)) return;
        int cx = CellOf(x), cz = CellOf(z);
        long source = ((long)(uint)Key(cx, cz) << 8) | (uint)((int)(radius / 1000f) & 0xFF);
        if (!passSources.Add(source)) return;
        int reach = (int)MathF.Ceiling(radius / CellMetres);
        float limit = radius * radius;
        for (int ix = cx - reach; ix <= cx + reach; ix++)
        {
            for (int iz = cz - reach; iz <= cz + reach; iz++)
            {
                float dx = (ix - cx) * CellMetres, dz = (iz - cz) * CellMetres;
                if (dx * dx + dz * dz > limit) continue;
                int key = Key(ix, iz);
                if (stamps.TryGetValue(key, out float previous))
                {
                    if (now > previous) stamps[key] = now;
                    continue;
                }
                if (stamps.Count >= capacity) { Overflowed = true; continue; }
                stamps.Add(key, now);
            }
        }
    }

    public float LastStamp(float x, float z, float radius)
    {
        if (float.IsNaN(x) || float.IsNaN(z)) return float.NaN;
        if (!(radius > 0f)) radius = 0f;
        int cx = CellOf(x), cz = CellOf(z);
        int reach = (int)MathF.Ceiling(radius / CellMetres);
        float limit = radius * radius;
        float best = float.NaN;
        for (int ix = cx - reach; ix <= cx + reach; ix++)
        {
            for (int iz = cz - reach; iz <= cz + reach; iz++)
            {
                if (ix != cx || iz != cz)
                {
                    float dx = (ix + 0.5f) * CellMetres - x, dz = (iz + 0.5f) * CellMetres - z;
                    if (dx * dx + dz * dz > limit) continue;
                }
                if (stamps.TryGetValue(Key(ix, iz), out float stamp) && (float.IsNaN(best) || stamp > best))
                    best = stamp;
            }
        }
        return best;
    }

    public void Read(float x, float z, float radius, float now, out bool scouted, out float ageSeconds)
    {
        float stamp = LastStamp(x, z, radius);
        if (float.IsNaN(stamp))
        {
            scouted = false;
            ageSeconds = float.NaN;
            return;
        }
        ageSeconds = now - stamp > 0f ? now - stamp : 0f;
        scouted = ageSeconds <= ScoutedSeconds;
    }

    public void Clear()
    {
        stamps.Clear();
        passSources.Clear();
        Overflowed = false;
    }

    private static int Key(int cx, int cz) => ((cx & 0xFFFF) << 16) | (cz & 0xFFFF);
}

internal static class AreaIntelReader
{
    public const float MobileMemorySeconds = 600f;

    public static AreaIntel Read(KnownHostileTable table, ObservationGrid grid, float x, float z, float radius, float now)
    {
        grid.Read(x, z, radius, now, out bool scouted, out float age);
        float power = 0f, antiTank = 0f, airDefence = 0f, artillery = 0f;
        float limit = radius * radius;
        for (int i = 0; i < table.Count; i++)
        {
            ref KnownHostile entry = ref table[i];
            if (entry.Class != UnitClass.GroundVehicle && entry.Class != UnitClass.Building) continue;
            if (!entry.Static && now - entry.SpottedAt > MobileMemorySeconds) continue;
            float dx = entry.X - x, dz = entry.Z - z;
            if (dx * dx + dz * dz > limit) continue;
            float weight = ForceRoles.GroundWeight(entry.Role);
            power += weight;
            switch (entry.Role)
            {
                case ForceRole.AntiTank: antiTank += weight; break;
                case ForceRole.AirDefence: airDefence += weight; break;
                case ForceRole.Artillery: artillery += weight; break;
            }
        }
        return new AreaIntel(scouted, age, power, antiTank, airDefence, artillery);
    }
}

internal static class PreWarRules
{
    public const float SeedDelaySeconds = 30f;

    public static bool Qualifies(bool missionPlaced, bool isStatic, UnitClass unitClass, bool airDefence) =>
        missionPlaced && isStatic && airDefence &&
        (unitClass == UnitClass.GroundVehicle || unitClass == UnitClass.Building);

    public static bool ShouldDrop(float deadSince, float lastStamp) =>
        !float.IsNaN(deadSince) && !float.IsNaN(lastStamp) && lastStamp > deadSince;
}
