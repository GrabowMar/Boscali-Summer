using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal static class OrbitMath
{
    public const double EarthRadius = 6371000.0;
    public const double GravitationalParameter = 3.986004418e14;
    public const double Deg = Math.PI / 180.0;

    public static double Radius(double altitude) => EarthRadius + Math.Max(0.0, altitude);

    public static double Velocity(double altitude) => Math.Sqrt(GravitationalParameter / Radius(altitude));
}

internal struct OrbitCollection
{
    public const int SensorCount = 2;
    public const byte Queued = 1, Collected = 2, Missed = 3;
    public const float RetainSeconds = 60f;

    public byte Status;
    public float U, V, At;
}

internal static class GeoOrbit
{
    private const float EarthRadiusKm = 6371f;
    private const float EarthMu = 398600.44f;
    private const float MissionClockScale = 23.5f;
    private const float ReferenceTheatreKm = 160f;

    public const float TrackRevolutionWidths = 2.8f;
    public const float MinimumNodeChange = 0.01f;
    public const float RephaseStepSeconds = 24f;

    public static float AltitudeKm(BirdKind payload) => payload switch
    {
        BirdKind.Radar => 610f,
        BirdKind.Kinetic => 760f,
        _ => 470f
    };

    public static float InclinationDeg(BirdKind payload) => payload switch
    {
        BirdKind.Radar => 62f,
        BirdKind.Kinetic => 49f,
        _ => 97f
    };

    public static float PeriodSeconds(BirdKind payload)
    {
        float r = EarthRadiusKm + AltitudeKm(payload);
        return 2f * MathF.PI * MathF.Sqrt(r * r * r / EarthMu) / MissionClockScale;
    }

    private static float CircularSpeed(BirdKind payload) => 1000f * MathF.Sqrt(EarthMu / (EarthRadiusKm + AltitudeKm(payload)));

    public static float DeltaVCapacity(SatelliteBus bus) => bus switch
    {
        SatelliteBus.Agile => 1300f,
        SatelliteBus.Wideband => 850f,
        _ => 1000f
    };

    public static float TransferRate(SatelliteBus bus) => bus switch
    {
        SatelliteBus.Agile => 1.35f,
        SatelliteBus.Wideband => 0.75f,
        _ => 1f
    };

    public static float NodeDeltaV(BirdKind payload, float crossWidths)
    {
        float angle = crossWidths * ReferenceTheatreKm / EarthRadiusKm;
        return crossWidths < MinimumNodeChange ? 0f : 12f + 2f * CircularSpeed(payload) * MathF.Sin(angle * 0.5f);
    }

    public static float PhaseDeltaV(float shift)
    {
        // Space remake: a dodge (rephase) is a flat burn whatever the shift.
        return shift == 0f ? 0f : SpaceProgression.DodgeDeltaV;
    }

    public static void Direction(BirdKind payload, out float x, out float y)
    {
        float rad = InclinationDeg(payload) * (MathF.PI / 180f);
        x = MathF.Cos(rad); y = -MathF.Sin(rad);
    }

    public static void Components(BirdKind payload, float x, float y, out float along, out float across)
    {
        Direction(payload, out float ux, out float uy);
        along = x * ux + y * uy;
        across = x * uy - y * ux;
    }

    public static GeoBird Launch(BirdKind payload, SatelliteBus bus, float u, float v, float now)
    {
        float epoch = now + 20f + 14f * (byte)payload;
        return new GeoBird(u, v, u, v, now, 100f, bus, payload, epoch, epoch, now, 1);
    }
}

internal enum SatelliteBus : byte { Balanced, Agile, Wideband }

internal readonly struct OrbitPass
{
    public readonly float StartAt, PeakAt, EndAt;

    public OrbitPass(float startAt, float peakAt, float endAt)
    { StartAt = startAt; PeakAt = peakAt; EndAt = endAt; }

    public bool Contains(float now) => now >= StartAt && now <= EndAt;
}

