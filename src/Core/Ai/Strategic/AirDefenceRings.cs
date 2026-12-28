using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ai.Strategic;

internal readonly struct StationSample
{
    public readonly float AntiAir;
    public readonly float MaxRange;
    public readonly float MinAltitude;
    public readonly float MaxAltitude;
    public readonly float MinIr;
    public readonly float MinRadar;
    public readonly bool Gun;
    public readonly bool Jammer;

    public StationSample(float antiAir, float maxRange, float minAltitude, float maxAltitude,
        float minIr, float minRadar, bool gun, bool jammer)
    {
        AntiAir = antiAir;
        MaxRange = maxRange;
        MinAltitude = minAltitude;
        MaxAltitude = maxAltitude;
        MinIr = minIr;
        MinRadar = minRadar;
        Gun = gun;
        Jammer = jammer;
    }
}

/// <summary>
/// Anti-air reach of a unit type, taken from its weapon stations: radar SAM, heat-seeking SAM, gun or radar only, with
/// range and altitude band; pure logic that decides what counts as air defence.
/// </summary>
internal readonly struct AirDefenceProfile
{
    public const float MinimumAntiAir = 0.55f;
    public const float MinimumCeiling = 50f;

    public readonly bool HasBand;
    public readonly float MaxRange;
    public readonly float MinAltitude;
    public readonly float MaxAltitude;
    public readonly AirDefenceKind Kind;
    public readonly bool RadarEmitter;
    public readonly bool AntiRadiation;

    private AirDefenceProfile(bool hasBand, float maxRange, float minAltitude, float maxAltitude,
        AirDefenceKind kind, bool radarEmitter, bool antiRadiation)
    {
        HasBand = hasBand;
        MaxRange = maxRange;
        MinAltitude = minAltitude;
        MaxAltitude = maxAltitude;
        Kind = kind;
        RadarEmitter = radarEmitter;
        AntiRadiation = antiRadiation;
    }

    public bool IsAirDefence => HasBand || RadarEmitter;

    public static AirDefenceProfile Build(StationSample[] stations, int count, bool radarEmitter)
    {
        bool hasBand = false;
        bool antiRadiation = false;
        float range = 0f, minAltitude = 0f, maxAltitude = 0f;
        AirDefenceKind kind = AirDefenceKind.Unknown;
        int n = stations == null || count <= 0 ? 0 : count < stations.Length ? count : stations.Length;
        for (int i = 0; i < n; i++)
        {
            StationSample station = stations[i];
            if (station.MinRadar > 0f && !station.Jammer) antiRadiation = true;
            if (!(station.AntiAir >= MinimumAntiAir) || !(station.MaxAltitude > MinimumCeiling) || !(station.MaxRange > 0f))
                continue;
            AirDefenceKind stationKind = station.Gun ? AirDefenceKind.Gun
                : station.MinIr > 0f ? AirDefenceKind.IrSam : AirDefenceKind.RadarSam;
            if (hasBand)
            {
                int rank = Rank(stationKind), best = Rank(kind);
                if (rank > best || (rank == best && !(station.MaxRange > range))) continue;
            }
            hasBand = true;
            range = station.MaxRange;
            minAltitude = station.MinAltitude > 0f ? station.MinAltitude : 0f;
            maxAltitude = station.MaxAltitude;
            kind = stationKind;
        }
        if (!hasBand) kind = radarEmitter ? AirDefenceKind.Sensor : AirDefenceKind.Unknown;
        return new AirDefenceProfile(hasBand, range, minAltitude, maxAltitude, kind, radarEmitter, antiRadiation);
    }

    public static int Rank(AirDefenceKind kind)
    {
        switch (kind)
        {
            case AirDefenceKind.RadarSam: return 0;
            case AirDefenceKind.Unknown: return 1;
            case AirDefenceKind.IrSam: return 2;
            case AirDefenceKind.Gun: return 3;
            default: return 4;
        }
    }
}

internal struct RingInput
{
    public float X;
    public float Z;
    public float MaxRange;
    public float MinAltitude;
    public float MaxAltitude;
    public AirDefenceKind Kind;
    public bool OwnRadar;
    public bool Emitting;
    public RingSource Source;
    public bool Confirmed;
    public float AgeSeconds;
    public bool Stale;
    public int UnitHash;
}

