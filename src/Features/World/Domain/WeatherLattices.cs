using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal sealed class BaseHeightField
{
    public const float LargeScale = 40000f, SmallScale = 20000f;
    public const float Gain = 2.6f;
    private const uint SaltMix = 0x5BE0CD19u;

    private readonly uint salt;
    private readonly int[] cellX = { int.MinValue, int.MinValue }, cellZ = new int[2];
    private readonly float[] corners = new float[8];

    public BaseHeightField(uint layoutSeed)
    {
        LayoutSeed = layoutSeed;
        salt = layoutSeed ^ SaltMix;
    }

    public uint LayoutSeed { get; }

    public float At(float qx, float qz)
    {
        float n = 0.65f * Octave(0, qx / LargeScale, qz / LargeScale) + 0.35f * Octave(1, qx / SmallScale + 17.3f, qz / SmallScale - 9.1f);
        return Scalar.Clamp((n - 0.5f) * Gain, -1f, 1f);
    }

    private float Octave(int octave, float x, float z)
    {
        int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
        int c = octave * 4;
        if (ix != cellX[octave] || iz != cellZ[octave])
        {
            cellX[octave] = ix;
            cellZ[octave] = iz;
            corners[c] = LatticeHash.Unit(salt, ix, iz, 0, octave);
            corners[c + 1] = LatticeHash.Unit(salt, ix + 1, iz, 0, octave);
            corners[c + 2] = LatticeHash.Unit(salt, ix, iz + 1, 0, octave);
            corners[c + 3] = LatticeHash.Unit(salt, ix + 1, iz + 1, 0, octave);
        }
        float tx = x - ix, tz = z - iz;
        float ux = tx * tx * tx * (tx * (tx * 6f - 15f) + 10f), uz = tz * tz * tz * (tz * (tz * 6f - 15f) + 10f);
        float a = corners[c], b = corners[c + 1], cc = corners[c + 2], d = corners[c + 3];
        return a + (b - a) * ux + (cc - a) * uz + (a - b - cc + d) * ux * uz;
    }
}

internal readonly struct LatticeSource
{
    public LatticeSource(uint salt, uint layoutSeed, TapeSampler tape, TapeFrame frame, MarkerSet markers = null, float tropopause = CloudHeights.ReferenceTropopause,
        bool outbreaks = false)
    {
        Tropopause = tropopause;
        Markers = markers;
        Salt = salt;
        LayoutSeed = layoutSeed;
        Tape = tape;
        Frame = frame;

        SkyParams constant = tape.IsValid && tape.IsConstant ? tape.At(0f) : default;
        ConstantCumulusLevel = tape.IsValid && tape.IsConstant ? constant.CumulusLevel : -1f;
        ConstantConvective = tape.IsValid && tape.IsConstant ? constant.Convective : -1f;

        CandidateBound = tape.IsValid && tape.IsConstant ? SkyArchetypes.Genus(tape.GenusAt(0f)).Candidates : CumulusLattice.MaxCandidates;
        TapeRevision = tape.IsValid ? tape.Tape.Revision : 0;
        Outbreaks = outbreaks;
    }

    public readonly int TapeRevision;

    public readonly float Tropopause;
    // Local storms: outbreaks of a few cells that stand where they please, whatever the sky along the wind says.
    public readonly bool Outbreaks;
    public bool NoStorms => ConstantConvective == 0f && !Outbreaks;

    public bool ResolvesLike(in LatticeSource other) =>
        Outbreaks == other.Outbreaks && Tropopause == other.Tropopause && Salt == other.Salt && LayoutSeed == other.LayoutSeed && ReferenceEquals(Markers, other.Markers) &&
        ReferenceEquals(Tape.Tape, other.Tape.Tape) && TapeRevision == other.TapeRevision &&
        SameBits(Frame.UX, other.Frame.UX) && SameBits(Frame.UZ, other.Frame.UZ) && SameBits(Frame.Amplitude, other.Frame.Amplitude) &&
        SameBits(Frame.Wavelength, other.Frame.Wavelength) && SameBits(Frame.Phase, other.Frame.Phase);

    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    public readonly uint Salt;
    public readonly uint LayoutSeed;
    public readonly TapeSampler Tape;
    public readonly TapeFrame Frame;
    public readonly MarkerSet Markers;
    public readonly float ConstantCumulusLevel, ConstantConvective;
    public readonly int CandidateBound;
}

