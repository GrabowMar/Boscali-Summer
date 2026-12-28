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
    public const int MaximumSeedEnumeration = 4096;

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

/// <summary>
/// Fixed-size list of the enemy units one faction knows of, with last seen place and time, searchable by map cell; when
/// full, the least important and oldest entry gives way.
/// </summary>
internal sealed class KnownHostileTable
{
    // Two hostile armies of 900 vehicles plus their ships, aircraft and armed buildings.
    public const int DefaultCapacity = 2048;

    private readonly KnownHostile[] entries;
    private readonly int[] touched;
    private readonly Dictionary<uint, int> slots;
    // The ground entries by map cell (cell -> a slot, slot -> the next one), rebuilt by the first question after a change.
    private readonly Dictionary<int, int> cells = new Dictionary<int, int>(256);
    private readonly int[] nextInCell;
    private readonly int[] near;
    private bool cellsStale = true;
    private float minX, maxX, minZ, maxZ;
    private int count;
    private int generation;

    public KnownHostileTable(int capacity = DefaultCapacity)
    {
        if (capacity < 1) capacity = 1;
        entries = new KnownHostile[capacity];
        touched = new int[capacity];
        slots = new Dictionary<uint, int>(capacity);
        nextInCell = new int[capacity];
        near = new int[capacity];
    }

    public int Count => count;
    public int Capacity => entries.Length;
    public ref KnownHostile this[int index] => ref entries[index];
    public bool TryFind(uint id, out int slot) => slots.TryGetValue(id, out slot);

    /// <summary>Call after writing positions through the indexer.</summary>
    public void MarkMoved() => cellsStale = true;

    /// <summary>
    /// Slots of the known vehicles and buildings in the map cells a circle touches. The caller checks the exact distance.
    /// The buffer is good until the next call.
    /// </summary>
    public int[] NearGround(float x, float z, float radius, out int found)
    {
        if (cellsStale) IndexCells();
        found = 0;
        int lastX = ObservationGrid.CellOf(MathF.Min(x + radius, maxX)), lastZ = ObservationGrid.CellOf(MathF.Min(z + radius, maxZ));
        int firstZ = ObservationGrid.CellOf(MathF.Max(z - radius, minZ));
        for (int cx = ObservationGrid.CellOf(MathF.Max(x - radius, minX)); cx <= lastX; cx++)
        {
            for (int cz = firstZ; cz <= lastZ; cz++)
            {
                if (!cells.TryGetValue(ObservationGrid.Key(cx, cz), out int slot)) continue;
                for (; slot >= 0; slot = nextInCell[slot]) near[found++] = slot;
            }
        }
        return near;
    }

    private void IndexCells()
    {
        cellsStale = false;
        cells.Clear();
        minX = minZ = float.PositiveInfinity;
        maxX = maxZ = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            ref KnownHostile entry = ref entries[i];
            if (entry.Class != UnitClass.GroundVehicle && entry.Class != UnitClass.Building) continue;
            if (!float.IsFinite(entry.X) || !float.IsFinite(entry.Z)) continue;
            int key = ObservationGrid.Key(ObservationGrid.CellOf(entry.X), ObservationGrid.CellOf(entry.Z));
            nextInCell[i] = cells.TryGetValue(key, out int first) ? first : -1;
            cells[key] = i;
            minX = MathF.Min(minX, entry.X);
            maxX = MathF.Max(maxX, entry.X);
            minZ = MathF.Min(minZ, entry.Z);
            maxZ = MathF.Max(maxZ, entry.Z);
        }
    }

    public UpsertResult Upsert(in KnownHostile incoming)
    {
        cellsStale = true;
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
        cellsStale = true;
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
        cellsStale = true;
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

/// <summary>
/// Remembers when each patch of the map was last watched by a faction's own units, to tell scouted ground from unscouted;
/// holds times only, no enemy units.
/// </summary>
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

    public static int Key(int cx, int cz) => ((cx & 0xFFFF) << 16) | (cz & 0xFFFF);
}

internal static class AreaIntelReader
{
    public const float MobileMemorySeconds = 600f;
    public const float ContactMemorySeconds = 120f;

    public static AreaIntel Read(KnownHostileTable table, ObservationGrid grid, float x, float z, float radius, float now)
    {
        grid.Read(x, z, radius, now, out bool scouted, out float age);
        float power = 0f, antiTank = 0f, airDefence = 0f, artillery = 0f;
        float limit = radius * radius;
        int[] near = table.NearGround(x, z, radius, out int found);
        for (int i = 0; i < found; i++)
        {
            ref KnownHostile entry = ref table[near[i]];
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

    /// <summary>
    /// Nearest hostile ground unit known to be around a point (trucks and radars do not count), and the known ground
    /// strength within the radius. Mobile units not seen for two minutes are taken to have moved on.
    /// </summary>
    public static bool TryNearestThreat(
        KnownHostileTable table, float x, float z, float radius, float now, out float atX, out float atZ, out float power)
    {
        atX = atZ = power = 0f;
        float limit = radius * radius;
        float best = float.PositiveInfinity;
        int[] near = table.NearGround(x, z, radius, out int found);
        for (int i = 0; i < found; i++)
        {
            ref KnownHostile entry = ref table[near[i]];
            float dx = entry.X - x, dz = entry.Z - z;
            float sq = dx * dx + dz * dz;
            if (!(sq <= limit) || (!entry.Static && now - entry.SpottedAt > ContactMemorySeconds)) continue;
            power += ForceRoles.GroundWeight(entry.Role);
            if (sq >= best || entry.Class != UnitClass.GroundVehicle || entry.Role == ForceRole.Truck) continue;
            best = sq;
            atX = entry.X;
            atZ = entry.Z;
        }
        return best < float.PositiveInfinity;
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