internal readonly struct GeoBird
{
    public readonly float FromU, FromV, ToU, ToV;
    public readonly float DepartAt, FromEpochAt, EpochAt, ArrivalAt;
    public readonly float Fuel;
    public readonly SatelliteBus Bus;
    public readonly BirdKind Payload;
    public readonly int OrbitRevision;

    public GeoBird(float u, float v, float fuel, SatelliteBus bus = SatelliteBus.Balanced) : this(u, v, u, v, 0f, fuel, bus) { }

    public GeoBird(float fromU, float fromV, float toU, float toV, float departAt, float fuel, SatelliteBus bus = SatelliteBus.Balanced)
        : this(fromU, fromV, toU, toV, departAt, fuel, bus, BirdKind.Optical, 0f, 0f, departAt, 0) { }

    public GeoBird(float fromU, float fromV, float toU, float toV, float departAt, float fuel, SatelliteBus bus,
        BirdKind payload, float fromEpochAt, float epochAt, float arrivalAt, int orbitRevision)
    {
        FromU = fromU; FromV = fromV; ToU = toU; ToV = toV;
        DepartAt = departAt; Fuel = Math.Clamp(fuel, 0f, 100f); Bus = bus; Payload = payload;
        FromEpochAt = fromEpochAt; EpochAt = epochAt; ArrivalAt = arrivalAt; OrbitRevision = orbitRevision;
    }

    public static float Aspect = 1f;

    public bool Orbital => OrbitRevision > 0;
    public float AltitudeKm => GeoOrbit.AltitudeKm(Payload);
    public float InclinationDeg => GeoOrbit.InclinationDeg(Payload);
    public float PeriodSeconds => GeoOrbit.PeriodSeconds(Payload);
    public float DeltaVCapacity => GeoOrbit.DeltaVCapacity(Bus);
    public float DeltaV => DeltaVCapacity * Fuel / 100f;
    public float TrackSpeed => GeoOrbit.TrackRevolutionWidths / PeriodSeconds;

    public static float Distance(float u0, float v0, float u1, float v1) => Scalar.Distance2D(u0, v0 * Aspect, u1, v1 * Aspect);
    public static float ClampStation(float coordinate) => Scalar.Clamp(coordinate, 0.02f, 0.98f);
    public float Length => Distance(FromU, FromV, ToU, ToV);
    public float Duration => Math.Max(0f, ArrivalAt - DepartAt);
    public bool Moving(float now) => Orbital && Duration > 0f && now < ArrivalAt;
    public float Eta(float now) => Moving(now) ? Math.Max(0f, ArrivalAt - now) : 0f;
    public float Progress(float now) => Duration <= 0f ? 1f : Math.Clamp((now - DepartAt) / Duration, 0f, 1f);

    public float BurnCost
    {
        get
        {
            GeoOrbit.Components(Payload, ToU - FromU, (ToV - FromV) * Aspect, out _, out float across);
            float deltaV = Length > 0f ? GeoOrbit.NodeDeltaV(Payload, Math.Abs(across)) : GeoOrbit.PhaseDeltaV(EpochAt - FromEpochAt);
            return deltaV / DeltaVCapacity * 100f;
        }
    }

    public float U(float now) { Project(now, out float u, out _); return u; }
    public float V(float now) { Project(now, out _, out float v); return v; }

    public void Project(float now, out float u, out float v)
    {
        bool transfer = Moving(now);
        u = transfer ? FromU : ToU;
        v = transfer ? FromV : ToV;
        if (!Orbital) return;
        float epoch = transfer ? FromEpochAt : EpochAt;
        float cycles = (now - epoch) / PeriodSeconds;
        float distance = (cycles - MathF.Floor(cycles + 0.5f)) * GeoOrbit.TrackRevolutionWidths;
        GeoOrbit.Direction(Payload, out float x, out float y);
        u += x * distance;
        v += y * distance / Aspect;
    }

    public bool Covers(float now, float u, float v, float radius)
    {
        Project(now, out float x, out float y);
        return Distance(x, y, u, v) <= radius;
    }

    public bool NextPass(float now, float u, float v, float radius, out OrbitPass pass)
    {
        pass = default;
        if (!Orbital || !SpaceRules.MissionTime(now) || !float.IsFinite(u) || !float.IsFinite(v) || !float.IsFinite(radius) || radius < 0f) return false;
        return Moving(now) && TryTargetPass(now, 0f, ArrivalAt, FromU, FromV, FromEpochAt, u, v, radius, out pass) ||
            TryTargetPass(Math.Max(now, ArrivalAt), ArrivalAt, float.PositiveInfinity, ToU, ToV, EpochAt, u, v, radius, out pass);
    }

    public bool NextTheatrePass(float now, out OrbitPass pass)
    {
        pass = default;
        if (!Orbital || !SpaceRules.MissionTime(now)) return false;
        return Moving(now) && TryTheatrePass(now, 0f, ArrivalAt, FromU, FromV, FromEpochAt, out pass) ||
            TryTheatrePass(Math.Max(now, ArrivalAt), ArrivalAt, float.PositiveInfinity, ToU, ToV, EpochAt, out pass);
    }

    private bool TryTargetPass(float now, float since, float until, float nodeU, float nodeV, float epoch, float u, float v, float radius, out OrbitPass pass)
    {
        pass = default;
        GeoOrbit.Components(Payload, u - nodeU, (v - nodeV) * Aspect, out float along, out float cross);
        if (Math.Abs(cross) > radius) return false;
        float half = MathF.Sqrt(Math.Max(0f, radius * radius - cross * cross));
        return TryWindow(now, since, until, epoch, along, along - half, along + half, out pass);
    }

    private bool TryTheatrePass(float now, float since, float until, float nodeU, float nodeV, float epoch, out OrbitPass pass)
    {
        pass = default;
        GeoOrbit.Direction(Payload, out float x, out float y);
        float begin = float.NegativeInfinity, end = float.PositiveInfinity;
        return ClipAxis(nodeU, x, ref begin, ref end) && ClipAxis(nodeV, y / Aspect, ref begin, ref end) &&
            TryWindow(now, since, until, epoch, 0f, begin, end, out pass);
    }

    private static bool ClipAxis(float node, float direction, ref float begin, ref float end)
    {
        if (Math.Abs(direction) < 0.00001f) return node >= 0f && node <= 1f;
        float from = -node / direction, to = (1f - node) / direction;
        begin = Math.Max(begin, Math.Min(from, to)); end = Math.Min(end, Math.Max(from, to));
        return begin < end;
    }

    private bool TryWindow(float now, float since, float until, float epoch, float center, float begin, float end, out OrbitPass pass)
    {
        pass = default;
        float speed = TrackSpeed, period = PeriodSeconds;
        float halfRevolution = GeoOrbit.TrackRevolutionWidths * 0.5f;
        begin = Math.Max(begin, -halfRevolution); end = Math.Min(end, halfRevolution);
        if (begin > end) return false;
        float cycle = MathF.Ceiling((now - epoch - end / speed) / period);
        float crossing = epoch + cycle * period;
        float start = Math.Max(since, crossing + begin / speed), stop = Math.Min(until, crossing + end / speed);
        if (stop < now - 0.001f)
        {
            crossing += period;
            start = Math.Max(since, crossing + begin / speed); stop = Math.Min(until, crossing + end / speed);
        }
        if (start >= until || stop < start) return false;
        pass = new OrbitPass(start, Math.Clamp(crossing + center / speed, start, stop), stop);
        return true;
    }
}

