using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class Sa74BlastShape
{
    public const float MinimumRadius = 75000f, InitialRadius = 2100f;
    public const float MaximumVisualAge = 2400f;
    private const float FirstSeconds = 12f, InitialSpeed = 1650f, OuterSpeed = 850f;
    public static float Radius(float mapWidth, float mapHeight) =>
        Math.Max(MinimumRadius, Math.Max(ValidSpan(mapWidth), ValidSpan(mapHeight)) * .55f);
    public static float FrontRadius(float age, float radius) =>
        Math.Min(radius, InitialRadius + Math.Max(0f, Math.Min(age, FirstSeconds)) * InitialSpeed
            + Math.Max(0f, age - FirstSeconds) * OuterSpeed);
    public static float ArrivalSeconds(float distance)
    {
        float travel = Math.Max(0f, distance - InitialRadius);
        float firstLeg = FirstSeconds * InitialSpeed;
        return Math.Min(travel, firstLeg) / InitialSpeed + Math.Max(0f, travel - firstLeg) / OuterSpeed;
    }

    public static float InitializationYield(float radius) => (float)(Math.Pow(radius / 13f, 1.0 / .3333) / 1000000.0);
    private static float ValidSpan(float span) => float.IsNaN(span) || float.IsInfinity(span) || span < 0f ? 0f : span;
}

internal static class Sa74Burn
{
    public const float StartSeconds = 2f, FullSeconds = 60f, MaxRadius = 28000f;
    public const int Steps = 10;
    private const float MapShare = .35f;

    public static float Reach(float spanX, float spanY)
    {
        if (!Finite(spanX) || !Finite(spanY)) return 0f;
        float span = Math.Max(Math.Abs(spanX), Math.Abs(spanY));
        return span <= 0f ? 0f : Math.Min(MaxRadius, span * MapShare);
    }

    public static float EffectiveRadius(float maxReach, float frontRadius, float groundClearance)
    {
        if (!Finite(maxReach) || !Finite(frontRadius) || !Finite(groundClearance) || maxReach <= 0f || frontRadius <= 0f)
            return 0f;
        float r = Math.Min(maxReach, frontRadius);
        float c = Math.Max(0f, groundClearance);
        return c >= r ? 0f : (float)Math.Sqrt(r * r - c * c);
    }

    public static float Strength(float age)
    {
        if (!Finite(age) || age <= StartSeconds) return 0f;
        float t = Math.Min(1f, (age - StartSeconds) / (FullSeconds - StartSeconds));
        return t * t * (3f - 2f * t);
    }

    public static int Step(float age) => (int)Math.Round(Strength(age) * Steps);

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

internal static class Sa74Firestorm
{
    public const int CandidateSites = 120, ActivePool = 32;
    public const float ActiveRange = 70000f;

    public static float Reach(float spanX, float spanY) => Sa74Burn.Reach(spanX, spanY);

    public static float Scale(float distance, float reach)
    {
        if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 1f;
        float near = Math.Max(0f, 1f - 2f * distance / reach);
        return 1f + 2.4f * near;
    }

    public static float IgnitionDelay(uint seed, float distance, float reach)
    {
        if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 2f;
        float share = Math.Max(0f, Math.Min(1f, distance / reach));
        return 2f + share * 28f + Hash(seed) * 10f;
    }

    public static float Growth(float age, float start) =>
        IsFinite(age) && IsFinite(start) ? SmoothStep(0f, 45f, age - start) : 0f;

    public static float Settle(float age) => IsFinite(age) ? SmoothStep(1200f, 3000f, age) : 0f;

    // Ground embers: hot through the firestorm minutes, a dull residue after ~30 min, fully out by an hour.
    public static float EmberGlow(float age)
    {
        if (!IsFinite(age) || age <= 0f) return 0f;
        float residue = .08f * (1f - SmoothStep(1800f, 3600f, age));
        return SmoothStep(0f, 20f, age) * (residue + (1f - residue) * (1f - SmoothStep(480f, 1800f, age)));
    }

    // Vanilla flame columns only burn through the firestorm proper.
    public static float FlameFade(float age) => IsFinite(age) ? 1f - SmoothStep(300f, 900f, age) : 0f;

    public static float Hash(uint value) => (Deterministic.Avalanche(value) & 0x00ffffffu) / 16777215f;
}

internal static class Sa74Flash
{
    public static float Pulse(float age)
    {
        if (age < 0f) return 0f;
        float prompt = (float)Math.Exp(-age / .06f);
        float thermal = .86f * (.04f + .96f * SmoothStep(.45f, 5.8f, age)) * (float)Math.Exp(-Math.Max(0f, age - 5.8f) / 12f);
        return Math.Max(prompt, thermal);
    }

    // Staged aftermath: red firestorm dusk for minutes, ash fall from ~half a minute, winter full after fifteen minutes.
    public static float Firestorm(float age) => SmoothStep(4f, 30f, age) * (1f - SmoothStep(240f, 720f, age));
    public static float Fallout(float age) => SmoothStep(25f, 150f, age);
    public static float Winter(float age) => SmoothStep(45f, 900f, age);
    public static float Range(float distance)
    {
        float radius = Math.Max(0f, distance) / 32000f;
        return 1f / (1f + radius * radius);
    }
    public static float Facing(float dot)
    {
        float facing = Math.Max(0f, Math.Min(1f, (dot + .05f) / 1.05f));
        return .12f + .88f * facing * facing;
    }
    public static float GlareGain(float age) => age < .45f ? 18f :
        10f * (float)Math.Exp(-Math.Max(0f, age - 5.8f) / 4f);
}

internal static class Sa74MushroomShape
{
    public const float GrowthTau = 110f;

    public const float StemSettleStart = 18f, StemSettleEnd = 95f;

    public const float FireballMorphStart = 18f, FireballMorphEnd = 60f;

    public const float FastPoseSeconds = 30f, ThrottledPoseInterval = .05f;

    public static float Growth(float age) => 1f - (float)Math.Exp(-Math.Max(0f, age) / GrowthTau);
    public static float StemFactor(float age) => .50f + .50f * SmoothStep(StemSettleStart, StemSettleEnd, age);

    public static float TorusMorph(float age) => SmoothStep(FireballMorphStart, FireballMorphEnd, age);
    public static float PoseInterval(float age) => age < FastPoseSeconds ? 0f : ThrottledPoseInterval;
}
