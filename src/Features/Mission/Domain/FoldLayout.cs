using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>
/// Owned 64-bit SplitMix64 PRNG so procedural Fold seeds reproduce identically across runtime and engine versions.
/// </summary>
internal struct SplitMix64
{
    private ulong state;

    public SplitMix64(ulong seed) => state = seed;

    public ulong NextU64()
    {
        unchecked
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Uniform integer in [0, exclusiveMax) without modulo bias.</summary>
    public int NextInt(int exclusiveMax)
    {
        if (exclusiveMax <= 1) return 0;
        ulong n = (ulong)exclusiveMax;
        ulong limit = ulong.MaxValue - (ulong.MaxValue - n + 1UL) % n;
        ulong x;
        do { x = NextU64(); } while (x > limit);
        return (int)(x % n);
    }

    /// <summary>Uniform single-precision float in [0, 1).</summary>
    public float NextFloat() => (NextU64() >> 40) * (1f / 16777216f);

    public float Range(float min, float max) => min + (max - min) * NextFloat();

    /// <summary>Derives an independent child PRNG stream so edits to one system never reshuffle another.</summary>
    public SplitMix64 Fork() => new SplitMix64(NextU64());
}

/// <summary>Spatial macro-archetype of a generated Fold pocket dimension.</summary>
internal enum FoldArchetype : byte
{
    FracturedArchipelago = 0, // Stepped brutalist floating plateaus at stacked altitudes 0..900 m via terraced noise + Voronoi shear
    ConcentricRiftRings = 1,  // Broken tilted terraced architectural ring arcs encircling a central abyss shaft
    MonolithShear = 2,        // Parallel sheared cyclopean canyon ridges, suspended cross-spans, and dense hanging inverted monoliths
}

/// <summary>Stepped brutalist floating plateau, flat Resonant Anchor dais, or suspended canyon cross-span inside The Fold.</summary>
internal readonly struct FoldPlateau
{
    public readonly Vec3 Center;
    public readonly float RadiusX;
    public readonly float RadiusZ;
    public readonly float Thickness;
    public readonly float YawDeg;
    public readonly float TiltXDeg;
    public readonly float TiltZDeg;
    public readonly byte Sides;
    public readonly byte TerraceSteps;
    public readonly byte Tier;
    public readonly bool IsAnchorPad;
    public readonly bool IsCrossSpan;
    public readonly float LobeIrregularity;
    public readonly float SpineRootDepth;
    public readonly float OrganicPhase;

    public FoldPlateau(Vec3 center, float radiusX, float radiusZ, float thickness, float yawDeg,
        float tiltXDeg, float tiltZDeg, byte sides, byte terraceSteps, byte tier, bool isAnchorPad, bool isCrossSpan)
        : this(center, radiusX, radiusZ, thickness, yawDeg, tiltXDeg, tiltZDeg, sides, terraceSteps, tier,
            isAnchorPad, isCrossSpan, isAnchorPad ? 0.06f : 0.12f, 0.48f, 0f)
    {
    }

    public FoldPlateau(Vec3 center, float radiusX, float radiusZ, float thickness, float yawDeg,
        float tiltXDeg, float tiltZDeg, byte sides, byte terraceSteps, byte tier, bool isAnchorPad, bool isCrossSpan,
        float lobeIrregularity, float spineRootDepth, float organicPhase)
    {
        Center = center;
        RadiusX = radiusX;
        RadiusZ = radiusZ;
        Thickness = thickness;
        YawDeg = yawDeg;
        TiltXDeg = tiltXDeg;
        TiltZDeg = tiltZDeg;
        Sides = sides;
        TerraceSteps = terraceSteps;
        Tier = tier;
        IsAnchorPad = isAnchorPad;
        IsCrossSpan = isCrossSpan;
        LobeIrregularity = lobeIrregularity;
        SpineRootDepth = spineRootDepth;
        OrganicPhase = organicPhase;
    }

    public float BoundingRadius => System.Math.Max(RadiusX, RadiusZ);
}

/// <summary>Procedural Resonant Anchor monument site on a stepped stone temple dais with guaranteed jet attack corridor.</summary>
internal readonly struct FoldAnchorSite
{
    public readonly int Index;
    public readonly byte AltitudeTier;
    public readonly Vec3 Position;
    public readonly float PadRadius;
    public readonly Vec3 ApproachDirection;
    public readonly Vec3 CorridorStart;
    public readonly Vec3 CorridorEnd;
    public readonly float CorridorClearRadius;
    public readonly float HeartPulsePhase;
    public readonly byte RibPetalCount;

    public FoldAnchorSite(int index, byte altitudeTier, Vec3 position, float padRadius,
        Vec3 approachDirection, Vec3 corridorStart, Vec3 corridorEnd, float corridorClearRadius)
        : this(index, altitudeTier, position, padRadius, approachDirection, corridorStart, corridorEnd,
            corridorClearRadius, 0f, 6)
    {
    }

    public FoldAnchorSite(int index, byte altitudeTier, Vec3 position, float padRadius,
        Vec3 approachDirection, Vec3 corridorStart, Vec3 corridorEnd, float corridorClearRadius,
        float heartPulsePhase, byte ribPetalCount)
    {
        Index = index;
        AltitudeTier = altitudeTier;
        Position = position;
        PadRadius = padRadius;
        ApproachDirection = approachDirection;
        CorridorStart = corridorStart;
        CorridorEnd = corridorEnd;
        CorridorClearRadius = corridorClearRadius;
        HeartPulsePhase = heartPulsePhase;
        RibPetalCount = ribPetalCount;
    }
}

/// <summary>Colossal hollow faceted geodesic truss fly-through ring (260-420 m outer diameter) framing Fold flight lines.</summary>
internal readonly struct FoldRing
{
    public readonly Vec3 Center;
    public readonly Vec3 Axis;
    public readonly float OuterRadius;
    public readonly float Thickness;
    public readonly float SpinRateDeg;
    public readonly bool IsCorridorRing;
    public readonly float CurveTwistDeg;
    public readonly float RibSpread;
    public readonly float SwayPhase;

    public FoldRing(Vec3 center, Vec3 axis, float outerRadius, float thickness, float spinRateDeg, bool isCorridorRing)
        : this(center, axis, outerRadius, thickness, spinRateDeg, isCorridorRing, 0f, 1f, 0f)
    {
    }

    public FoldRing(Vec3 center, Vec3 axis, float outerRadius, float thickness, float spinRateDeg, bool isCorridorRing,
        float curveTwistDeg, float ribSpread, float swayPhase)
    {
        Center = center;
        Axis = axis;
        OuterRadius = outerRadius;
        Thickness = thickness;
        SpinRateDeg = spinRateDeg;
        IsCorridorRing = isCorridorRing;
        CurveTwistDeg = curveTwistDeg;
        RibSpread = ribSpread;
        SwayPhase = swayPhase;
    }

    public float Diameter => OuterRadius * 2f;
    public float InnerRadius => System.Math.Max(10f, OuterRadius - Thickness);
}

/// <summary>Towering inverted brutalist monolith spire (350-1100 m tall) descending from the upper steel-indigo haze (y = 2200..3800 m).</summary>
internal readonly struct FoldCeilingTower
{
    public readonly Vec3 TopAnchor;
    public readonly float DropLength;
    public readonly float HalfWidthX;
    public readonly float HalfWidthZ;
    public readonly float YawDeg;
    public readonly byte Sides;
    public readonly byte TierSteps;
    public readonly float StalkCurvature;
    public readonly float SwayPhase;
    public readonly byte SegmentCount;

    public FoldCeilingTower(Vec3 topAnchor, float dropLength, float halfWidthX, float halfWidthZ,
        float yawDeg, byte sides, byte tierSteps)
        : this(topAnchor, dropLength, halfWidthX, halfWidthZ, yawDeg, sides, tierSteps, 0.04f, 0f, 3)
    {
    }

    public FoldCeilingTower(Vec3 topAnchor, float dropLength, float halfWidthX, float halfWidthZ,
        float yawDeg, byte sides, byte tierSteps, float stalkCurvature, float swayPhase, byte segmentCount)
    {
        TopAnchor = topAnchor;
        DropLength = dropLength;
        HalfWidthX = halfWidthX;
        HalfWidthZ = halfWidthZ;
        YawDeg = yawDeg;
        Sides = sides;
        TierSteps = tierSteps;
        StalkCurvature = stalkCurvature;
        SwayPhase = swayPhase;
        SegmentCount = segmentCount;
    }

    public float BottomY => TopAnchor.Y - DropLength;
    public float BoundingRadiusXZ => MathF.Sqrt(HalfWidthX * HalfWidthX + HalfWidthZ * HalfWidthZ);
}

/// <summary>Towering floating brutalist monolith slab or sentinel obelisk (350-860 m tall) placed via Poisson-disc scatter.</summary>
internal readonly struct FoldMonolith
{
    public readonly Vec3 Center;
    public readonly Vec3 HalfExtents;
    public readonly float YawDeg;
    public readonly float PitchDeg;
    public readonly float RollDeg;
    public readonly float BobAmplitude;
    public readonly float BobPhase;
    public readonly byte Style;
    public readonly float CurveLean;
    public readonly float SwayPhase;

    public FoldMonolith(Vec3 center, Vec3 halfExtents, float yawDeg, float pitchDeg, float rollDeg,
        float bobAmplitude, float bobPhase, byte style)
        : this(center, halfExtents, yawDeg, pitchDeg, rollDeg, bobAmplitude, bobPhase, style, 0.04f, bobPhase)
    {
    }

    public FoldMonolith(Vec3 center, Vec3 halfExtents, float yawDeg, float pitchDeg, float rollDeg,
        float bobAmplitude, float bobPhase, byte style, float curveLean, float swayPhase)
    {
        Center = center;
        HalfExtents = halfExtents;
        YawDeg = yawDeg;
        PitchDeg = pitchDeg;
        RollDeg = rollDeg;
        BobAmplitude = bobAmplitude;
        BobPhase = bobPhase;
        Style = style;
        CurveLean = curveLean;
        SwayPhase = swayPhase;
    }

    public float BoundingRadius => HalfExtents.Length;
    public float Height => HalfExtents.Y * 2f;
}

/// <summary>Delicate pale-gold horizon energy tether linking two Resonant Anchor octahedron cores.</summary>
internal readonly struct FoldTether
{
    public readonly int FromAnchor;
    public readonly int ToAnchor;
    public readonly Vec3 Start;
    public readonly Vec3 End;
    public readonly float SagAmplitude;
    public readonly float WrithePhase;

    public FoldTether(int fromAnchor, int toAnchor, Vec3 start, Vec3 end)
        : this(fromAnchor, toAnchor, start, end, 42f, 0f)
    {
    }

    public FoldTether(int fromAnchor, int toAnchor, Vec3 start, Vec3 end, float sagAmplitude, float writhePhase)
    {
        FromAnchor = fromAnchor;
        ToAnchor = toAnchor;
        Start = start;
        End = end;
        SagAmplitude = sagAmplitude;
        WrithePhase = writhePhase;
    }
}

/// <summary>Complete deterministic procedural specification of one Fold pocket dimension.</summary>
internal sealed class FoldLayoutData
{
    public ulong Seed { get; }
    public FoldArchetype Archetype { get; }
    public float Radius { get; }
    public float LayoutYawDeg { get; }
    public float CentralVoidRadius { get; }
    public Vec3 EntryPoint { get; }
    public Vec3 EntryForward { get; }
    public float EntryCorridorLength { get; }
    public float EntryCorridorRadius { get; }
    public FoldAnchorSite[] Anchors { get; }
    public FoldPlateau[] Plateaus { get; }
    public FoldRing[] Rings { get; }
    public FoldCeilingTower[] CeilingTowers { get; }
    public FoldMonolith[] Monoliths { get; }
    public FoldTether[] Tethers { get; }