internal static class GeoSpace
{
    public static readonly float[] Reach = { 0.14f, 0.20f, 0.10f };
    public static readonly string[] Names = { "OPTICAL", "RADAR", "KINETIC" };

    public const float DirectorMinFuel = 30f;

    public const float DirectorGap = 180f;
    private const int Grid = 16383;

    // Space remake: footprint ignores drive; bus kept so callers keep the signature.
    public static float Footprint(BirdKind bird, SatelliteBus bus) => Reach[(int)bird];

    // Bits 0-1 payload, 2-3 drive, 4-5 pad choice (0 = AUTO, 1..3 = PAD-n), 6-7 zero.
    public static byte PackLaunch(BirdKind bird, SatelliteBus bus, int pad = 0) =>
        (byte)((byte)bird | ((byte)bus << 2) | ((pad & 3) << 4));

    public static bool TryUnpackLaunch(byte packed, out BirdKind bird, out SatelliteBus bus) => TryUnpackLaunch(packed, out bird, out bus, out _);

    public static bool TryUnpackLaunch(byte packed, out BirdKind bird, out SatelliteBus bus, out int pad)
    {
        bird = (BirdKind)(packed & 3);
        bus = (SatelliteBus)((packed >> 2) & 3);
        pad = (packed >> 4) & 3;
        return (byte)bird < SpaceRules.BirdCount && bus <= SatelliteBus.Wideband && packed < 64;
    }

    public static float U(float x, float width) => Scalar.Clamp01(x / Math.Max(1000f, width) + 0.5f);
    public static float V(float z, float height) => Scalar.Clamp01(0.5f - z / Math.Max(1000f, height));

    public static int Pack(float u, float v) => (int)Math.Round(Scalar.Clamp01(u) * Grid) | ((int)Math.Round(Scalar.Clamp01(v) * Grid) << 14);

    public static bool TryUnpack(int packed, out float u, out float v)
    {
        u = v = 0f;
        if (packed < 0) return false;
        u = (packed & Grid) / (float)Grid; v = ((packed >> 14) & Grid) / (float)Grid;
        return true;
    }

    public enum Refusal : byte { None, Dead, Moving, NoMove, NoFuel, Dark = 5, Handover = 6 }

    public static Refusal Check(in GeoBird bird, bool alive, float now, float u, float v) =>
        !alive ? Refusal.Dead : PlanBurn(bird, now, u, v, out _);

