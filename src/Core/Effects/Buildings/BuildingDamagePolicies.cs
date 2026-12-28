using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// Pure rules for how a building wears down under hits: breach size, blast damage by distance, damage stage from smoking to
/// critical, scar size, collapse times and ruin ages.
/// </summary>
internal static class HitEscalation
{
    internal const float DebounceSeconds = 0.25f;
    internal const float MinBlastPower = 0.5f;
    internal const float MinBreachSize = 3f;
    internal const float MaxBreachSize = 14f;
    internal const float GroundScarGrowth = 1.3f;
    internal const float MinGroundScar = 6f;
    internal const float MaxGroundScar = 60f;
    internal const float MinTreeRowAsh = 30f;
    internal const float MaxTreeRowAsh = 120f;

    internal const float SmokingWear = 1.5f, BurningWear = 4f, CriticalWear = 7f;
    internal const float GunWearPerRound = 0.02f, GunWearCap = 2f;
    internal const float NearMetres = 800f, MidMetres = 2500f, FarMetres = 8000f;
    internal const float HotRuinSeconds = 120f, WarmRuinSeconds = 600f, ColdRuinSeconds = 1200f, ReplayRuinAge = 600f;

    internal static bool ShouldCount(float lastHitAt, float now) =>
        now - lastHitAt >= DebounceSeconds;

    internal static float BreachSize(float blastPower)
    {
        float size = MinBreachSize + System.Math.Max(0f, blastPower) * 1.2f;
        return Scalar.Clamp(size, MinBreachSize, MaxBreachSize);
    }

    internal static float GroundScarDiameter(float footprintX, float footprintZ) =>
        Scalar.Clamp(System.Math.Max(footprintX, footprintZ) * GroundScarGrowth, MinGroundScar, MaxGroundScar);

    internal static float TreeRowAshDiameter(float footprintX, float footprintZ) =>
        Scalar.Clamp(System.Math.Max(footprintX, footprintZ) * 0.9f, MinTreeRowAsh, MaxTreeRowAsh);

    internal static int Tier(float distance) =>
        distance < NearMetres ? 0 : distance < MidMetres ? 1 : distance < FarMetres ? 2 : 3;

    internal static float TierCount(int tier) => tier <= 0 ? 1f : tier == 1 ? 0.6f : tier == 2 ? 0.3f : 0f;

    internal static float TierSize(int tier) => tier <= 0 ? 1f : tier == 1 ? 1.6f : tier == 2 ? 2.5f : 0f;

    internal static float ShockDamage(float blastEffectScale, float blastPower) =>
        System.Math.Max(0f, blastPower) * (float)System.Math.Cbrt(Scalar.Clamp(blastEffectScale / 25000f, 0f, 1f));

    internal static float BlastRadius(float yield) => System.Math.Min(20f * (float)System.Math.Cbrt(System.Math.Max(0f, yield)), 150f);

    internal static float BlastDamage(float yield, float distance)
    {
        float power = (float)System.Math.Cbrt(System.Math.Max(0f, yield));
        return power <= 0f ? 0f : power / System.Math.Max(System.Math.Max(0f, distance) / power, 1f);
    }

    internal static float GunWear(int rounds, float soFar) =>
        Scalar.Clamp(rounds * GunWearPerRound, 0f, System.Math.Max(0f, GunWearCap - soFar));

    internal static int Stage(float wear) =>
        wear >= CriticalWear ? 4 : wear >= BurningWear ? 3 : wear >= SmokingWear ? 2 : wear > 0f ? 1 : 0;

    internal static float RuinPuffsPerTick(float age) =>
        age < HotRuinSeconds ? 2f : age < WarmRuinSeconds ? 1f : age < ColdRuinSeconds ? 0.5f : 0f;

    internal static float DecalDrawDistance(float size) => Scalar.Clamp(size * 300f, 300f, 4000f);

    internal static float CollapseHold(float height) => Scalar.Clamp(0.3f + 0.01f * height, 0.35f, 0.8f);

    internal static float CollapseFall(float height) => Scalar.Clamp(1.6f + 0.035f * height, 1.8f, 4.5f);

    internal static float CollapseDelayJitter(uint seed) => Deterministic.UnitFloat(seed ^ 0x4a2f91c3u) * 0.32f;

    internal static float SoundDelay(float distance) => System.Math.Max(0f, distance) / 343f;

    internal static float RuinEmberIntensity(float age, float nightLevel)
    {
        if (age < 0f || age >= 360f) return 0f;
        float heat = age < HotRuinSeconds
            ? Scalar.Lerp(1f, 0.65f, age / HotRuinSeconds)
            : 0.65f * (1f - Scalar.SmoothStep(HotRuinSeconds, 360f, age));
        return heat * (1f + Scalar.Clamp01(nightLevel) * 1.15f);
    }

