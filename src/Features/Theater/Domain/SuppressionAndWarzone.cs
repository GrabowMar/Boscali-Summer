using System;

namespace BoscaliSummer.Features.Theater.Domain;

internal enum UrbanWarzoneLevel
{
    Off = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

/// <summary>
/// Pure maths for pinning rooftop nests with bombs and gunfire: suppression by blast size and distance, its decay, and how
/// much it speeds breaches and lowers the siege floor.
/// </summary>
internal static class SuppressionMath
{
    public const float PinThreshold = 0.7f;
    public const float DecayPerSecond = 0.08f;
    public const float GraceSeconds = 3f;
    public const float MaxImpulse = 0.6f;

    public static float ReachFromYield(float yield) =>
        30f + 6f * (float)Math.Pow(Math.Max(0f, yield), 1.0 / 3.0);

    public static float StrengthFromYield(float yield) =>
        Math.Clamp((float)Math.Pow(Math.Max(0f, yield), 1.0 / 3.0) / 3f, 0.25f, 1f);

    public static float ReachFromVisualRadius(float radius) =>
        Math.Clamp(25f + 2f * radius, 25f, 150f);

    public static float StrengthFromVisualRadius(float radius) =>
        Math.Clamp(radius / 15f, 0.25f, 1f);

    public static float Impulse(float distance, float reach, float strength)
    {
        if (reach <= 0f || distance >= reach) return 0f;
        float distFactor = Math.Clamp(1f - distance / reach, 0f, 1f);
        return MaxImpulse * distFactor * Math.Clamp(strength, 0f, 1f);
    }

    public static float Add(float suppression, float impulse) =>
        Math.Clamp(suppression + impulse, 0f, 1f);

    public static float Decay(float suppression, float sinceHitSeconds, float dt)
    {
        if (sinceHitSeconds < GraceSeconds || dt <= 0f) return suppression;
        return Math.Max(0f, suppression - DecayPerSecond * dt);
    }

    public static bool IsPinned(float suppression) => suppression >= PinThreshold;

    public static float BreachRate(float suppression) => 1f + Math.Clamp(suppression, 0f, 1f);

    public static float FloorRelief(float averageSuppression) =>
        1f - 0.5f * Math.Clamp(averageSuppression, 0f, 1f);

    public static float DefenseRelief(float averageSuppression) =>
        1f - 0.35f * Math.Clamp(averageSuppression, 0f, 1f);
}