    public static float BurnFuelCost(in GeoBird bird, float u, float v)
    {
        NodeChange(bird, GeoBird.ClampStation(u), GeoBird.ClampStation(v), out _, out float across);
        return 100f * GeoOrbit.NodeDeltaV(bird.Payload, Math.Abs(across)) / bird.DeltaVCapacity;
    }

    public static Refusal PlanBurn(in GeoBird bird, float now, float u, float v, out GeoBird after)
    {
        after = bird;
        if (!bird.Orbital || !SpaceRules.MissionTime(now)) return Refusal.Dead;
        if (bird.Moving(now)) return Refusal.Moving;
        if (!float.IsFinite(u) || !float.IsFinite(v)) return Refusal.NoMove;
        u = GeoBird.ClampStation(u); v = GeoBird.ClampStation(v);
        NodeChange(bird, u, v, out float along, out float across);
        float cost = 100f * GeoOrbit.NodeDeltaV(bird.Payload, Math.Abs(across)) / bird.DeltaVCapacity;
        if (cost <= 0f) return Refusal.NoMove;
        if (bird.Fuel < cost) return Refusal.NoFuel;
        float arrival = now + (12f + 54f * Math.Abs(across)) / GeoOrbit.TransferRate(bird.Bus);
        after = Transfer(bird, now, u, v, bird.EpochAt + along / bird.TrackSpeed, arrival, cost);
        return Refusal.None;
    }

    public static float RephaseFuelCost(in GeoBird bird, float shift) => 100f * GeoOrbit.PhaseDeltaV(shift) / bird.DeltaVCapacity;

    public static Refusal PlanRephase(in GeoBird bird, float now, float shift, out GeoBird after)
    {
        after = bird;
        if (!bird.Orbital || !SpaceRules.MissionTime(now)) return Refusal.Dead;
        if (bird.Moving(now)) return Refusal.Moving;
        if (!float.IsFinite(shift) || Math.Abs(shift) < 1f || Math.Abs(shift) > GeoOrbit.RephaseStepSeconds) return Refusal.NoMove;
        float cost = RephaseFuelCost(bird, shift);
        if (bird.Fuel < cost) return Refusal.NoFuel;
        float arrival = now + 14f / GeoOrbit.TransferRate(bird.Bus);
        after = Transfer(bird, now, bird.ToU, bird.ToV, bird.EpochAt + shift, arrival, cost);
        return Refusal.None;
    }

    private static void NodeChange(in GeoBird bird, float u, float v, out float along, out float across) =>
        GeoOrbit.Components(bird.Payload, u - bird.ToU, (v - bird.ToV) * GeoBird.Aspect, out along, out across);

    private static GeoBird Transfer(in GeoBird bird, float now, float u, float v, float epoch, float arrival, float cost) =>
        new GeoBird(bird.ToU, bird.ToV, u, v, now, bird.Fuel - cost, bird.Bus, bird.Payload, bird.EpochAt, epoch, arrival,
            bird.OrbitRevision == int.MaxValue ? 1 : bird.OrbitRevision + 1);

    /// <summary>The linked slot that can move its track over (u, v) cheapest, or -1. <paramref name="restUntil"/> is per slot.</summary>
    public static int PickBird(SpaceState state, float now, float[] restUntil, float u, float v)
    {
        int best = -1; float bestCost = float.MaxValue;
        for (int i = 0; i < SpaceProgression.SlotCount && i < restUntil.Length; i++)
        {
            if (!state.Linked(i, now)) continue;
            BirdKind kind = state.Fleet.Sat(i).Kind;
            GeoBird g = state.SlotGeo(i);
            if (g.Moving(now) || g.Fuel <= DirectorMinFuel || now < restUntil[i] ||
                g.NextPass(now, u, v, Footprint(kind, g.Bus), out _)) continue;
            float cost = BurnFuelCost(g, u, v);
            if (cost > 0f && cost < bestCost && cost < g.Fuel - DirectorMinFuel * 0.5f) { bestCost = cost; best = i; }
        }
        return best;
    }

    public static void Defaults(float ownU, float ownV, float foeU, float foeV, float[] u, float[] v)
    {
        float[] share = { 0.40f, 0.30f, 0.50f };
        float du = foeU - ownU, dv = foeV - ownV, len = (float)Math.Sqrt(du * du + dv * dv);
        float pu = len > 0.001f ? -dv / len : 0f, pv = len > 0.001f ? du / len : 0f;
        float[] side = { -0.08f, 0.08f, 0f };
        for (int i = 0; i < 3; i++)
        {
            u[i] = Math.Clamp(ownU + du * share[i] + pu * side[i], 0.05f, 0.95f);
            v[i] = Math.Clamp(ownV + dv * share[i] + pv * side[i], 0.05f, 0.95f);
        }
    }
}