    public FoldLayoutData(
        ulong seed,
        FoldArchetype archetype,
        float radius,
        float layoutYawDeg,
        float centralVoidRadius,
        Vec3 entryPoint,
        Vec3 entryForward,
        float entryCorridorLength,
        float entryCorridorRadius,
        FoldAnchorSite[] anchors,
        FoldPlateau[] plateaus,
        FoldRing[] rings,
        FoldCeilingTower[] ceilingTowers,
        FoldMonolith[] monoliths,
        FoldTether[] tethers)
    {
        Seed = seed;
        Archetype = archetype;
        Radius = radius;
        LayoutYawDeg = layoutYawDeg;
        CentralVoidRadius = centralVoidRadius;
        EntryPoint = entryPoint;
        EntryForward = entryForward;
        EntryCorridorLength = entryCorridorLength;
        EntryCorridorRadius = entryCorridorRadius;
        Anchors = anchors;
        Plateaus = plateaus;
        Rings = rings;
        CeilingTowers = ceilingTowers;
        Monoliths = monoliths;
        Tethers = tethers;
    }

    /// <summary>Deterministic 64-bit FNV-1a fingerprint over every generated element for cross-run verification.</summary>
    public ulong ComputeDigest()
    {
        unchecked
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, Seed);
            h = Mix(h, (ulong)Archetype);
            h = MixFloat(h, Radius);
            h = MixFloat(h, CentralVoidRadius);
            h = MixVec(h, EntryPoint);
            h = MixVec(h, EntryForward);
            h = Mix(h, (ulong)Anchors.Length);
            for (int i = 0; i < Anchors.Length; i++)
            {
                FoldAnchorSite a = Anchors[i];
                h = Mix(h, a.AltitudeTier);
                h = MixVec(h, a.Position);
                h = MixFloat(h, a.PadRadius);
                h = MixVec(h, a.ApproachDirection);
                h = MixFloat(h, a.HeartPulsePhase);
                h = Mix(h, a.RibPetalCount);
            }
            h = Mix(h, (ulong)Plateaus.Length);
            for (int i = 0; i < Plateaus.Length; i++)
            {
                FoldPlateau p = Plateaus[i];
                h = MixVec(h, p.Center);
                h = MixFloat(h, p.RadiusX);
                h = MixFloat(h, p.RadiusZ);
                h = MixFloat(h, p.Thickness);
                h = MixFloat(h, p.YawDeg);
                h = MixFloat(h, p.TiltXDeg);
                h = MixFloat(h, p.TiltZDeg);
                h = MixFloat(h, p.LobeIrregularity);
                h = MixFloat(h, p.SpineRootDepth);
                h = MixFloat(h, p.OrganicPhase);
                h = Mix(h, (ulong)((p.Sides << 8) | (p.TerraceSteps << 4) | p.Tier | (p.IsAnchorPad ? 128 : 0) | (p.IsCrossSpan ? 64 : 0)));
            }
            h = Mix(h, (ulong)Rings.Length);
            for (int i = 0; i < Rings.Length; i++)
            {
                FoldRing r = Rings[i];
                h = MixVec(h, r.Center);
                h = MixVec(h, r.Axis);
                h = MixFloat(h, r.OuterRadius);
                h = MixFloat(h, r.SpinRateDeg);
                h = MixFloat(h, r.CurveTwistDeg);
                h = MixFloat(h, r.RibSpread);
                h = MixFloat(h, r.SwayPhase);
            }
            h = Mix(h, (ulong)CeilingTowers.Length);
            for (int i = 0; i < CeilingTowers.Length; i++)
            {
                FoldCeilingTower c = CeilingTowers[i];
                h = MixVec(h, c.TopAnchor);
                h = MixFloat(h, c.DropLength);
                h = MixFloat(h, c.HalfWidthX);
                h = MixFloat(h, c.HalfWidthZ);
                h = MixFloat(h, c.StalkCurvature);
                h = MixFloat(h, c.SwayPhase);
                h = Mix(h, c.SegmentCount);
            }
            h = Mix(h, (ulong)Monoliths.Length);
            for (int i = 0; i < Monoliths.Length; i++)
            {
                FoldMonolith m = Monoliths[i];
                h = MixVec(h, m.Center);
                h = MixVec(h, m.HalfExtents);
                h = MixFloat(h, m.YawDeg);
                h = MixFloat(h, m.CurveLean);
                h = MixFloat(h, m.SwayPhase);
                h = Mix(h, m.Style);
            }
            h = Mix(h, (ulong)Tethers.Length);
            for (int i = 0; i < Tethers.Length; i++)
            {
                FoldTether t = Tethers[i];
                h = MixFloat(h, t.SagAmplitude);
                h = MixFloat(h, t.WrithePhase);
            }
            return h;
        }
    }

    private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);
    private static ulong MixFloat(ulong h, float v) => Mix(h, (uint)BitConverter.SingleToInt32Bits(v));
    private static ulong MixVec(ulong h, Vec3 v) => MixFloat(MixFloat(MixFloat(h, v.X), v.Y), v.Z);
}