    internal static float SkylineSmokeScore(float age, float width, float distance, float maxRadius)
    {
        if (age < 0f || age >= ColdRuinSeconds || maxRadius <= 0f || distance >= maxRadius) return 0f;
        float freshness = age < HotRuinSeconds ? 1.5f : age < WarmRuinSeconds ? 0.9f : 0.35f;
        float distFactor = 1f - Scalar.Clamp01(distance / maxRadius);
        float sizeFactor = Scalar.Clamp(width / 24f, 0.55f, 1.85f);
        return freshness * (0.25f + 0.75f * distFactor * distFactor) * sizeFactor;
    }
}

internal enum CollapseArchetype : byte
{
    Pancake = 0,
    ToppleShear = 1,
    RoofCaveIn = 2
}

internal struct CollapsePose
{
    internal float ProgressU;
    internal float Sink;
    internal float SquashY;
    internal float TiltDeg;
    internal float LateralShift;
    internal float ShakeAmp;
    internal float RoofY;
}

/// <summary>
/// Pure maths of a falling building: picks pancake, topple or roof cave-in from height and width, then gives sink, squash,
/// tilt and shake for any moment of the fall.
/// </summary>
internal static class CollapseKinematics
{
    internal static CollapseArchetype Classify(float height, float width)
    {
        float h = System.Math.Max(1f, height);
        float w = System.Math.Max(1f, width);
        if (h >= 16f && h >= w * 1.25f) return CollapseArchetype.ToppleShear;
        if (h < 11f && w >= 18f) return CollapseArchetype.RoofCaveIn;
        return CollapseArchetype.Pancake;
    }

    internal static float MaxLeanDegrees(CollapseArchetype archetype, float height, float width, uint seed)
    {
        float u = Deterministic.UnitFloat(seed ^ 0x71b3e921u);
        switch (archetype)
        {
            case CollapseArchetype.ToppleShear:
            {
                float slender = Scalar.Clamp((height / System.Math.Max(1f, width) - 1.2f) * 0.5f, 0f, 1f);
                return Scalar.Lerp(22f, 36f, slender) + u * 4f;
            }
            case CollapseArchetype.RoofCaveIn:
                return Scalar.Lerp(3f, 8f, u);
            default:
                return Scalar.Clamp(6f + 0.14f * height, 6f, 14f) + u * 2.5f;
        }
    }

    internal static int FloorPulseCount(CollapseArchetype archetype, float height)
    {
        if (archetype == CollapseArchetype.RoofCaveIn) return 2;
        if (archetype == CollapseArchetype.ToppleShear)
            return (int)Scalar.Clamp((float)System.Math.Round(height / 14f), 2f, 4f);
        return (int)Scalar.Clamp((float)System.Math.Round(height / 8f), 2f, 5f);
    }

    internal static float FloorPulseProgress(int pulseIndex, int pulseCount)
    {
        if (pulseCount <= 1) return 0.5f;
        float t = Scalar.Clamp01((float)pulseIndex / (pulseCount - 1));
        return Scalar.Lerp(0.14f, 0.86f, t);
    }