/// <summary>
/// Merges neighbouring launchers of the same kind and reach into one SAM or gun threat ring with a launcher count, and
/// drops the least dangerous rings when there are too many.
/// </summary>
internal sealed class RingSet
{
    public const float CellMetres = 500f;
    public const float MobileStaleSeconds = 300f;

    private struct Bucket
    {
        public float X;
        public float Z;
        public float MaxRange;
        public float MinAltitude;
        public float MaxAltitude;
        public AirDefenceKind Kind;
        public bool OwnRadar;
        public bool Emitting;
        public RingSource Source;
        public bool Confirmed;
        public float AgeSeconds;
        public bool Stale;
        public int Launchers;
        public int SiteHash;
        public int RadarHash;
    }

    private readonly Bucket[] buckets;

    public RingSet(int capacity = ThreatPictureLimits.MaximumRings)
    {
        buckets = new Bucket[capacity < 1 ? 1 : capacity];
    }

    public int Dropped { get; private set; }

    public static bool IsStale(RingSource source, bool isStatic, float ageSeconds) =>
        source == RingSource.Tracked && !isStatic && ageSeconds > MobileStaleSeconds;

    public int Build(RingInput[] inputs, int count, AirDefenceRing[] output)
    {
        Dropped = 0;
        if (inputs == null || output == null || count <= 0 || output.Length == 0) return 0;
        int limit = output.Length < buckets.Length ? output.Length : buckets.Length;
        int built = 0;
        int n = count < inputs.Length ? count : inputs.Length;
        for (int i = 0; i < n; i++)
        {
            RingInput input = inputs[i];
            if (input.Kind != AirDefenceKind.Sensor && !(input.MaxRange > 0f)) continue;
            if (TryMerge(input, built)) continue;
            if (built < limit)
            {
                Write(ref buckets[built++], input);
                continue;
            }
            Dropped++;
            int worst = Worst(built);
            if (Before(buckets[worst], input)) Write(ref buckets[worst], input);
        }

        for (int i = 0; i < built; i++)
        {
            ref Bucket b = ref buckets[i];
            bool emitting = b.Emitting && b.Kind != AirDefenceKind.Gun;
            bool radarGuided = (b.Kind == AirDefenceKind.RadarSam || b.Kind == AirDefenceKind.Sensor) && b.OwnRadar;
            output[i] = new AirDefenceRing(b.X, b.Z, b.MaxRange, b.MinAltitude, b.MaxAltitude, b.Kind,
                radarGuided, emitting, b.Source, b.Confirmed, b.AgeSeconds, b.Stale, b.Launchers, b.SiteHash, b.RadarHash);
        }
        return built;
    }

    private bool TryMerge(in RingInput input, int built)
    {
        int cx = CellOf(input.X), cz = CellOf(input.Z);
        for (int i = 0; i < built; i++)
        {
            ref Bucket b = ref buckets[i];
            if (b.Kind != input.Kind) continue;
            if (System.Math.Abs(CellOf(b.X) - cx) > 1 || System.Math.Abs(CellOf(b.Z) - cz) > 1) continue;
            if (System.Math.Abs(b.MaxRange - input.MaxRange) > 1f ||
                System.Math.Abs(b.MinAltitude - input.MinAltitude) > 1f ||
                System.Math.Abs(b.MaxAltitude - input.MaxAltitude) > 1f)
                continue;

            int before = b.Launchers;
            b.Launchers = before + 1;
            b.X = (b.X * before + input.X) / b.Launchers;
            b.Z = (b.Z * before + input.Z) / b.Launchers;
            b.OwnRadar |= input.OwnRadar;
            b.Emitting |= input.Emitting;
            b.Confirmed |= input.Confirmed;
            b.Stale &= input.Stale;
            if (input.AgeSeconds < b.AgeSeconds) b.AgeSeconds = input.AgeSeconds;
            if (input.Source == RingSource.Tracked || (input.Source == RingSource.PreWar && b.Source == RingSource.Launch))
                b.Source = input.Source;
            b.SiteHash ^= input.UnitHash;
            if (input.OwnRadar) b.RadarHash ^= input.UnitHash;
            return true;
        }
        return false;
    }