/// <summary>
/// Pure-C# deterministic procedural Fold generator (85% monumental geometric cosmic horror + 15% void-horror spice):
/// 3 spatial archetypes, 3 tiered Resonant Anchors with unobstructed jet attack corridors, sweeping chains of 5-7 colossal
/// hollow geodesic fly-through rings (260-420 m diameter), bold stepped brutalist plateaus (220-620 m), and towering
/// inverted brutalist monoliths (350-1100 m tall) looming in the haze.
/// </summary>
internal static class FoldLayout
{
    public const float MinAnchorSeparation = 3200f;
    public const float MinCorridorClearance = 500f;
    public const float EntryCorridorClearance = 550f;
    public const float EntryCorridorLen = 2200f;
    public const float AnchorCorridorClearance = 520f;
    public const float AnchorCorridorLen = 1800f;
    public const float RingMinRadius = 130f; // 260 m diameter
    public const float RingMaxRadius = 210f; // 420 m diameter
    public const float CeilingMinTopY = 2200f;
    public const float CeilingMaxTopY = 3800f;
    public const float CeilingMinBottomY = 1950f;
    public const float CeilingMinDrop = 350f;
    public const float CeilingMaxDrop = 1100f;
    public const float MonolithMinHeight = 350f;
    public const float MonolithMaxHeight = 1100f;
    public const float CanyonMonolithMinHeight = 600f;
    public const float AnchorCoreHeightOffset = 68f;
    public const float MaxPlacementRadiusRatio = 0.78f;

    private static readonly float[] TierMinY = { 120f, 420f, 700f };
    private static readonly float[] TierMaxY = { 260f, 580f, 880f };

    /// <summary>Generates a deterministic Fold pocket layout from a 64-bit seed using isolated SplitMix64 child streams.</summary>
    public static FoldLayoutData Generate(ulong seed, float radius = HellRules.DimensionRadius, FoldArchetype? forcedArchetype = null)
    {
        float r = float.IsFinite(radius) && radius >= 4500f ? radius : HellRules.DimensionRadius;
        float maxPlaceR = r * MaxPlacementRadiusRatio;

        var master = new SplitMix64(seed);
        SplitMix64 macroRng = master.Fork();
        SplitMix64 anchorRng = master.Fork();
        SplitMix64 archRng = master.Fork();
        SplitMix64 scatterRng = master.Fork();

        FoldArchetype archetype = forcedArchetype ?? (FoldArchetype)macroRng.NextInt(3);
        float layoutYawRad = macroRng.Range(0f, MathF.PI * 2f);
        ulong noiseSeed = macroRng.NextU64();
        ulong voronoiSeed = macroRng.NextU64();
        float centralVoidRadius = archetype == FoldArchetype.ConcentricRiftRings
            ? macroRng.Range(1150f, 1450f)
            : macroRng.Range(550f, 850f);
        float shearAzimuthRad = layoutYawRad + macroRng.Range(-0.28f, 0.28f);

        // Entry vista placed opposite the primary azimuth looking straight through the geodesic ring chain toward Anchor 0.
        float entryAzimuth = layoutYawRad + MathF.PI;
        float entryR = r * 0.59f;
        Vec3 entryPoint = new Vec3(MathF.Cos(entryAzimuth) * entryR, 820f, MathF.Sin(entryAzimuth) * entryR);
        Vec3 entryForward = new Vec3(-MathF.Cos(entryAzimuth), -0.04f, -MathF.Sin(entryAzimuth)).Normalized;
        Vec3 entryCorridorEnd = entryPoint + entryForward * EntryCorridorLen;

        // 1. Place 3 Resonant Anchors on distinct Low / Mid / High altitude tiers.
        FoldAnchorSite[] anchors = PlaceAnchors(ref anchorRng, r, layoutYawRad);
        FoldTether[] tethers = BuildTethers(ref anchorRng, anchors);

        // 2. Build sweeping chain of 5-7 colossal hollow geodesic rings (260-420 m dia) + flanking anchor rings.
        List<FoldRing> rings = PlaceRings(ref archRng, archetype, entryPoint, entryForward, anchors);

        // 3. Build anchor plinths + vista-framing foreground/midground plateaus + archetype terraced plateaus.
        List<FoldPlateau> plateaus = BuildPlateaus(
            ref archRng, archetype, r, maxPlaceR, centralVoidRadius, layoutYawRad, shearAzimuthRad,
            noiseSeed, voronoiSeed, entryPoint, entryForward, entryCorridorEnd, anchors, rings);

        // 4. Build towering inverted brutalist ceiling monoliths (350-1100 m tall) framing the upper haze.
        List<FoldCeilingTower> ceilingTowers = PlaceCeilingTowers(
            ref archRng, archetype, maxPlaceR, entryPoint, entryForward, anchors);

        // 5. Foreground framing canyon-monoliths (600-1100 m tall) + Poisson-disc towering floating monoliths.
        List<FoldMonolith> monoliths = PlaceMonoliths(
            ref scatterRng, archetype, maxPlaceR, centralVoidRadius,
            entryPoint, entryForward, entryCorridorEnd, anchors, plateaus, rings);

        return new FoldLayoutData(
            seed,
            archetype,
            r,
            Scalar.Wrap360(layoutYawRad * Scalar.Rad2Deg),
            centralVoidRadius,
            entryPoint,
            entryForward,
            EntryCorridorLen,
            EntryCorridorClearance,
            anchors,
            plateaus.ToArray(),
            rings.ToArray(),
            ceilingTowers.ToArray(),
            monoliths.ToArray(),
            tethers);
    }

    /// <summary>Deterministic pure-C# terraced fBm + Voronoi shear elevation sampler in [0, 900] m.</summary>
    public static float SampleTerracedElevation(float x, float z, ulong noiseSeed, ulong voronoiSeed, out float voronoiEdge)
    {
        float fbm = Fbm2D(x * 0.00024f, z * 0.00024f, noiseSeed, 3);
        Voronoi2D(x * 0.00038f, z * 0.00038f, voronoiSeed, out float edgeDist, out float cellHash);
        voronoiEdge = edgeDist;

        // Combine broad fBm with cell-level architectural shear, then quantize into 6 crisp terraced shelves.
        float raw = Scalar.Clamp01(fbm * 0.65f + cellHash * 0.35f);
        float steps = 6f;
        float scaled = raw * steps;
        float floored = MathF.Floor(scaled);
        float frac = scaled - floored;
        float stepped = (floored + Scalar.SmoothStep(0.35f, 0.65f, frac)) / steps;
        return stepped * 900f;
    }