    internal static CollapsePose Evaluate(
        CollapseArchetype archetype, float height, float width,
        float elapsed, float hold, float fall, float leanMaxDeg)
    {
        float h = System.Math.Max(3f, height);
        float w = System.Math.Max(3f, width);
        float safeHold = System.Math.Max(0.05f, hold);
        float safeFall = System.Math.Max(0.25f, fall);

        if (elapsed < safeHold)
        {
            float holdT = Scalar.Clamp01(elapsed / safeHold);
            float baseAmp = Scalar.Clamp(h * 0.015f, 0.14f, 0.42f);
            return new CollapsePose
            {
                ProgressU = 0f,
                Sink = 0f,
                SquashY = 1f,
                TiltDeg = 0f,
                LateralShift = 0f,
                ShakeAmp = baseAmp * (1f - 0.55f * holdT),
                RoofY = h
            };
        }

        float u = Scalar.Clamp01((elapsed - safeHold) / safeFall);
        float sink, squashY, tiltDeg, lateralShift, shakeAmp;

        switch (archetype)
        {
            case CollapseArchetype.ToppleShear:
            {
                float uTilt = (float)System.Math.Pow(u, 1.85);
                float uDrop = (float)System.Math.Pow(u, 2.15);
                sink = 0.92f * h * uDrop;
                squashY = 1f - 0.28f * u;
                tiltDeg = leanMaxDeg * uTilt;
                lateralShift = h * 0.22f * uDrop;
                shakeAmp = (1f - u) * 0.12f;
                break;
            }
            case CollapseArchetype.RoofCaveIn:
            {
                float uDrop = (float)System.Math.Pow(u, 1.75);
                sink = 0.88f * h * uDrop;
                squashY = 1f - 0.65f * Scalar.SmoothStep(0f, 0.85f, u);
                tiltDeg = leanMaxDeg * u;
                lateralShift = 0f;
                shakeAmp = (1f - u) * 0.14f;
                break;
            }
            default:
            {
                int pulses = FloorPulseCount(CollapseArchetype.Pancake, h);
                float ripple = 0.022f * (float)System.Math.Sin(u * pulses * System.Math.PI * 2.0) * (1f - u);
                float dropCurve = Scalar.Clamp01(u * u + ripple);
                sink = 0.92f * h * dropCurve;
                squashY = 1f - 0.56f * u;
                tiltDeg = leanMaxDeg * u * u;
                lateralShift = w * 0.04f * u * u;
                shakeAmp = (1f - u) * 0.16f;
                break;
            }
        }

        float roofY = System.Math.Max(0f, h * squashY - sink);
        return new CollapsePose
        {
            ProgressU = u,
            Sink = sink,
            SquashY = squashY,
            TiltDeg = tiltDeg,
            LateralShift = lateralShift,
            ShakeAmp = shakeAmp,
            RoofY = roofY
        };
    }
}

internal static class SecondaryBlastPolicy
{
    internal static bool ShouldTrigger(float height, float width, int stage, uint seed, out float delaySeconds, out float scale)
    {
        float chance = 0.22f;
        if (stage >= 3) chance += 0.34f;
        if (height >= 20f) chance += 0.16f;
        if (width >= 24f) chance += 0.12f;
        chance = Scalar.Clamp(chance, 0.15f, 0.78f);

        float roll = Deterministic.UnitFloat(seed ^ 0x2c1b3c6du);
        if (roll >= chance)
        {
            delaySeconds = 0f;
            scale = 0f;
            return false;
        }

        float uDelay = Deterministic.UnitFloat(seed ^ 0x61a9e3b5u);
        delaySeconds = Scalar.Lerp(0.45f, 1.85f, uDelay);
        float footprint = System.Math.Max(height, width);
        scale = Scalar.Clamp(0.65f + footprint * 0.028f, 0.75f, 1.85f);
        return true;
    }
}

internal enum RuinSmokeKind : byte
{
    OilyBlack = 0,
    CharredGrey = 1,
    SmolderingAsh = 2
}