internal static class LatticeHash
{
    public static uint Hash(uint salt, int gx, int gz, int k, int slot) => HashIn(CellPrefix(salt, gx, gz), k, slot);

    public static uint CellPrefix(uint salt, int gx, int gz)
    {
        unchecked { return Round(Round(salt, (uint)gx), (uint)gz); }
    }

    public static uint HashIn(uint prefix, int k, int slot)
    {
        unchecked
        {
            uint h = Round(prefix, (uint)((k << 8) | slot));
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            return h ^ (h >> 16);
        }
    }

    private static uint Round(uint h, uint word)
    {
        unchecked
        {
            word *= 0xCC9E2D51u;
            word = (word << 15) | (word >> 17);
            word *= 0x1B873593u;
            h ^= word;
            h = (h << 13) | (h >> 19);
            return h * 5u + 0xE6546B64u;
        }
    }

    public static float Unit(uint salt, int gx, int gz, int k, int slot) => UnitIn(CellPrefix(salt, gx, gz), k, slot);
    public static float UnitIn(uint prefix, int k, int slot) => (HashIn(prefix, k, slot) >> 8) * (1f / 16777216f);

    public static float RangeIn(uint prefix, int k, int slot, float min, float max) =>
        min + (max - min) * UnitIn(prefix, k, slot);

    public static int CellOf(float q, float cell) => (int)Math.Floor(q / cell);
}

/// <summary>
/// Remembers which cumulus groups or storm cells each weather grid square holds, so repeated samples skip the random
/// generation; a reset only bumps a stamp.
/// </summary>
internal sealed class CellCache<T> where T : struct
{
    private struct Entry { public int Gx, Gz, Stamp, Count; public T[] Items; }

    private readonly Entry[][] chunks;
    private readonly int mask, shift, chunkMask;
    private int stamp = 1;
    private const int ChunkSlots = 64;