    private static void Write(ref Bucket b, in RingInput input)
    {
        b.X = input.X;
        b.Z = input.Z;
        b.MaxRange = input.MaxRange;
        b.MinAltitude = input.MinAltitude;
        b.MaxAltitude = input.MaxAltitude;
        b.Kind = input.Kind;
        b.OwnRadar = input.OwnRadar;
        b.Emitting = input.Emitting;
        b.Source = input.Source;
        b.Confirmed = input.Confirmed;
        b.AgeSeconds = input.AgeSeconds;
        b.Stale = input.Stale;
        b.Launchers = 1;
        b.SiteHash = input.UnitHash;
        b.RadarHash = input.OwnRadar ? input.UnitHash : 0;
    }

    private int Worst(int built)
    {
        int worst = 0;
        for (int i = 1; i < built; i++)
            if (Better(buckets[worst], buckets[i])) worst = i;
        return worst;
    }

    private static bool Better(in Bucket a, in Bucket b)
    {
        int ra = AirDefenceProfile.Rank(a.Kind), rb = AirDefenceProfile.Rank(b.Kind);
        if (ra != rb) return ra < rb;
        if (a.Stale != b.Stale) return !a.Stale;
        return a.MaxRange > b.MaxRange;
    }

    private static bool Before(in Bucket existing, in RingInput incoming)
    {
        int re = AirDefenceProfile.Rank(existing.Kind), ri = AirDefenceProfile.Rank(incoming.Kind);
        if (re != ri) return ri < re;
        if (existing.Stale != incoming.Stale) return !incoming.Stale;
        return incoming.MaxRange > existing.MaxRange;
    }

    private static int CellOf(float metres) => (int)MathF.Floor(metres / CellMetres);
}

internal struct LaunchEntry
{
    public uint OwnerId;
    public int CellX;
    public int CellZ;
    public float X;
    public float Z;
    public float MaxRange;
    public float MinAltitude;
    public float MaxAltitude;
    public bool OwnerStatic;
    public float LastLaunch;
}

/// <summary>
/// Remembers for some minutes where an anti-air missile was fired from, so a launcher that was never spotted still gets a
/// threat ring; fixed launchers are remembered longer.
/// </summary>
internal sealed class LaunchMemory
{
    public const int Capacity = 64;
    public const float CellMetres = 500f;
    public const float MobileSeconds = 300f;
    public const float StaticSeconds = 900f;

    private readonly LaunchEntry[] entries;
    private int count;

    public LaunchMemory(int capacity = Capacity)
    {
        entries = new LaunchEntry[capacity < 1 ? 1 : capacity];
    }

    public int Count => count;
    public LaunchEntry this[int index] => entries[index];

    public void Record(uint ownerId, float x, float z, bool ownerStatic, float maxRange, float minAltitude,
        float maxAltitude, float now)
    {
        if (float.IsNaN(x) || float.IsNaN(z) || !(maxRange > 0f)) return;
        if (minAltitude < 0f) minAltitude = 0f;
        int cx = (int)MathF.Floor(x / CellMetres), cz = (int)MathF.Floor(z / CellMetres);
        for (int i = 0; i < count; i++)
        {
            ref LaunchEntry entry = ref entries[i];
            if (entry.CellX != cx || entry.CellZ != cz || System.Math.Abs(entry.MaxRange - maxRange) > 1f ||
                System.Math.Abs(entry.MinAltitude - minAltitude) > 1f || System.Math.Abs(entry.MaxAltitude - maxAltitude) > 1f)
                continue;
            entry.OwnerId = ownerId;
            entry.OwnerStatic = ownerStatic;
            entry.LastLaunch = now;
            return;
        }
        int slot = count < entries.Length ? count++ : Oldest();
        entries[slot] = new LaunchEntry
        {
            OwnerId = ownerId,
            CellX = cx,
            CellZ = cz,
            X = (cx + 0.5f) * CellMetres,
            Z = (cz + 0.5f) * CellMetres,
            MaxRange = maxRange,
            MinAltitude = minAltitude,
            MaxAltitude = maxAltitude,
            OwnerStatic = ownerStatic,
            LastLaunch = now,
        };
    }