/// <summary>
/// Caps for building damage effects per graphics quality: decals, rubble, glows, lights, smoke columns and particles, plus
/// smoke colour by ruin age and particle throttling.
/// </summary>
internal readonly struct BuildingFxBudget
{
    internal readonly int CollapseSlots;
    internal readonly int WallDecals;
    internal readonly int GroundDecals;
    internal readonly int GunDecals;
    internal readonly int RubblePieces;
    internal readonly int Debris3D;
    internal readonly int GlowQuads;
    internal readonly int PointLights;
    internal readonly int SkylineColumns;
    internal readonly int SmokeBudget;
    internal readonly int MaxLiveParticles;
    internal readonly int FlameEmittersPerTick;
    internal readonly float RubbleCullMetres;
    internal readonly float GlowCullMetres;

    internal BuildingFxBudget(
        int collapseSlots, int wallDecals, int groundDecals, int gunDecals,
        int rubblePieces, int debris3D, int glowQuads, int pointLights,
        int skylineColumns, int smokeBudget, int maxLiveParticles, int flameEmittersPerTick,
        float rubbleCullMetres, float glowCullMetres)
    {
        CollapseSlots = collapseSlots;
        WallDecals = wallDecals;
        GroundDecals = groundDecals;
        GunDecals = gunDecals;
        RubblePieces = rubblePieces;
        Debris3D = debris3D;
        GlowQuads = glowQuads;
        PointLights = pointLights;
        SkylineColumns = skylineColumns;
        SmokeBudget = smokeBudget;
        MaxLiveParticles = maxLiveParticles;
        FlameEmittersPerTick = flameEmittersPerTick;
        RubbleCullMetres = rubbleCullMetres;
        GlowCullMetres = glowCullMetres;
    }

    internal static BuildingFxBudget For(float qualityScale)
    {
        if (qualityScale <= 0.6f)
            return new BuildingFxBudget(3, 32, 20, 12, 100, 28, 36, 0, 4, 16, 220, 4, 1100f, 1800f);
        if (qualityScale <= 0.85f)
            return new BuildingFxBudget(6, 56, 36, 20, 220, 64, 68, 2, 7, 28, 420, 8, 1600f, 2600f);
        return new BuildingFxBudget(8, 84, 52, 28, 380, 120, 96, 3, 10, 44, 640, 12, 2100f, 3200f);
    }

    internal static float SkylineSpacingMetres(int activeRuins)
    {
        if (activeRuins <= 24) return 45f;
        float t = Scalar.Clamp01((activeRuins - 24f) / 96f);
        return Scalar.Lerp(45f, 92f, t);
    }

    internal static float RuinDedupeSq(int activeRuins)
    {
        if (activeRuins < 48) return 64f;
        if (activeRuins < 120) return 225f;
        if (activeRuins < 180) return 400f;
        return 625f;
    }

    internal static RuinSmokeKind SmokeKindFor(float age, float height, uint seed)
    {
        if (age >= HitEscalation.WarmRuinSeconds) return RuinSmokeKind.SmolderingAsh;
        float u = Deterministic.UnitFloat(seed ^ 0x51a3f29du);
        if (age < HitEscalation.HotRuinSeconds)
        {
            float blackBias = height >= 20f ? 0.68f : 0.52f;
            if (u < blackBias) return RuinSmokeKind.OilyBlack;
            return u < 0.88f ? RuinSmokeKind.CharredGrey : RuinSmokeKind.SmolderingAsh;
        }
        return u < 0.35f ? RuinSmokeKind.CharredGrey : RuinSmokeKind.SmolderingAsh;
    }

    internal static float ParticleLoadScale(int liveParticles, int maxLiveParticles)
    {
        if (maxLiveParticles <= 0) return 0f;
        float ratio = (float)liveParticles / maxLiveParticles;
        if (ratio <= 0.65f) return 1f;
        if (ratio >= 1.0f) return 0f;
        return 1f - Scalar.SmoothStep(0.65f, 1.0f, ratio);
    }
}

internal enum RubbleKind : byte
{
    Mound = 0,
    Slab = 1,
    Girder = 2
}

internal struct RubbleSpec
{
    internal RubbleKind Kind;
    internal float OffsetX, OffsetY, OffsetZ;
    internal float ScaleX, ScaleY, ScaleZ;
    internal float YawDeg, PitchDeg, RollDeg;
    internal float Shade;
}

/// <summary>
/// Pure layout of the rubble pile a building leaves: how many mounds, slabs and girders, and the seeded place, size and
/// tilt of each piece within the footprint.
/// </summary>
internal static class RubbleLayoutPolicy
{
    internal static int PieceCount(float halfX, float halfZ, float height)
    {
        float span = System.Math.Max(halfX, halfZ) * 2f;
        int count = 4 + (int)(span / 10f) + (height >= 24f ? 2 : height >= 14f ? 1 : 0);
        return (int)Scalar.Clamp(count, 4f, 10f);
    }