    public CellCache(int slots = 8192)
    {
        if (slots < 2 || (slots & (slots - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(slots));
        int size = Math.Min(slots, ChunkSlots);
        for (int s = size; s > 1; s >>= 1) shift++;
        chunkMask = size - 1;
        chunks = new Entry[slots / size][];
        mask = slots - 1;
    }

    private ref Entry Writable(int slot)
    {
        Entry[] chunk = chunks[slot >> shift] ?? (chunks[slot >> shift] = new Entry[chunkMask + 1]);
        return ref chunk[slot & chunkMask];
    }

    public void Reset() => stamp++;

    public void Release()
    {
        stamp++;
        Array.Clear(chunks, 0, chunks.Length);
    }

    public bool TryGet(int gx, int gz, out T[] items, out int count)
    {
        int slot = Slot(gx, gz);
        Entry[] chunk = chunks[slot >> shift];
        if (chunk != null)
        {
            ref Entry e = ref chunk[slot & chunkMask];
            if (e.Stamp == stamp && e.Gx == gx && e.Gz == gz) { items = e.Items; count = e.Count; return true; }
        }
        items = null;
        count = 0;
        return false;
    }

    public T[] Reserve(int gx, int gz, int capacity)
    {
        ref Entry e = ref Writable(Slot(gx, gz));
        if (e.Items == null || e.Items.Length < capacity) e.Items = new T[capacity];
        return e.Items;
    }

    public void Commit(int gx, int gz, int count)
    {
        ref Entry e = ref Writable(Slot(gx, gz));
        e.Gx = gx;
        e.Gz = gz;
        e.Count = count;
        e.Stamp = stamp;
    }

    private int Slot(int gx, int gz)
    {
        unchecked
        {
            uint h = (uint)gx * 0x9E3779B1u + (uint)gz * 0x85EBCA6Bu;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 13;
            return (int)(h & (uint)mask);
        }
    }
}

internal struct CumulusGroup
{
    public int Gx, Gz, K;
    public LowGenus Genus;
    public float X, Z;
    public float Radius, Aspect;
    public float AxisX, AxisZ;
    public float Rank, Level, Strength;
    public float TopDepth;
    public float Reach;
    public int BlobCount;
    public float B0X, B0Z, B0R, B1X, B1Z, B1R, B2X, B2Z, B2R, B3X, B3Z, B3R, B4X, B4Z, B4R, B5X, B5Z, B5R, B6X, B6Z, B6R;

    public float CoverAt(float qx, float qz)
    {
        if (Strength <= 0f) return 0f;
        float dx = qx - X, dz = qz - Z;
        if (dx * dx + dz * dz >= Reach * Reach) return 0f;
        float a = (dx * AxisX + dz * AxisZ) / Aspect, c = -dx * AxisZ + dz * AxisX;
        float m = BlobCover(a - B0X, c - B0Z, B0R);
        m = Math.Max(m, BlobCover(a - B1X, c - B1Z, B1R));
        m = Math.Max(m, BlobCover(a - B2X, c - B2Z, B2R));
        if (BlobCount > 3)
        {
            m = Math.Max(m, BlobCover(a - B3X, c - B3Z, B3R));
            if (BlobCount > 4)
            {
                m = Math.Max(m, BlobCover(a - B4X, c - B4Z, B4R));
                if (BlobCount > 5)
                {
                    m = Math.Max(m, BlobCover(a - B5X, c - B5Z, B5R));
                    if (BlobCount > 6) m = Math.Max(m, BlobCover(a - B6X, c - B6Z, B6R));
                }
            }
        }
        return m * Strength;
    }

    internal void SetBlob(int index, float ox, float oz, float r)
    {
        switch (index)
        {
            case 0: B0X = ox; B0Z = oz; B0R = r; break;
            case 1: B1X = ox; B1Z = oz; B1R = r; break;
            case 2: B2X = ox; B2Z = oz; B2R = r; break;
            case 3: B3X = ox; B3Z = oz; B3R = r; break;
            case 4: B4X = ox; B4Z = oz; B4R = r; break;
            case 5: B5X = ox; B5Z = oz; B5R = r; break;
            default: B6X = ox; B6Z = oz; B6R = r; break;
        }
    }

    private static float BlobCover(float x, float z, float radius)
    {
        float d2 = x * x + z * z, r2 = radius * radius;
        if (d2 >= r2) return 0f;
        float q = 1f - d2 / r2;
        return q > 0f ? q * q : 0f;
    }
}

/// <summary>
/// Scatters fair-weather cumulus groups and cloud streets over an endless seeded grid, and tells how much cumulus cover
/// stands above a point.
/// </summary>
internal static class CumulusLattice
{
    public const float Cell = 12000f;
    public const int Half = 2;
    public const int MaxCandidates = 20;
    public const float StreetThreshold = 0.3f;
    public const float StreetAspectMin = 3f, StreetAspectMax = 6f;
    public const float StreetReach = 19200f;
    public const float ActiveStrength = 0.5f;

    private const uint SaltMix = 0x6A09E667u;
    private const int SlotCount = 0, SlotX = 1, SlotZ = 2, SlotRank = 3, SlotRadius = 4, SlotAspect = 5, SlotAxis = 6,
        SlotBlobs = 7, SlotTop = 8, SlotBlob = 16;

    [ThreadStatic] private static CumulusGroup[] scratch;

    private static bool Candidate(in LatticeSource src, uint prefix, float uCell, int gx, int gz, int k, bool dropWeak, ref CumulusGroup g)
    {
        if (k >= (int)(uCell * (MaxCandidates + 1))) return false;
        float x = (gx + LatticeHash.UnitIn(prefix, k, SlotX)) * Cell;
        float z = (gz + LatticeHash.UnitIn(prefix, k, SlotZ)) * Cell;
        float s = src.Frame.STape(x, z);
        LowGenus genus = src.Tape.GenusAt(s);
        ref readonly GenusRow table = ref SkyArchetypes.GenusRef(genus);
        if (k >= (int)(uCell * (table.Candidates + 1))) return false;
        src.Tape.Locate(s, out int at0, out int at1, out float w);

        float rank = LatticeHash.UnitIn(prefix, k, SlotRank);
        float level = src.Tape.Level(at0, at1, w);
        float strength = WeatherMath.Smoothstep(rank * 0.7f, rank * 0.7f + 0.35f, level);
        if (dropWeak && !(strength > 0f)) return false;
        bool street = src.Tape.Column(SkyColumns.StreetsAt, at0, at1, w) >= StreetThreshold;
        float aspect = street
            ? LatticeHash.RangeIn(prefix, k, SlotAspect, StreetAspectMin, StreetAspectMax)
            : LatticeHash.RangeIn(prefix, k, SlotAspect, 1f, Math.Max(1f, table.AspectMax));
        float rMin = table.RadiusMin * 1000f, rMax = table.RadiusMax * 1000f;
        if (street) rMax = Math.Max(rMin, Math.Min(rMax, StreetReach / aspect));
        float radius = LatticeHash.RangeIn(prefix, k, SlotRadius, rMin, rMax);
        float spread = street ? 0.14f : 0.28f;
        float turn = LatticeHash.RangeIn(prefix, k, SlotAxis, -spread, spread);
        float cos = (float)Math.Cos(turn), sin = (float)Math.Sin(turn);

        g = default;
        g.Gx = gx; g.Gz = gz; g.K = k;
        g.Genus = genus;
        g.X = x; g.Z = z;
        g.Radius = radius; g.Aspect = aspect;
        g.AxisX = src.Frame.UX * cos - src.Frame.UZ * sin;
        g.AxisZ = src.Frame.UX * sin + src.Frame.UZ * cos;
        g.Rank = rank;
        g.Level = level;
        g.Strength = strength;
        g.TopDepth = LatticeHash.RangeIn(prefix, k, SlotTop, 0.65f, 1.10f) * Math.Max(0f, src.Tape.Column(SkyColumns.PuffDepthAt, at0, at1, w));
        g.BlobCount = 3 + Math.Min(4, (int)(LatticeHash.UnitIn(prefix, k, SlotBlobs) * 5f));
        float reach = 0f;
        for (int j = 0; j < g.BlobCount; j++)
        {
            float angle = LatticeHash.UnitIn(prefix, k, SlotBlob + 4 * j) * 2f * (float)Math.PI;
            float dist = radius * LatticeHash.RangeIn(prefix, k, SlotBlob + 4 * j + 1, 0f, 0.5f);
            float r = radius * LatticeHash.RangeIn(prefix, k, SlotBlob + 4 * j + 2, 0.5f, 0.75f);
            g.SetBlob(j, dist * (float)Math.Cos(angle), dist * (float)Math.Sin(angle), r);
            reach = Math.Max(reach, dist + r);
        }
        g.Reach = reach * aspect;
        return true;
    }

    public static int ResolveCell(in LatticeSource src, int gx, int gz, CumulusGroup[] into)
    {
        if (src.ConstantCumulusLevel == 0f) return 0;
        uint prefix = LatticeHash.CellPrefix(src.Salt ^ SaltMix, gx, gz);
        float uCell = LatticeHash.UnitIn(prefix, 0, SlotCount);

        int candidates = Math.Min((int)(uCell * (MaxCandidates + 1)), src.CandidateBound), count = 0;
        CumulusGroup g = default;
        for (int k = 0; k < candidates; k++)
            if (Candidate(src, prefix, uCell, gx, gz, k, true, ref g)) into[count++] = g;
        return count;
    }

    public static int Fetch(in LatticeSource src, CellCache<CumulusGroup> cache, int gx, int gz, out CumulusGroup[] items)
    {
        if (cache != null && cache.TryGet(gx, gz, out items, out int cached)) return cached;
        items = cache != null ? cache.Reserve(gx, gz, Math.Max(1, Math.Min(MaxCandidates, src.CandidateBound))) : scratch ??= new CumulusGroup[MaxCandidates];
        int count = ResolveCell(src, gx, gz, items);
        if (cache != null) cache.Commit(gx, gz, count);
        return count;
    }

    public static int CountActive(in LatticeSource src, CellCache<CumulusGroup> cache, float qx, float qz, float range)
    {
        int rings = (int)Math.Ceiling(range / Cell) + 1, total = 0;
        int cx = LatticeHash.CellOf(qx, Cell), cz = LatticeHash.CellOf(qz, Cell);
        float r2 = range * range;
        for (int gz = cz - rings; gz <= cz + rings; gz++)
        for (int gx = cx - rings; gx <= cx + rings; gx++)
        {
            int n = Fetch(src, cache, gx, gz, out CumulusGroup[] items);
            for (int i = 0; i < n; i++)
            {
                float dx = items[i].X - qx, dz = items[i].Z - qz;
                if (items[i].Strength >= ActiveStrength && dx * dx + dz * dz <= r2) total++;
            }
        }
        return total;
    }

    public sealed class Neighbourhood
    {
        public readonly CumulusGroup[] Items = new CumulusGroup[(2 * Half + 1) * (2 * Half + 1) * MaxCandidates];
        public int Count;
        private int cellX = int.MinValue, cellZ;

        public void Reset() => cellX = int.MinValue;

        public void Refresh(in LatticeSource src, CellCache<CumulusGroup> cache, float qx, float qz)
        {
            int x = LatticeHash.CellOf(qx, Cell), z = LatticeHash.CellOf(qz, Cell);
            if (x == cellX && z == cellZ) return;
            cellX = x; cellZ = z; Count = 0;
            if (src.ConstantCumulusLevel == 0f) return;
            float midX = (x + 0.5f) * Cell, midZ = (z + 0.5f) * Cell, slack = 0.7072f * Cell;
            for (int gz = z - Half; gz <= z + Half; gz++)
            for (int gx = x - Half; gx <= x + Half; gx++)
            {
                int n = Fetch(src, cache, gx, gz, out CumulusGroup[] items);
                for (int i = 0; i < n; i++)
                {
                    float dx = items[i].X - midX, dz = items[i].Z - midZ, reach = items[i].Reach + slack;
                    if (dx * dx + dz * dz <= reach * reach) Items[Count++] = items[i];
                }
            }
        }
    }

    public static void Sample(in LatticeSource src, CellCache<CumulusGroup> cache, Neighbourhood near, float qx, float qz,
        out float clear, out float shape, out float crownDepth)
    {
        clear = 1f; shape = 0f; crownDepth = 0f;
        near.Refresh(src, cache, qx, qz);
        for (int i = 0; i < near.Count; i++)
        {
            float c = near.Items[i].CoverAt(qx, qz);
            if (c <= 0f) continue;
            clear *= 1f - c;
            if (c > shape) shape = c;
            float crown = near.Items[i].TopDepth * (float)Math.Pow(c, 0.65);
            if (crown > crownDepth) crownDepth = crown;
        }
    }
}

/// <summary>
/// One thunderstorm with its position, radius and strength; gives rain, cover, updraught, downburst wind, turbulence and
/// lightning weight by distance from its core.
/// </summary>
internal struct StormCell
{
    public const float CoverSupport = 2.9f, HaloSupport = 5.5f, WindSupport = 4f, LightningSupport = 6f;

    public int Gx, Gz, K;
    public uint Seed;
    public float X, Z;
    public float Radius, Rank, Level, Strength;
    public float Base, Depth, Tropopause;
    public float PeakRain;
    public float LightningPeak;
    public bool Severe, Hail;

    private const float AnvilLong = 5.2f, AnvilWide = 3.0f, AnvilOff = 0.44f;

    public float Reach => Math.Max(LightningSupport, Anvil > 0f ? AnvilLong * (1f + AnvilOff) : 0f) * Radius;
    public float Top => Base + Depth * WeatherMath.Smoothstep(0.1f, 0.6f, Strength);
    public float LightningRate => LightningPeak * WeatherMath.Smoothstep(0.55f, 0.85f, Strength);
    public float UpdraftLevel => WeatherMath.Smoothstep(0.05f, 0.3f, Strength) * (1f - WeatherMath.Smoothstep(0.5f, 0.9f, Strength));
    public float DowndraftLevel => WeatherMath.Smoothstep(0.4f, 0.7f, Strength);

    public float Distance(float x, float z)
    {
        float dx = x - X, dz = z - Z;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    public float RainAtDistance(float d)
    {
        if (d >= HaloSupport * Radius) return 0f;
        float core = WeatherMath.Gauss(d, Radius) * Taper(d, CoverSupport * Radius);
        float halo = 0.12f * WeatherMath.Gauss(d, 2.5f * Radius) * Taper(d, HaloSupport * Radius);
        return PeakRain * Strength * (core + halo);
    }

    public float CoverAtDistance(float d)
    {
        if (Strength <= 0f) return 0f;
        return Strength * (1f - WeatherMath.Smoothstep(Radius, 2.2f * Radius, d));
    }

    public float ShapeAtDistance(float d) =>
        d >= CoverSupport * Radius ? 0f : Strength * WeatherMath.Gauss(d, 1.4f * Radius) * Taper(d, CoverSupport * Radius);

    private float Girth => Radius * Scalar.Lerp(0.5f, 1f, Strength);

    // The tower's footprint for the cloud maps: 1 on its axis, 0.5 at 1.7 radii and 0 at 3.4. FlightCloud.shader stands the tower on it (StormTower).
    public float FootprintAt(float d) => Math.Max(0f, 1f - d / (3.4f * Girth));

    // Only a storm that reaches the tropopause spreads an anvil.
    public float Anvil => WeatherMath.Smoothstep(0.75f, 0.92f, Top / Tropopause);

    // The anvil's own field: 1 over the tower, falling to 0 at the rim of an ellipse that is drawn out downwind (AnvilProfile in FlightCloud.shader).
    public float AnvilAt(float dx, float dz, float downwindX, float downwindZ)
    {
        float spread = Anvil;
        if (spread <= 0f) return 0f;
        float r = Girth, along = (dx * downwindX + dz * downwindZ) / (AnvilLong * r), across = (dz * downwindX - dx * downwindZ) / (AnvilWide * r);
        float far = (float)Math.Sqrt(along * along + across * across);
        if (far < 1e-4f) return spread;
        float c = along / far * AnvilOff, rim = c + (float)Math.Sqrt(c * c + 1f - AnvilOff * AnvilOff);
        return spread * Math.Max(0f, 1f - far / rim);
    }

    public float CoreAtDistance(float d) =>
        d >= CoverSupport * Radius ? 0f : Strength * WeatherMath.Gauss(d, Radius) * Taper(d, CoverSupport * Radius);

    public float LightningWeightAtDistance(float d)
    {
        if (d >= LightningSupport * Radius) return 0f;
        return (float)Math.Exp(-(d * d) / (9f * Radius * Radius)) * (1f - WeatherMath.Smoothstep(3f * Radius, 6f * Radius, d));
    }

    public void WindAtOffset(float dx, float dz, float d, out float outX, out float outZ, out float vertical, out float turbulence)
    {
        outX = outZ = vertical = turbulence = 0f;
        if (d >= WindSupport * Radius) return;
        float taper = Taper(d, WindSupport * Radius);
        float down = DowndraftLevel, up = UpdraftLevel;

        float rising = up == 0f ? 0f : 6f * up * WeatherMath.Gauss(d, Radius);
        float sinking = down == 0f ? 0f : 8f * down * WeatherMath.Gauss(d, Radius * 0.8f);
        vertical = (rising - sinking) * taper;

        float gust = 0f;
        if (down != 0f)
        {
            float ring = Radius * (1f + 0.75f * WeatherMath.Smoothstep(0.4f, 1f, Strength));
            gust = (15f * down * WeatherMath.Gauss(d - ring, Radius * 0.6f) + 6f * down * WeatherMath.Gauss(d, Radius * 0.7f)) * taper *
                WeatherMath.Smoothstep(0f, 0.3f * Radius, d);
        }
        if (d > 1f)
        {
            outX = dx / d * gust;
            outZ = dz / d * gust;
        }

        turbulence = (0.25f * up + 0.55f * down + 0.2f * Strength) * WeatherMath.Gauss(d, Radius * 2f) * taper;
    }

    private static float Taper(float d, float support) => 1f - WeatherMath.Smoothstep(0.7f * support, support, d);
}

/// <summary>
/// Scatters thunderstorm cells over an endless seeded grid where the weather tape is convective or a front passes, and
/// lists or counts the storms near a point.
/// </summary>
internal static class StormLattice
{
    public const float Cell = 16000f;
    public const int Half = 2;
    public const int MaxCandidates = 3;
    // A tower's radius grows with its height, so a towering cumulus is stout and a cumulonimbus massive (StormRadius in FlightCloud.shader).
    public const float RadiusMin = 1300f, RadiusMax = 3600f, RadiusPerDepth = 0.30f;

    /// <summary>The usual radius of a storm that deep.</summary>
    public static float RadiusOf(float depth) => Scalar.Clamp(RadiusPerDepth * depth, RadiusMin, RadiusMax);
    // The shallowest cell: a cumulus congestus.
    public const float DepthMin = 2600f;
    public const float ActiveStrength = 0.5f;
    public const int EnumerateHalf = 12, EnumerateCap = 24;
    public const float EnumerateRange = 180000f;

    private const uint SaltMix = 0xBB67AE85u;
    private const int SlotCount = 0, SlotX = 1, SlotZ = 2, SlotRank = 3, SlotRadius = 4, SlotSevere = 5, SlotHail = 7, SlotDepth = 8, SlotLightning = 9, SlotStrike = 10;

    [ThreadStatic] private static StormCell[] scratch;

    private static bool Candidate(in LatticeSource src, uint prefix, float uCell, int gx, int gz, int k, bool dropWeak, ref StormCell cell)
    {
        if (k >= (int)(uCell * (MaxCandidates + 1))) return false;
        float x = (gx + LatticeHash.UnitIn(prefix, k, SlotX)) * Cell;
        float z = (gz + LatticeHash.UnitIn(prefix, k, SlotZ)) * Cell;
        float s = src.Frame.STape(x, z);
        src.Tape.Locate(s, out int at0, out int at1, out float w);

        float conv = Scalar.Clamp01(src.Tape.Column(SkyColumns.ConvectiveAt, at0, at1, w));
        float bias = src.Markers == null || src.Markers.Count == 0 ? 0f : src.Markers.BiasAt(s, src.Frame, x, z);
        float outbreak = src.Outbreaks ? Outbreak(src.Salt, x, z) : 0f;
        float level = Scalar.Clamp01(Math.Max(conv, outbreak) + bias);
        conv = Math.Max(conv, 0.85f * outbreak);
        float rank = LatticeHash.UnitIn(prefix, k, SlotRank);
        float strength = WeatherMath.Smoothstep(rank * 0.7f, rank * 0.7f + 0.35f, level);
        if (dropWeak && !(strength > 0f)) return false;
        float severity = Scalar.Clamp01(Math.Max(src.Tape.Column(SkyColumns.SeverityAt, at0, at1, w), 0.5f * outbreak));
        float severeAt = LatticeHash.UnitIn(prefix, k, SlotSevere);
        float severeBlend = WeatherMath.Smoothstep(severeAt, severeAt + 0.15f, severity);

        cell = default;
        cell.Gx = gx; cell.Gz = gz; cell.K = k;
        cell.Seed = LatticeHash.Hash(src.LayoutSeed, gx, gz, k, 0x5C);
        cell.X = x; cell.Z = z;
        cell.Rank = rank;
        cell.Level = level;
        cell.Strength = strength;
        cell.Base = Scalar.Clamp(src.Tape.Column(SkyColumns.CloudBaseAt, at0, at1, w), 250f, 3000f);
        float growth = 0.25f + 0.65f * conv + 0.35f * severeBlend + LatticeHash.RangeIn(prefix, k, SlotDepth, -0.18f, 0.18f);
        float grown = WeatherMath.Smoothstep(0.15f, 0.95f, growth), room = src.Tropopause - cell.Base;
        // Two families: towering cumulus, or storms that reach the tropopause and carry an anvil. One that stops between has neither a dome nor an anvil.
        cell.Depth = Scalar.Lerp(Scalar.Lerp(DepthMin, Math.Min(6300f, 0.62f * room), Scalar.Clamp01(grown / 0.55f)), room, WeatherMath.Smoothstep(0.55f, 0.75f, grown));
        cell.Tropopause = src.Tropopause;
        cell.Radius = RadiusOf(cell.Depth) * LatticeHash.RangeIn(prefix, k, SlotRadius, 0.8f, 1.2f);
        cell.PeakRain = 30f + 90f * severity;
        cell.Severe = severeBlend > 0.5f;
        cell.Hail = cell.Severe && cell.PeakRain >= 75f && LatticeHash.UnitIn(prefix, k, SlotHail) < 0.6f;
        float quiet = conv < 0.55f ? 0f : LatticeHash.RangeIn(prefix, k, SlotLightning, 0.3f, 4f) * (conv - 0.55f) / 0.45f;
        cell.LightningPeak = Scalar.Lerp(quiet, LatticeHash.RangeIn(prefix, k, SlotStrike, 6f, 18f), severeBlend);
        return true;
    }

    // Where local storms break out: patches some tens of kilometres wide, on about a tenth of the land.
    internal static float Outbreak(uint salt, float x, float z) =>
        WeatherMath.Smoothstep(0.63f, 0.75f, WeatherMath.Fbm(salt ^ SaltMix, x / 45000f, z / 45000f));

    public static int ResolveCell(in LatticeSource src, int gx, int gz, StormCell[] into)
    {
        if (src.NoStorms) return 0;
        uint prefix = LatticeHash.CellPrefix(src.Salt ^ SaltMix, gx, gz);
        float uCell = LatticeHash.UnitIn(prefix, 0, SlotCount);
        int candidates = (int)(uCell * (MaxCandidates + 1)), count = 0;
        StormCell c = default;
        for (int k = 0; k < candidates; k++)
            if (Candidate(src, prefix, uCell, gx, gz, k, true, ref c)) into[count++] = c;
        return count;
    }

    public sealed class Neighbourhood
    {
        public readonly StormCell[] Items = new StormCell[(2 * Half + 1) * (2 * Half + 1) * MaxCandidates];
        public int Count;
        private int cellX = int.MinValue, cellZ;

        public void Reset() => cellX = int.MinValue;

        public void Refresh(in LatticeSource src, CellCache<StormCell> cache, float qx, float qz)
        {
            int x = LatticeHash.CellOf(qx, Cell), z = LatticeHash.CellOf(qz, Cell);
            if (x == cellX && z == cellZ) return;
            cellX = x; cellZ = z; Count = 0;
            if (src.NoStorms) return;
            float midX = (x + 0.5f) * Cell, midZ = (z + 0.5f) * Cell, slack = 0.7072f * Cell;
            for (int gz = z - Half; gz <= z + Half; gz++)
            for (int gx = x - Half; gx <= x + Half; gx++)
            {
                int n = Fetch(src, cache, gx, gz, out StormCell[] items);
                for (int i = 0; i < n; i++)
                {
                    float dx = items[i].X - midX, dz = items[i].Z - midZ, reach = items[i].Reach + slack;
                    if (dx * dx + dz * dz <= reach * reach) Items[Count++] = items[i];
                }
            }
        }
    }

    public static int Fetch(in LatticeSource src, CellCache<StormCell> cache, int gx, int gz, out StormCell[] items)
    {
        if (cache != null && cache.TryGet(gx, gz, out items, out int cached)) return cached;
        items = cache != null ? cache.Reserve(gx, gz, MaxCandidates) : scratch ??= new StormCell[MaxCandidates];
        int count = ResolveCell(src, gx, gz, items);
        if (cache != null) cache.Commit(gx, gz, count);
        return count;
    }

    public static int Enumerate(in LatticeSource src, float qx, float qz, float range, StormCell[] into, int cap = EnumerateCap)
    {
        cap = Math.Min(cap, into.Length);
        int count = 0;
        float r2 = range * range;
        int cx = LatticeHash.CellOf(qx, Cell), cz = LatticeHash.CellOf(qz, Cell);
        StormCell[] cellCells = scratch ??= new StormCell[MaxCandidates];
        for (int gz = cz - EnumerateHalf; gz <= cz + EnumerateHalf; gz++)
        for (int gx = cx - EnumerateHalf; gx <= cx + EnumerateHalf; gx++)
        {
            int n = ResolveCell(src, gx, gz, cellCells);
            for (int i = 0; i < n; i++)
            {
                StormCell c = cellCells[i];
                if (c.Strength < ActiveStrength) continue;
                float d2 = Dist2(c, qx, qz);
                if (d2 > r2) continue;
                int at = count;
                while (at > 0 && Before(c, d2, into[at - 1], Dist2(into[at - 1], qx, qz))) at--;
                if (at >= cap) continue;
                int last = Math.Min(count, cap - 1);
                for (int j = last; j > at; j--) into[j] = into[j - 1];
                into[at] = c;
                if (count < cap) count++;
            }
        }
        return count;
    }

    public static int CountActive(in LatticeSource src, CellCache<StormCell> cache, float qx, float qz, float range)
    {
        int rings = (int)Math.Ceiling(range / Cell) + 1, total = 0;
        int cx = LatticeHash.CellOf(qx, Cell), cz = LatticeHash.CellOf(qz, Cell);
        float r2 = range * range;
        for (int gz = cz - rings; gz <= cz + rings; gz++)
        for (int gx = cx - rings; gx <= cx + rings; gx++)
        {
            int n = Fetch(src, cache, gx, gz, out StormCell[] items);
            for (int i = 0; i < n; i++)
                if (items[i].Strength >= ActiveStrength && Dist2(items[i], qx, qz) <= r2) total++;
        }
        return total;
    }

    private static float Dist2(in StormCell c, float qx, float qz)
    {
        float dx = c.X - qx, dz = c.Z - qz;
        return dx * dx + dz * dz;
    }

    private static bool Before(in StormCell a, float d2a, in StormCell b, float d2b)
    {
        if (d2a != d2b) return d2a < d2b;
        if (a.Gx != b.Gx) return a.Gx < b.Gx;
        if (a.Gz != b.Gz) return a.Gz < b.Gz;
        return a.K < b.K;
    }
}