    private static FoldAnchorSite[] PlaceAnchors(ref SplitMix64 rng, float radius, float layoutYawRad)
    {
        byte[] tiers = { 0, 1, 2 };
        for (int i = tiers.Length - 1; i > 0; i--)
        {
            int swap = rng.NextInt(i + 1);
            (tiers[i], tiers[swap]) = (tiers[swap], tiers[i]);
        }

        var anchors = new FoldAnchorSite[HellRules.Anchors];
        float sectorStep = MathF.PI * 2f / HellRules.Anchors;
        float minR = radius * 0.39f;
        float maxR = radius * 0.56f;

        for (int i = 0; i < HellRules.Anchors; i++)
        {
            byte tier = tiers[i];
            float jitterDeg = i == 0 ? rng.Range(-10f, 10f) : rng.Range(-12f, 12f);
            float azimuth = layoutYawRad + i * sectorStep + jitterDeg * Scalar.Deg2Rad;
            float radial = rng.Range(minR, maxR);
            float y = rng.Range(TierMinY[tier], TierMaxY[tier]);
            float padRadius = rng.Range(280f, 340f);

            Vec3 pos = new Vec3(MathF.Cos(azimuth) * radial, y, MathF.Sin(azimuth) * radial);
            Vec3 flatOutward = new Vec3(MathF.Cos(azimuth), 0f, MathF.Sin(azimuth));
            Vec3 approachDir = new Vec3(flatOutward.X * 0.9945f, -0.1045f, flatOutward.Z * 0.9945f).Normalized;
            Vec3 corridorEnd = pos - flatOutward * (padRadius + 180f) + new Vec3(0f, 140f, 0f);
            Vec3 corridorStart = corridorEnd - approachDir * AnchorCorridorLen;

            float pulsePhase = rng.Range(0f, MathF.PI * 2f);
            byte pylonCount = (byte)(4 + rng.NextInt(3)); // 4..6 sleek angled dark obsidian pylons around the octahedron

            anchors[i] = new FoldAnchorSite(
                i, tier, pos, padRadius, approachDir, corridorStart, corridorEnd, AnchorCorridorClearance,
                pulsePhase, pylonCount);
        }

        return anchors;
    }

    private static FoldTether[] BuildTethers(ref SplitMix64 rng, FoldAnchorSite[] anchors)
    {
        var tethers = new FoldTether[anchors.Length];
        for (int i = 0; i < anchors.Length; i++)
        {
            int next = (i + 1) % anchors.Length;
            Vec3 start = anchors[i].Position + new Vec3(0f, AnchorCoreHeightOffset, 0f);
            Vec3 end = anchors[next].Position + new Vec3(0f, AnchorCoreHeightOffset, 0f);
            float sag = rng.Range(18f, 45f); // Taut surgical pale-gold energy tethers with subtle tension bow
            float writhePhase = rng.Range(0f, MathF.PI * 2f);
            tethers[i] = new FoldTether(i, next, start, end, sag, writhePhase);
        }
        return tethers;
    }

    private static List<FoldRing> PlaceRings(
        ref SplitMix64 rng,
        FoldArchetype archetype,
        Vec3 entryPoint,
        Vec3 entryForward,
        FoldAnchorSite[] anchors)
    {
        var rings = new List<FoldRing>(14);

        // Sweeping hero perspective tunnel of 5-7 colossal hollow geodesic fly-through rings (260-420 m dia)
        // tightly sequenced from Entry across the central chasm curving gracefully toward Anchor 0.
        int chainCount = 5 + rng.NextInt(3); // 5, 6, or 7 colossal rings in the hero vista tunnel
        Vec3 side = Vec3.Cross(Vec3.Up, entryForward).Normalized;
        float lateralBow = (rng.NextInt(2) == 0 ? 1f : -1f) * rng.Range(190f, 360f);
        Vec3 startPt = entryPoint + entryForward * 420f;
        Vec3 anchorTarget = anchors[0].CorridorEnd + new Vec3(0f, 55f, 0f);
        Vec3 toAnchor = anchorTarget - startPt;
        float totalSpan = toAnchor.Length;
        float tunnelSpan = System.Math.Min(totalSpan, 3100f + chainCount * 160f); // Tight ~520-640 m ring-to-ring rhythm
        Vec3 endPt = totalSpan > 1f ? startPt + toAnchor * (tunnelSpan / totalSpan) : anchorTarget;
        Vec3 midControl = Vec3.Lerp(startPt, endPt, 0.48f) + side * lateralBow + new Vec3(0f, rng.Range(-65f, 85f), 0f);

        for (int i = 0; i < chainCount; i++)
        {
            float frac = chainCount > 1 ? i / (float)(chainCount - 1) : 0.5f;
            float t = Scalar.Lerp(0.04f, 0.96f, frac);
            Vec3 center = QuadBezier(startPt, midControl, endPt, t);
            Vec3 tangent = QuadBezierTangent(startPt, midControl, endPt, t).Normalized;
            // Foreground rings open grand (350-420 m dia), tapering rhythmically down the perspective tunnel (276-376 m dia).
            float outerR = i == 0
                ? rng.Range(178f, RingMaxRadius)
                : rng.Range(138f, 188f);
            float thickness = rng.Range(20f, 28f);
            float spin = (i % 2 == 0 ? 1f : -1f) * rng.Range(2.2f, 5.0f);
            float twist = rng.Range(-6f, 6f);
            float swayPhase = rng.Range(0f, MathF.PI * 2f);
            rings.Add(new FoldRing(center, tangent, outerR, thickness, spin, isCorridorRing: true, twist, 1f, swayPhase));
        }

        // 2 colossal geodesic rings framing each flanking anchor's approach corridor (Anchors 1 & 2).
        for (int a = 1; a < anchors.Length; a++)
        {
            FoldAnchorSite anchor = anchors[a];
            for (int k = 0; k < 2; k++)
            {
                float t = k == 0 ? 0.28f : 0.72f;
                Vec3 center = Vec3.Lerp(anchor.CorridorStart, anchor.CorridorEnd, t);
                float outerR = rng.Range(RingMinRadius, 178f); // 260..356 m diameter
                float thickness = rng.Range(16f, 24f);
                float spin = ((a + k) % 2 == 0 ? 1f : -1f) * rng.Range(2.2f, 5.0f);
                float twist = rng.Range(-8f, 8f);
                float swayPhase = rng.Range(0f, MathF.PI * 2f);
                rings.Add(new FoldRing(center, anchor.ApproachDirection, outerR, thickness, spin, isCorridorRing: true, twist, 1f, swayPhase));
            }
        }

        // Monumental vertical crown ring hovering over the central abyss shaft in ConcentricRiftRings.
        if (archetype == FoldArchetype.ConcentricRiftRings)
        {
            Vec3 axis = new Vec3(rng.Range(-0.12f, 0.12f), 1f, rng.Range(-0.12f, 0.12f)).Normalized;
            rings.Add(new FoldRing(
                new Vec3(0f, rng.Range(580f, 840f), 0f), axis, rng.Range(180f, RingMaxRadius), 24f, 2.5f, false,
                rng.Range(-6f, 6f), 1f, rng.Range(0f, MathF.PI * 2f)));
        }

        return rings;
    }