    public void Prune(float now)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            float limit = entries[i].OwnerStatic ? StaticSeconds : MobileSeconds;
            if (!(now - entries[i].LastLaunch > limit)) continue;
            entries[i] = entries[--count];
            entries[count] = default;
        }
    }

    public void Clear()
    {
        Array.Clear(entries, 0, count);
        count = 0;
    }

    private int Oldest()
    {
        int oldest = 0;
        for (int i = 1; i < count; i++)
            if (entries[i].LastLaunch < entries[oldest].LastLaunch) oldest = i;
        return oldest;
    }
}

/// <summary>A piece of one ring's edge, in radians from +X towards +Z.</summary>
internal readonly struct RingArc
{
    public readonly int Ring;
    public readonly float From;
    public readonly float To;

    public RingArc(int ring, float from, float to)
    {
        Ring = ring;
        From = from;
        To = to;
    }
}

internal static class RingGeometry
{
    private const float FullTurn = 2f * MathF.PI;
    private static readonly List<(float From, float To)> hidden = new List<(float, float)>(32);

    /// <summary>The edge of the ground the rings cover together: what is left of each circle outside all the others. Main thread only.</summary>
    public static void Outline(AirDefenceRing[] rings, int count, byte kindMask, List<RingArc> into)
    {
        into.Clear();
        if (rings == null) return;
        int limit = count < rings.Length ? count : rings.Length;
        for (int i = 0; i < limit; i++)
        {
            float r = rings[i].MaxRange;
            if (!InMask(rings[i].Kind, kindMask) || !(r > 0f)) continue;
            hidden.Clear();
            bool swallowed = false;
            for (int j = 0; j < limit && !swallowed; j++)
            {
                float other = rings[j].MaxRange;
                if (j == i || !InMask(rings[j].Kind, kindMask) || !(other > 0f)) continue;
                float dx = rings[j].X - rings[i].X, dz = rings[j].Z - rings[i].Z, d = MathF.Sqrt(dx * dx + dz * dz);
                // Of two equal rings in one place the first is drawn.
                swallowed = d + r <= other && (r < other || j < i);
                if (d >= r + other || d <= MathF.Abs(r - other)) continue;
                float half = MathF.Acos(System.Math.Clamp((r * r + d * d - other * other) / (2f * r * d), -1f, 1f));
                float from = MathF.Atan2(dz, dx) - half;
                if (from < 0f) from += FullTurn;
                float to = from + 2f * half;
                hidden.Add((from, MathF.Min(to, FullTurn)));
                if (to > FullTurn) hidden.Add((0f, to - FullTurn));
            }
            if (swallowed) continue;
            hidden.Sort(static (a, b) => a.From.CompareTo(b.From));
            float at = 0f;
            for (int h = 0; h < hidden.Count; h++)
            {
                if (hidden[h].From > at) into.Add(new RingArc(i, at, hidden[h].From));
                at = MathF.Max(at, hidden[h].To);
            }
            if (at < FullTurn) into.Add(new RingArc(i, at, FullTurn));
        }
    }

    public static bool InMask(AirDefenceKind kind, byte mask) => (mask & ThreatPictureLimits.Bit(kind)) != 0;

    public static void Coverage(AirDefenceRing[] rings, int count, float x, float z, float agl, byte kindMask,
        out float depthMetres, out int ringCount, out bool emitting)
    {
        depthMetres = 0f;
        ringCount = 0;
        emitting = false;
        if (rings == null || count <= 0 || float.IsNaN(x) || float.IsNaN(z) || float.IsNaN(agl)) return;
        int limit = count < rings.Length ? count : rings.Length;
        for (int i = 0; i < limit; i++)
        {
            ref readonly AirDefenceRing ring = ref rings[i];
            if (!InMask(ring.Kind, kindMask)) continue;
            float radius = ring.EffectiveRadius(agl);
            if (!(radius > 0f)) continue;
            float dx = x - ring.X, dz = z - ring.Z;
            float distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance > radius) continue;
            ringCount++;
            emitting |= ring.Emitting;
            float depth = radius - distance;
            if (depth > depthMetres) depthMetres = depth;
        }
    }
}