    internal static RubbleSpec BuildPiece(int index, int total, float halfX, float halfZ, float height, uint seed)
    {
        float hx = Scalar.Clamp(halfX, 3f, 32f);
        float hz = Scalar.Clamp(halfZ, 3f, 32f);
        float h = Scalar.Clamp(height, 4f, 90f);
        uint s = Deterministic.Avalanche(seed ^ (uint)(index + 1) * 0x9e3779b9u);
        float u0 = Deterministic.UnitFloat(s);
        float u1 = Deterministic.UnitFloat(Deterministic.Avalanche(s ^ 0x85ebca6bu));
        float u2 = Deterministic.UnitFloat(Deterministic.Avalanche(s ^ 0xc2b2ae35u));
        float u3 = Deterministic.UnitFloat(Deterministic.Avalanche(s ^ 0x27d4eb2fu));

        int mounds = (hx + hz) >= 24f && total >= 6 ? 2 : 1;
        int girders = total >= 7 ? 2 : 1;

        if (index < mounds)
        {
            float spread = mounds == 1 ? 0.14f : 0.34f;
            float angle = (index * 3.14159f) + u0 * 1.4f;
            float ox = (float)System.Math.Cos(angle) * hx * spread;
            float oz = (float)System.Math.Sin(angle) * hz * spread;
            float moundH = Scalar.Clamp(1.6f + h * 0.085f, 1.8f, 5.2f) * Scalar.Lerp(0.85f, 1.15f, u1);
            float sx = hx * Scalar.Lerp(1.15f, 1.55f, u2) * (mounds == 2 ? 0.78f : 1f);
            float sz = hz * Scalar.Lerp(1.15f, 1.55f, u3) * (mounds == 2 ? 0.78f : 1f);
            return new RubbleSpec
            {
                Kind = RubbleKind.Mound,
                OffsetX = ox,
                OffsetY = -0.55f,
                OffsetZ = oz,
                ScaleX = Scalar.Clamp(sx, 3.5f, 28f),
                ScaleY = moundH,
                ScaleZ = Scalar.Clamp(sz, 3.5f, 28f),
                YawDeg = u0 * 360f,
                PitchDeg = (u1 - 0.5f) * 8f,
                RollDeg = (u2 - 0.5f) * 8f,
                Shade = Scalar.Lerp(0.24f, 0.42f, u3)
            };
        }

        if (index >= total - girders)
        {
            float angle = u0 * 6.283185f;
            float rad = Scalar.Lerp(0.14f, 0.48f, u1);
            float beamLen = Scalar.Clamp(3.2f + h * 0.12f, 3.5f, 9.5f) * Scalar.Lerp(0.75f, 1.2f, u2);
            return new RubbleSpec
            {
                Kind = RubbleKind.Girder,
                OffsetX = (float)System.Math.Cos(angle) * hx * rad,
                OffsetY = Scalar.Lerp(0.05f, 0.85f, u3),
                OffsetZ = (float)System.Math.Sin(angle) * hz * rad,
                ScaleX = Scalar.Lerp(0.28f, 0.52f, u2),
                ScaleY = beamLen,
                ScaleZ = Scalar.Lerp(0.28f, 0.52f, u1),
                YawDeg = u0 * 360f,
                PitchDeg = Scalar.Lerp(24f, 68f, u1),
                RollDeg = (u3 - 0.5f) * 40f,
                Shade = Scalar.Lerp(0.12f, 0.24f, u2)
            };
        }

        int slabIndex = index - mounds;
        int slabTotal = System.Math.Max(1, total - mounds - girders);
        float slabAngle = ((slabIndex + u0 * 0.55f) / slabTotal) * 6.283185f;
        float dist = Scalar.Lerp(0.32f, 0.88f, u1);
        float slabW = Scalar.Clamp(hx * 0.48f, 2.2f, 8.5f) * Scalar.Lerp(0.7f, 1.25f, u2);
        float slabD = Scalar.Clamp(hz * 0.42f, 1.8f, 7.5f) * Scalar.Lerp(0.7f, 1.2f, u3);
        float slabT = Scalar.Clamp(0.6f + h * 0.025f, 0.7f, 2.4f);
        float groundLift = Scalar.Lerp(0.55f, -0.35f, Scalar.Clamp01((dist - 0.32f) / 0.56f));
        return new RubbleSpec
        {
            Kind = RubbleKind.Slab,
            OffsetX = (float)System.Math.Cos(slabAngle) * hx * dist,
            OffsetY = groundLift + Scalar.Lerp(-0.15f, 0.25f, u2),
            OffsetZ = (float)System.Math.Sin(slabAngle) * hz * dist,
            ScaleX = slabW,
            ScaleY = slabT,
            ScaleZ = slabD,
            YawDeg = slabAngle * Scalar.Rad2Deg + (u0 - 0.5f) * 60f,
            PitchDeg = Scalar.Lerp(14f, 48f, u1) * (u3 < 0.5f ? 1f : -1f),
            RollDeg = (u2 - 0.5f) * 32f,
            Shade = Scalar.Lerp(0.30f, 0.58f, u0)
        };
    }
}

internal static class ImpactScorchPolicy
{
    internal const float MinimumSize = 5f;
    internal const float MaximumSize = 22f;

    internal static float DecalSize(float blastYield)
    {
        float size = MinimumSize + System.Math.Max(0f, blastYield) * 0.85f;
        return Scalar.Clamp(size, MinimumSize, MaximumSize);
    }

    internal static int DecalCount(float blastYield) => blastYield >= 6f ? 3 : blastYield >= 0.75f ? 2 : 1;

    internal static float TangentJitter(uint seed) => UnitSigned(seed);

    internal static float BitangentJitter(uint seed) => UnitSigned(seed ^ 0x9e3779b9u);

    internal static float RollDegrees(uint seed) =>
        Deterministic.UnitFloat(seed ^ 0x85ebca6bu) * 360f;

    internal static float JitterOffset(float size, float unitSigned) => unitSigned * size * 0.25f;

    private static float UnitSigned(uint hash) => Deterministic.UnitFloat(hash) * 2f - 1f;
}