    private static List<FoldPlateau> BuildPlateaus(
        ref SplitMix64 rng,
        FoldArchetype archetype,
        float radius,
        float maxPlaceR,
        float centralVoidRadius,
        float layoutYawRad,
        float shearAzimuthRad,
        ulong noiseSeed,
        ulong voronoiSeed,
        Vec3 entryStart,
        Vec3 entryForward,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings)
    {
        var plateaus = new List<FoldPlateau>(44);

        // 1. Guaranteed level stepped brutalist temple plinths with deep sculpted rocky undercuts under the 3 Anchors.
        for (int i = 0; i < anchors.Length; i++)
        {
            FoldAnchorSite a = anchors[i];
            byte sides = (byte)(archetype == FoldArchetype.MonolithShear ? 4 : 8);
            plateaus.Add(new FoldPlateau(
                a.Position,
                a.PadRadius,
                a.PadRadius,
                thickness: rng.Range(340f, 440f),
                yawDeg: Scalar.Wrap360(rng.Range(0f, 360f)),
                tiltXDeg: 0f,
                tiltZDeg: 0f,
                sides: sides,
                terraceSteps: 3,
                tier: a.AltitudeTier,
                isAnchorPad: true,
                isCrossSpan: false,
                lobeIrregularity: rng.Range(0.04f, 0.08f),
                spineRootDepth: rng.Range(0.45f, 0.65f),
                organicPhase: rng.Range(0f, MathF.PI * 2f)));
        }

        // 2. Foreground & midground vista-framing stepped brutalist plateaus flanking the Entry-to-Anchor-0 chasm.
        Vec3 flatFwd = new Vec3(entryForward.X, 0f, entryForward.Z).Normalized;
        Vec3 flatRight = new Vec3(-flatFwd.Z, 0f, flatFwd.X);
        float[] alongSteps = { 950f, 1650f, 2550f, 3350f };
        for (int i = 0; i < alongSteps.Length; i++)
        {
            float sideSign = (i & 1) == 0 ? -1f : 1f;
            float rx = rng.Range(260f, 440f);
            float rz = rx * rng.Range(0.78f, 1.20f);
            float bound = System.Math.Max(rx, rz);
            float lateral = sideSign * (EntryCorridorClearance + bound + rng.Range(220f, 460f));
            Vec3 basePos = entryStart + flatFwd * alongSteps[i] + flatRight * lateral;
            float dist = MathF.Sqrt(basePos.X * basePos.X + basePos.Z * basePos.Z);
            if (dist > maxPlaceR - 260f) continue;

            float y = rng.Range(240f, 740f);
            float thickness = rng.Range(310f, 460f);
            Vec3 center = new Vec3(basePos.X, y, basePos.Z);
            if (!IsClearOfCorridorsAndAnchors(center, bound, thickness, entryStart, entryEnd, anchors, rings, plateaus, 180f))
                continue;

            byte sides = (byte)(i % 2 == 0 ? 4 : 8);
            byte tier = (byte)(y < 300f ? 0 : y < 600f ? 1 : 2);
            plateaus.Add(new FoldPlateau(
                center, rx, rz, thickness,
                yawDeg: Scalar.Wrap360(layoutYawRad * Scalar.Rad2Deg + rng.Range(-20f, 20f)),
                tiltXDeg: 0f,
                tiltZDeg: 0f,
                sides: sides,
                terraceSteps: (byte)(3 + (i % 2)),
                tier: tier,
                isAnchorPad: false,
                isCrossSpan: false,
                lobeIrregularity: rng.Range(0.06f, 0.14f),
                spineRootDepth: rng.Range(0.38f, 0.62f),
                organicPhase: rng.Range(0f, MathF.PI * 2f)));
        }

        // 3. Archetype-specific macro plateau field across foreground, midground, and background.
        switch (archetype)
        {
            case FoldArchetype.FracturedArchipelago:
                BuildArchipelagoPlateaus(ref rng, maxPlaceR, centralVoidRadius, noiseSeed, voronoiSeed,
                    entryStart, entryEnd, anchors, rings, plateaus);
                break;

            case FoldArchetype.ConcentricRiftRings:
                BuildConcentricRingPlateaus(ref rng, radius, maxPlaceR, centralVoidRadius, layoutYawRad,
                    noiseSeed, voronoiSeed, entryStart, entryEnd, anchors, rings, plateaus);
                break;

            default:
                BuildMonolithShearPlateaus(ref rng, maxPlaceR, shearAzimuthRad, noiseSeed, voronoiSeed,
                    entryStart, entryEnd, anchors, rings, plateaus);
                break;
        }

        return plateaus;
    }

    private static void BuildArchipelagoPlateaus(
        ref SplitMix64 rng,
        float maxPlaceR,
        float centralVoidRadius,
        ulong noiseSeed,
        ulong voronoiSeed,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings,
        List<FoldPlateau> plateaus)
    {
        const float cell = 1420f;
        int halfGrid = (int)MathF.Ceiling(maxPlaceR / cell);
        const int targetTotal = 32;

        var candidates = new List<(float x, float z)>(108);
        for (int gx = -halfGrid; gx <= halfGrid; gx++)
        {
            for (int gz = -halfGrid; gz <= halfGrid; gz++)
            {
                float x = (gx + rng.Range(-0.36f, 0.36f)) * cell;
                float z = (gz + rng.Range(-0.36f, 0.36f)) * cell;
                float dist = MathF.Sqrt(x * x + z * z);
                if (dist < centralVoidRadius + 260f || dist > maxPlaceR - 320f) continue;
                candidates.Add((x, z));
            }
        }
        Shuffle(candidates, ref rng);

        for (int i = 0; i < candidates.Count && plateaus.Count < targetTotal; i++)
        {
            (float x, float z) = candidates[i];
            float y = SampleTerracedElevation(x, z, noiseSeed, voronoiSeed, out float voronoiEdge);
            if (voronoiEdge < 0.08f) continue;

            float rx = rng.Range(230f, 580f);
            float rz = Scalar.Clamp(rx * rng.Range(0.75f, 1.22f), 220f, 620f);
            float thickness = rng.Range(260f, 460f);
            Vec3 center = new Vec3(x, y, z);
            float bound = System.Math.Max(rx, rz);

            if (!IsClearOfCorridorsAndAnchors(center, bound, thickness, entryStart, entryEnd, anchors, rings, plateaus, 180f))
                continue;

            byte sides = (byte)(rng.NextInt(3) switch { 0 => 4, 1 => 6, _ => 8 });
            byte tier = (byte)(y < 300f ? 0 : y < 600f ? 1 : 2);
            plateaus.Add(new FoldPlateau(
                center, rx, rz, thickness,
                yawDeg: rng.Range(0f, 360f),
                tiltXDeg: 0f,
                tiltZDeg: 0f,
                sides: sides,
                terraceSteps: (byte)(2 + rng.NextInt(3)),
                tier: tier,
                isAnchorPad: false,
                isCrossSpan: false,
                lobeIrregularity: rng.Range(0.06f, 0.16f),
                spineRootDepth: rng.Range(0.40f, 0.68f),
                organicPhase: rng.Range(0f, MathF.PI * 2f)));
        }
    }

    private static void BuildConcentricRingPlateaus(
        ref SplitMix64 rng,
        float radius,
        float maxPlaceR,
        float centralVoidRadius,
        float layoutYawRad,
        ulong noiseSeed,
        ulong voronoiSeed,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings,
        List<FoldPlateau> plateaus)
    {
        float[] ringRadii = { System.Math.Max(centralVoidRadius + 850f, radius * 0.28f), radius * 0.54f, radius * 0.70f };
        int[] ringSegments = { 10, 14, 16 };
        float[] radialThickness = { 320f, 400f, 360f };

        for (int rIdx = 0; rIdx < ringRadii.Length; rIdx++)
        {
            float ringR = ringRadii[rIdx];
            if (ringR + radialThickness[rIdx] > maxPlaceR) continue;
            int count = ringSegments[rIdx];
            float step = MathF.PI * 2f / count;
            float ringOffset = layoutYawRad + rIdx * 0.41f;

            for (int s = 0; s < count; s++)
            {
                if (rng.NextFloat() < 0.20f) continue;

                float angle = ringOffset + s * step + rng.Range(-0.08f, 0.08f);
                float jitterR = ringR + rng.Range(-140f, 140f);
                float x = MathF.Cos(angle) * jitterR;
                float z = MathF.Sin(angle) * jitterR;
                float baseY = SampleTerracedElevation(x, z, noiseSeed, voronoiSeed, out _);
                float y = Scalar.Clamp(baseY * 0.72f + rIdx * 170f, 60f, 880f);

                float rx = Scalar.Clamp(radialThickness[rIdx] * rng.Range(0.75f, 1.10f), 220f, 620f);
                float rz = Scalar.Clamp((ringR * step * 0.44f) * rng.Range(0.72f, 0.98f), 240f, 620f);
                float thickness = rng.Range(260f, 440f);
                Vec3 center = new Vec3(x, y, z);
                float bound = System.Math.Max(rx, rz);

                if (!IsClearOfCorridorsAndAnchors(center, bound, thickness, entryStart, entryEnd, anchors, rings, plateaus, 140f))
                    continue;

                float radialTilt = (rIdx == 0 ? 1f : -1f) * rng.Range(4f, 9.5f);
                float tiltX = MathF.Sin(angle) * radialTilt;
                float tiltZ = -MathF.Cos(angle) * radialTilt;
                byte tier = (byte)(y < 300f ? 0 : y < 600f ? 1 : 2);
                plateaus.Add(new FoldPlateau(
                    center, rx, rz, thickness,
                    yawDeg: Scalar.Wrap360(angle * Scalar.Rad2Deg),
                    tiltXDeg: tiltX,
                    tiltZDeg: tiltZ,
                    sides: 4,
                    terraceSteps: (byte)(2 + (rIdx % 2)),
                    tier: tier,
                    isAnchorPad: false,
                    isCrossSpan: false,
                    lobeIrregularity: rng.Range(0.06f, 0.14f),
                    spineRootDepth: rng.Range(0.38f, 0.64f),
                    organicPhase: rng.Range(0f, MathF.PI * 2f)));
            }
        }
    }

    private static void BuildMonolithShearPlateaus(
        ref SplitMix64 rng,
        float maxPlaceR,
        float shearAzimuthRad,
        ulong noiseSeed,
        ulong voronoiSeed,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings,
        List<FoldPlateau> plateaus)
    {
        float cosA = MathF.Cos(shearAzimuthRad);
        float sinA = MathF.Sin(shearAzimuthRad);
        float yawDeg = Scalar.Wrap360(shearAzimuthRad * Scalar.Rad2Deg);

        const float lanePitch = 1650f;
        const float alongStep = 1450f;
        for (int lane = -3; lane <= 3; lane++)
        {
            float acrossBase = lane * lanePitch;
            for (int seg = -3; seg <= 3; seg++)
            {
                float along = seg * alongStep + rng.Range(-220f, 220f);
                float across = acrossBase + rng.Range(-140f, 140f);
                float x = cosA * across - sinA * along;
                float z = sinA * across + cosA * along;
                float dist = MathF.Sqrt(x * x + z * z);
                if (dist > maxPlaceR - 420f) continue;

                float y = SampleTerracedElevation(x, z, noiseSeed, voronoiSeed, out _);
                y = Scalar.Clamp(y * 0.85f + (System.Math.Abs(lane) % 2) * 180f, 50f, 890f);
                float rx = rng.Range(220f, 360f);
                float rz = rng.Range(420f, 620f);
                float thickness = rng.Range(300f, 480f);
                Vec3 center = new Vec3(x, y, z);
                float bound = System.Math.Max(rx, rz);

                if (!IsClearOfCorridorsAndAnchors(center, bound, thickness, entryStart, entryEnd, anchors, rings, plateaus, 160f))
                    continue;

                byte tier = (byte)(y < 300f ? 0 : y < 600f ? 1 : 2);
                plateaus.Add(new FoldPlateau(
                    center, rx, rz, thickness,
                    yawDeg: yawDeg,
                    tiltXDeg: 0f,
                    tiltZDeg: 0f,
                    sides: 4,
                    terraceSteps: 3,
                    tier: tier,
                    isAnchorPad: false,
                    isCrossSpan: false,
                    lobeIrregularity: rng.Range(0.05f, 0.12f),
                    spineRootDepth: rng.Range(0.42f, 0.68f),
                    organicPhase: rng.Range(0f, MathF.PI * 2f)));
            }
        }

        // Suspended architectural cross-spans bridging the open canyons between parallel ravine walls.
        var spanCandidates = new List<(float x, float z)>(32);
        for (int lane = -2; lane <= 2; lane++)
        {
            float acrossMid = (lane + 0.5f) * lanePitch;
            for (int seg = -3; seg <= 3; seg++)
            {
                float along = seg * alongStep + rng.Range(-240f, 240f);
                float x = cosA * acrossMid - sinA * along;
                float z = sinA * acrossMid + cosA * along;
                if (x * x + z * z > (maxPlaceR - 600f) * (maxPlaceR - 600f)) continue;
                spanCandidates.Add((x, z));
            }
        }
        Shuffle(spanCandidates, ref rng);

        int spansAdded = 0;
        var spanCenters = new List<Vec3>(8);
        for (int i = 0; i < spanCandidates.Count && spansAdded < 6; i++)
        {
            (float x, float z) = spanCandidates[i];
            float y = rng.Range(380f, 790f);
            float spanHalfLen = rng.Range(400f, 540f);
            float spanHalfWidth = rng.Range(85f, 130f);
            float thickness = rng.Range(105f, 175f);
            Vec3 center = new Vec3(x, y, z);

            if (!IsClearOfCorridorsAnchorsAndRings(center, spanHalfLen, entryStart, entryEnd, anchors, rings))
                continue;

            bool overlapsSpan = false;
            for (int s = 0; s < spanCenters.Count; s++)
            {
                if (Scalar.Distance2D(x, z, spanCenters[s].X, spanCenters[s].Z) < 1100f)
                {
                    overlapsSpan = true;
                    break;
                }
            }
            if (overlapsSpan) continue;

            plateaus.Add(new FoldPlateau(
                center, spanHalfLen, spanHalfWidth, thickness,
                yawDeg: yawDeg,
                tiltXDeg: 0f,
                tiltZDeg: 0f,
                sides: 4,
                terraceSteps: 2,
                tier: (byte)(y < 540f ? 1 : 2),
                isAnchorPad: false,
                isCrossSpan: true,
                lobeIrregularity: rng.Range(0.04f, 0.10f),
                spineRootDepth: rng.Range(0.32f, 0.52f),
                organicPhase: rng.Range(0f, MathF.PI * 2f)));
            spanCenters.Add(center);
            spansAdded++;
        }
    }

    private static List<FoldCeilingTower> PlaceCeilingTowers(
        ref SplitMix64 rng,
        FoldArchetype archetype,
        float maxPlaceR,
        Vec3 entryPoint,
        Vec3 entryForward,
        FoldAnchorSite[] anchors)
    {
        int target = archetype == FoldArchetype.MonolithShear ? 24 : 16;
        var towers = new List<FoldCeilingTower>(target);

        // 1. Guaranteed upper-left / upper-right inverted brutalist monolith spires framing the opening Entry Vista.
        Vec3 flatFwd = new Vec3(entryForward.X, 0f, entryForward.Z).Normalized;
        Vec3 flatRight = new Vec3(-flatFwd.Z, 0f, flatFwd.X);
        float[] vistaAlong = { 2100f, 3400f, 4700f, 5600f };
        for (int i = 0; i < vistaAlong.Length && towers.Count < target; i++)
        {
            float sideSign = (i & 1) == 0 ? -1f : 1f;
            float lateral = sideSign * rng.Range(1350f, 2400f);
            Vec3 p = entryPoint + flatFwd * vistaAlong[i] + flatRight * lateral;
            if (MathF.Sqrt(p.X * p.X + p.Z * p.Z) > maxPlaceR) continue;
            TryAddCeilingTower(ref rng, archetype, p.X, p.Z, anchors, towers, heroScale: true);
        }

        // 2. Jittered-grid canopy of towering inverted brutalist monoliths across the Fold sky haze.
        float cell = archetype == FoldArchetype.MonolithShear ? 1500f : 1850f;
        int halfGrid = (int)MathF.Ceiling(maxPlaceR / cell);
        var candidates = new List<(float x, float z)>(96);
        for (int gx = -halfGrid; gx <= halfGrid; gx++)
        {
            for (int gz = -halfGrid; gz <= halfGrid; gz++)
            {
                float x = (gx + rng.Range(-0.34f, 0.34f)) * cell;
                float z = (gz + rng.Range(-0.34f, 0.34f)) * cell;
                float d = MathF.Sqrt(x * x + z * z);
                if (d < 550f || d > maxPlaceR) continue;
                candidates.Add((x, z));
            }
        }
        Shuffle(candidates, ref rng);

        for (int i = 0; i < candidates.Count && towers.Count < target; i++)
            TryAddCeilingTower(ref rng, archetype, candidates[i].x, candidates[i].z, anchors, towers, heroScale: false);

        return towers;
    }

    private static void TryAddCeilingTower(
        ref SplitMix64 rng,
        FoldArchetype archetype,
        float x,
        float z,
        FoldAnchorSite[] anchors,
        List<FoldCeilingTower> towers,
        bool heroScale)
    {
        float wx = heroScale ? rng.Range(115f, 210f) : rng.Range(85f, 195f);
        float wz = heroScale ? rng.Range(115f, 210f) : rng.Range(85f, 195f);
        float boundXZ = MathF.Sqrt(wx * wx + wz * wz);

        for (int a = 0; a < anchors.Length; a++)
        {
            if (Scalar.Distance2D(x, z, anchors[a].Position.X, anchors[a].Position.Z) < anchors[a].PadRadius + boundXZ + 180f)
                return;
        }
        for (int t = 0; t < towers.Count; t++)
        {
            if (Scalar.Distance2D(x, z, towers[t].TopAnchor.X, towers[t].TopAnchor.Z) < 920f)
                return;
        }

        // TopAnchor at 2450..3800 m guarantees DropLength >= 450 m (hero: 620..1100 m) while keeping BottomY >= 1950 m!
        float topY = heroScale ? rng.Range(2650f, 3450f) : rng.Range(2450f, CeilingMaxTopY);
        float maxDrop = System.Math.Min(CeilingMaxDrop, topY - CeilingMinBottomY);
        float minDrop = heroScale ? 620f : 420f;
        float wantMax = (heroScale || archetype == FoldArchetype.MonolithShear) ? CeilingMaxDrop : 940f;
        float drop = System.Math.Min(maxDrop, rng.Range(minDrop, System.Math.Max(minDrop, wantMax)));
        if (drop < CeilingMinDrop) drop = System.Math.Min(maxDrop, CeilingMinDrop);

        byte sides = (byte)(rng.NextInt(3) == 0 ? 6 : 4);
        float curvature = rng.Range(0.02f, 0.09f); // Monumental upright architectural spires with subtle uncanny skew
        float swayPhase = rng.Range(0f, MathF.PI * 2f);
        byte segments = (byte)(3 + rng.NextInt(3)); // 3..5 stepped brutalist tiers
        towers.Add(new FoldCeilingTower(
            new Vec3(x, topY, z), drop, wx, wz, rng.Range(0f, 360f), sides, (byte)(2 + rng.NextInt(2)),
            curvature, swayPhase, segments));
    }

    private static List<FoldMonolith> PlaceMonoliths(
        ref SplitMix64 rng,
        FoldArchetype archetype,
        float maxPlaceR,
        float centralVoidRadius,
        Vec3 entryStart,
        Vec3 entryForward,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldPlateau> plateaus,
        List<FoldRing> rings)
    {
        int target = archetype == FoldArchetype.MonolithShear ? 46 : 38;
        const float minSpacing = 660f;
        var monoliths = new List<FoldMonolith>(target);

        // 1. Two colossal foreground framing canyon-monoliths flanking the Entry-to-Anchor-0 vista
        // (±680..840 m off-axis, 640..1080 m tall) while staying strictly outside the 550 m unobstructed entry corridor!
        Vec3 flatFwd = new Vec3(entryForward.X, 0f, entryForward.Z).Normalized;
        Vec3 flatRight = new Vec3(-flatFwd.Z, 0f, flatFwd.X);
        float[] canyonAlong = { 760f, 1140f };
        for (int sideIdx = 0; sideIdx < 2; sideIdx++)
        {
            float sideSign = sideIdx == 0 ? -1f : 1f;
            float hx = rng.Range(62f, 92f);
            float hz = rng.Range(54f, 84f);
            float hy = rng.Range(330f, 520f); // 660..1040 m tall monumental canyon walls
            float rXZ = MathF.Sqrt(hx * hx + hz * hz);
            float along = canyonAlong[sideIdx] + rng.Range(-90f, 110f);
            float lateral = sideSign * System.Math.Clamp(EntryCorridorClearance + rXZ + rng.Range(55f, 155f), 690f, 845f);
            Vec3 basePos = entryStart + flatFwd * along + flatRight * lateral;
            Vec3 center = new Vec3(basePos.X, rng.Range(560f, 760f), basePos.Z);
            Vec3 half = new Vec3(hx, hy, hz);

            if (IsVerticalPrismClear(center, half, entryStart, entryEnd, anchors, rings, plateaus, 60f))
            {
                monoliths.Add(new FoldMonolith(
                    center, half,
                    yawDeg: Scalar.Wrap360(Vec3.HeadingDeg(flatFwd) + rng.Range(-14f, 14f)),
                    pitchDeg: rng.Range(-2f, 2f),
                    rollDeg: sideSign * rng.Range(1.5f, 4.5f),
                    bobAmplitude: rng.Range(2.5f, 6f),
                    bobPhase: rng.Range(0f, MathF.PI * 2f),
                    style: 0,
                    curveLean: rng.Range(0.02f, 0.06f),
                    swayPhase: rng.Range(0f, MathF.PI * 2f)));
            }
        }

        // 2. Poisson-disc / jittered-grid scatter of towering brutalist monolith slabs & sentinel obelisks.
        const float cell = 1020f;
        int halfGrid = (int)MathF.Ceiling(maxPlaceR / cell);

        var candidates = new List<(float x, float z)>(176);
        for (int gx = -halfGrid; gx <= halfGrid; gx++)
        {
            for (int gz = -halfGrid; gz <= halfGrid; gz++)
            {
                float x = (gx + rng.Range(-0.42f, 0.42f)) * cell;
                float z = (gz + rng.Range(-0.42f, 0.42f)) * cell;
                float d = MathF.Sqrt(x * x + z * z);
                if (d < centralVoidRadius * 0.85f || d > maxPlaceR) continue;
                candidates.Add((x, z));
            }
        }
        Shuffle(candidates, ref rng);

        for (int i = 0; i < candidates.Count && monoliths.Count < target; i++)
        {
            (float x, float z) = candidates[i];
            byte style = (byte)rng.NextInt(3);
            Vec3 half = style switch
            {
                0 => new Vec3(rng.Range(42f, 92f), rng.Range(185f, 410f), rng.Range(28f, 64f)), // Towering brutalist slab
                1 => new Vec3(rng.Range(34f, 74f), rng.Range(175f, 340f), rng.Range(34f, 74f)), // Faceted obsidian shard
                _ => new Vec3(rng.Range(28f, 56f), rng.Range(230f, 480f), rng.Range(28f, 56f)), // Cyclopean sentinel obelisk
            };
            float y = rng.Range(240f, 1280f);
            Vec3 center = new Vec3(x, y, z);

            if (!IsVerticalPrismClear(center, half, entryStart, entryEnd, anchors, rings, plateaus, 90f))
                continue;

            bool tooClose = false;
            for (int m = 0; m < monoliths.Count; m++)
            {
                if (Scalar.Distance2D(x, z, monoliths[m].Center.X, monoliths[m].Center.Z) < minSpacing)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            float pitch = style == 1 ? rng.Range(-9f, 9f) : rng.Range(-2.5f, 2.5f);
            float roll = style == 1 ? rng.Range(-9f, 9f) : rng.Range(-2.5f, 2.5f);
            float curveLean = rng.Range(0.02f, 0.09f);
            float swayPhase = rng.Range(0f, MathF.PI * 2f);
            monoliths.Add(new FoldMonolith(
                center, half, rng.Range(0f, 360f), pitch, roll,
                bobAmplitude: rng.Range(3f, 10f),
                bobPhase: rng.Range(0f, MathF.PI * 2f),
                style: style,
                curveLean: curveLean,
                swayPhase: swayPhase));
        }

        return monoliths;
    }

    private static bool IsVerticalPrismClear(
        Vec3 center,
        Vec3 halfExtents,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings,
        List<FoldPlateau> existingPlateaus,
        float plateauGap)
    {
        float rXZ = MathF.Sqrt(halfExtents.X * halfExtents.X + halfExtents.Z * halfExtents.Z);
        if (ClearanceSegmentToVerticalCylinder(center, rXZ, halfExtents.Y, entryStart, entryEnd) < EntryCorridorClearance)
            return false;

        for (int i = 0; i < anchors.Length; i++)
        {
            FoldAnchorSite a = anchors[i];
            if (Scalar.Distance2D(center.X, center.Z, a.Position.X, a.Position.Z) < a.PadRadius + rXZ + 180f)
                return false;
            if (ClearanceSegmentToVerticalCylinder(center, rXZ, halfExtents.Y, a.CorridorStart, a.CorridorEnd) < a.CorridorClearRadius)
                return false;
        }

        for (int i = 0; i < rings.Count; i++)
        {
            FoldRing ring = rings[i];
            float dxz = System.Math.Max(0f, Scalar.Distance2D(ring.Center.X, ring.Center.Z, center.X, center.Z) - rXZ);
            float dy = System.Math.Max(0f, MathF.Abs(ring.Center.Y - center.Y) - halfExtents.Y);
            if (MathF.Sqrt(dxz * dxz + dy * dy) < ring.OuterRadius + 90f)
                return false;
        }

        for (int i = 0; i < existingPlateaus.Count; i++)
        {
            FoldPlateau p = existingPlateaus[i];
            float horiz = Scalar.Distance2D(center.X, center.Z, p.Center.X, p.Center.Z);
            if (horiz < p.BoundingRadius + rXZ + plateauGap)
            {
                float dy = MathF.Abs(center.Y - p.Center.Y);
                if (dy < (p.Thickness + halfExtents.Y * 2f) * 0.55f + 120f)
                    return false;
            }
        }

        return true;
    }

    /// <summary>Shortest 3D surface clearance between line segment [a, b] and a vertical cylinder (rXZ, halfY).</summary>
    public static float ClearanceSegmentToVerticalCylinder(Vec3 center, float radiusXZ, float halfY, Vec3 a, Vec3 b)
    {
        Vec3 ab = b - a;
        float best = float.PositiveInfinity;
        float lenSq2D = ab.X * ab.X + ab.Z * ab.Z;
        float tHoriz = lenSq2D > 1e-6f
            ? Scalar.Clamp01(((center.X - a.X) * ab.X + (center.Z - a.Z) * ab.Z) / lenSq2D)
            : 0f;

        Sample(0f);
        Sample(1f);
        Sample(tHoriz);
        if (MathF.Abs(ab.Y) > 1e-4f)
        {
            Sample(Scalar.Clamp01((center.Y + halfY - a.Y) / ab.Y));
            Sample(Scalar.Clamp01((center.Y - halfY - a.Y) / ab.Y));
        }
        for (int i = 1; i < 16; i++) Sample(i / 16f);
        return best;

        void Sample(float t)
        {
            Vec3 p = a + ab * t;
            float dxz = System.Math.Max(0f, Scalar.Distance2D(p.X, p.Z, center.X, center.Z) - radiusXZ);
            float dy = System.Math.Max(0f, MathF.Abs(p.Y - center.Y) - halfY);
            float d = MathF.Sqrt(dxz * dxz + dy * dy);
            if (d < best) best = d;
        }
    }

    private static bool IsClearOfCorridorsAnchorsAndRings(
        Vec3 center,
        float boundRadius,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings)
    {
        if (DistancePointToSegment(center, entryStart, entryEnd) < EntryCorridorClearance + boundRadius)
            return false;

        for (int i = 0; i < anchors.Length; i++)
        {
            FoldAnchorSite a = anchors[i];
            if (Scalar.Distance2D(center.X, center.Z, a.Position.X, a.Position.Z) < a.PadRadius + boundRadius + 180f)
                return false;
            if (DistancePointToSegment(center, a.CorridorStart, a.CorridorEnd) < a.CorridorClearRadius + boundRadius)
                return false;
        }

        for (int i = 0; i < rings.Count; i++)
        {
            FoldRing ring = rings[i];
            if ((center - ring.Center).Length < ring.OuterRadius + boundRadius + 90f)
                return false;
        }

        return true;
    }

    private static bool IsClearOfCorridorsAndAnchors(
        Vec3 center,
        float boundRadius,
        float verticalThickness,
        Vec3 entryStart,
        Vec3 entryEnd,
        FoldAnchorSite[] anchors,
        List<FoldRing> rings,
        List<FoldPlateau> existingPlateaus,
        float plateauGap)
    {
        if (!IsClearOfCorridorsAnchorsAndRings(center, boundRadius, entryStart, entryEnd, anchors, rings))
            return false;

        for (int i = 0; i < existingPlateaus.Count; i++)
        {
            FoldPlateau p = existingPlateaus[i];
            float horiz = Scalar.Distance2D(center.X, center.Z, p.Center.X, p.Center.Z);
            if (horiz < p.BoundingRadius + boundRadius + plateauGap)
            {
                float dy = MathF.Abs(center.Y - p.Center.Y);
                if (dy < (p.Thickness + verticalThickness) * 0.65f + 160f)
                    return false;
            }
        }

        return true;
    }

    /// <summary>Shortest 3D Euclidean distance from point p to line segment [a, b].</summary>
    public static float DistancePointToSegment(Vec3 p, Vec3 a, Vec3 b)
    {
        Vec3 ab = b - a;
        float lenSq = ab.SqrLength;
        if (lenSq <= 1e-6f) return (p - a).Length;
        float t = Scalar.Clamp01(Vec3.Dot(p - a, ab) / lenSq);
        return (p - (a + ab * t)).Length;
    }

    private static Vec3 QuadBezier(Vec3 p0, Vec3 p1, Vec3 p2, float t)
    {
        float u = 1f - t;
        return p0 * (u * u) + p1 * (2f * u * t) + p2 * (t * t);
    }

    private static Vec3 QuadBezierTangent(Vec3 p0, Vec3 p1, Vec3 p2, float t) =>
        (p1 - p0) * (2f * (1f - t)) + (p2 - p1) * (2f * t);

    private static void Shuffle<T>(List<T> list, ref SplitMix64 rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static float Fbm2D(float x, float z, ulong seed, int octaves)
    {
        float total = 0f, amp = 1f, freq = 1f, norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            ulong octSeed = unchecked(seed + (ulong)o * 0x9E3779B97F4A7C15UL);
            total += amp * ValueNoise2D(x * freq + o * 17.3f, z * freq - o * 11.7f, octSeed);
            norm += amp;
            amp *= 0.5f;
            freq *= 2.03f;
        }
        return total / norm;
    }

    private static float ValueNoise2D(float x, float z, ulong seed)
    {
        int x0 = (int)MathF.Floor(x);
        int z0 = (int)MathF.Floor(z);
        float fx = x - x0;
        float fz = z - z0;
        float ux = fx * fx * (3f - 2f * fx);
        float uz = fz * fz * (3f - 2f * fz);

        float v00 = Hash2D(x0, z0, seed);
        float v10 = Hash2D(x0 + 1, z0, seed);
        float v01 = Hash2D(x0, z0 + 1, seed);
        float v11 = Hash2D(x0 + 1, z0 + 1, seed);
        float a = v00 + (v10 - v00) * ux;
        float b = v01 + (v11 - v01) * ux;
        return a + (b - a) * uz;
    }

    private static void Voronoi2D(float x, float z, ulong seed, out float edgeDistance, out float cellHash)
    {
        int cx = (int)MathF.Floor(x);
        int cz = (int)MathF.Floor(z);
        float best1 = float.PositiveInfinity;
        float best2 = float.PositiveInfinity;
        cellHash = 0.5f;

        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                int gx = cx + dx;
                int gz = cz + dz;
                float px = gx + Hash2D(gx, gz, seed);
                float pz = gz + Hash2D(gx, gz, unchecked(seed ^ 0xD1B54A32D192ED03UL));
                float ox = px - x;
                float oz = pz - z;
                float dSq = ox * ox + oz * oz;
                if (dSq < best1)
                {
                    best2 = best1;
                    best1 = dSq;
                    cellHash = Hash2D(gx, gz, unchecked(seed ^ 0x94D049BB133111EBUL));
                }
                else if (dSq < best2)
                {
                    best2 = dSq;
                }
            }
        }
        edgeDistance = MathF.Sqrt(best2) - MathF.Sqrt(best1);
    }

    private static float Hash2D(int x, int z, ulong seed)
    {
        unchecked
        {
            ulong h = seed ^ ((ulong)(uint)x * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)z * 0xBF58476D1CE4E5B9UL);
            h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
            h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
            h ^= h >> 31;
            return (h >> 40) * (1f / 16777216f);
        }
    }
}
