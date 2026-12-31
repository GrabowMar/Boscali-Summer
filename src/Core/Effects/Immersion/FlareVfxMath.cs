using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Pure visual and budgeting math for pooled countermeasures flares: incandescent core flicker,
/// ignition/burnout envelope, distance angular-size floor, combustion-backlit smoke ramp,
/// magnesium spark fleck pacing, and dynamic point-light priority scoring.
/// </summary>
internal static class FlareVfxMath
{
    internal const float IgnitionDurationS = 0.08f;
    internal const float BurnoutTailS = 0.38f;
    internal const float MinAngularCoreRad = 0.0018f;
    internal const float MaxCoreMeters = 2.0f;

    internal static float IncandescentFlicker(float ageS, float seed)
    {
        float t = FiniteNonNegative(ageS);
        float s = Finite(seed);
        float fast = (float)System.Math.Sin(t * 47.0 + s * 13.1);
        float mid = (float)System.Math.Sin(t * 19.3 + s * 29.7);
        float slow = (float)System.Math.Cos(t * 7.9 + s * 5.3);
        return Scalar.Clamp(0.96f + 0.13f * fast + 0.09f * mid + 0.05f * slow, 0.72f, 1.28f);
    }

    internal static float BurnEnvelope(float ageS, float remainingBurnS)
    {
        float age = FiniteNonNegative(ageS);
        float rem = Finite(remainingBurnS);
        if (rem <= 0f) return 0f;

        // Crisp initial pyrotechnic pop during the first ~80 ms without blowing out HDR near the dispenser.
        float ignition = age < IgnitionDurationS
            ? 1f + 0.18f * (1f - Scalar.Smooth01(age / IgnitionDurationS))
            : 1f;

        if (rem >= BurnoutTailS) return ignition;

        float tailT = Scalar.Clamp01(rem / BurnoutTailS);
        float sputter = 0.65f + 0.35f * (float)System.Math.Sin(rem * 58.0);
        return ignition * Scalar.Smooth01(tailT) * Scalar.Clamp(sputter, 0.35f, 1f);
    }

    /// <summary>
    /// Smoothly ramps halo and dynamic point-light strength from 0.25 to 1.0 as a newly ejected flare clears
    /// the dispenser behind the aircraft tail, preventing multi-flare bloom blowout over the rear fuselage.
    /// </summary>
    internal static float DispenserClearance(float ageS, float rampSeconds)
    {
        float age = FiniteNonNegative(ageS);
        float ramp = FiniteNonNegative(rampSeconds);
        if (ramp <= 0.001f) return 1f;
        return 0.25f + 0.75f * Scalar.Smooth01(age / ramp);
    }

    internal static float CoreRadius(float distanceM, float baseRadiusM, float tierScale)
    {
        float d = FiniteNonNegative(distanceM);
        float b = Scalar.Clamp(Finite(baseRadiusM), 0.15f, 1.2f);
        float scale = Scalar.Clamp(Finite(tierScale), 0.5f, 1.6f);
        // Angular size floor keeps distant flares crisp, readable star-like points without bloating close-up.
        float angularFloor = d * MinAngularCoreRad;
        float radius = System.Math.Max(b * scale, angularFloor);
        return Scalar.Clamp(radius, 0.15f, MaxCoreMeters * scale);
    }

    internal static float HaloRadius(float coreRadiusM, float tierScale)
    {
        float core = FiniteNonNegative(coreRadiusM);
        float scale = Scalar.Clamp(Finite(tierScale), 0.5f, 1.6f);
        return Scalar.Clamp(core * (2.05f + 0.25f * scale), 0.5f, 5.5f);
    }

    internal static void CoreColor(float envelope, float flicker, bool hasTint, float tintR, float tintG, float tintB,
        out float r, out float g, out float b, out float a)
    {
        float intensity = Scalar.Clamp(envelope * flicker, 0f, 1.35f);
        if (hasTint)
        {
            // Keep SpecialFlare vivid tint while preserving a hot incandescent white center.
            float tr = Scalar.Clamp01(Finite(tintR));
            float tg = Scalar.Clamp01(Finite(tintG));
            float tb = Scalar.Clamp01(Finite(tintB));
            r = (0.45f + 0.55f * tr) * (1.10f + 0.35f * intensity);
            g = (0.45f + 0.55f * tg) * (1.10f + 0.35f * intensity);
            b = (0.45f + 0.55f * tb) * (1.10f + 0.35f * intensity);
            a = Scalar.Clamp01(intensity);
            return;
        }
        // Standard MTV magnesium flare: crisp warm-white pinpoint core with golden-amber corona.
        r = 1.45f * intensity;
        g = 1.22f * intensity;
        b = 0.84f * intensity;
        a = Scalar.Clamp01(intensity);
    }

    /// <summary>
    /// Computes the initial puff color of flare smoke: warm amber-gold backlight right behind the burning head,
    /// cooling into clean sunlit white-grey magnesium oxide smoke.
    /// </summary>
    internal static void SmokeColor(float ambientLight01, float thermalGlow01, bool hasTint, float tintR, float tintG, float tintB,
        out float r, out float g, out float b, out float a)
    {
        float amb = Scalar.Clamp(Finite(ambientLight01), 0.14f, 1f);
        float glow = Scalar.Clamp01(Finite(thermalGlow01));

        float baseR = 0.90f * amb + 0.08f;
        float baseG = 0.89f * amb + 0.07f;
        float baseB = 0.86f * amb + 0.06f;

        if (hasTint)
        {
            float tr = Scalar.Clamp01(Finite(tintR));
            float tg = Scalar.Clamp01(Finite(tintG));
            float tb = Scalar.Clamp01(Finite(tintB));
            r = baseR * 0.40f + tr * (0.60f * amb + 0.35f * glow);
            g = baseG * 0.40f + tg * (0.60f * amb + 0.35f * glow);
            b = baseB * 0.40f + tb * (0.60f * amb + 0.35f * glow);
        }
        else
        {
            // Thermal combustion scatter warms fresh puffs near the flare head, even at night.
            r = Scalar.Clamp(baseR + 0.52f * glow, 0f, 1.35f);
            g = Scalar.Clamp(baseG + 0.31f * glow, 0f, 1.15f);
            b = Scalar.Clamp(baseB + 0.10f * glow, 0f, 1.0f);
        }
        a = Scalar.Clamp(0.46f + 0.24f * glow, 0.25f, 0.78f);
    }

    internal static int SparkEmitCount(float sparkScale, float speedMps, float dt, float carry, out float nextCarry)
    {
        float scale = FiniteNonNegative(sparkScale);
        float delta = FiniteNonNegative(dt);
        if (scale <= 0.01f || delta <= 0f)
        {
            nextCarry = 0f;
            return 0;
        }
        float speedFactor = 0.65f + 0.65f * Scalar.Clamp01(FiniteNonNegative(speedMps) / 140f);
        float rateHz = 32f * scale * speedFactor;
        float total = FiniteNonNegative(carry) + rateHz * delta;
        int count = (int)total;
        if (count > 8) count = 8;
        nextCarry = total - (int)total;
        return count;
    }

    internal static int SmokeEmitCount(float speedMps, float distLod, float particleScale, float dt, float carry, out float nextCarry)
    {
        float delta = FiniteNonNegative(dt);
        float lod = Scalar.Clamp01(Finite(distLod));
        float pScale = Scalar.Clamp(Finite(particleScale), 0.35f, 1.25f);
        if (delta <= 0f || lod <= 0.02f)
        {
            nextCarry = 0f;
            return 0;
        }
        // Continuous cohesive ribbon without bead gaps at jet airspeeds, thinned gracefully with distance.
        float speed = Scalar.Clamp(FiniteNonNegative(speedMps), 15f, 340f);
        float rateHz = Scalar.Clamp(14f + speed * 0.24f, 16f, 68f) * lod * pScale;
        float total = FiniteNonNegative(carry) + rateHz * delta;
        int count = (int)total;
        if (count > 6) count = 6;
        nextCarry = total - (int)total;
        return count;
    }

    internal static float LightPriorityScore(float distSq, float remainingBurnS, bool inFront, float maxRangeM)
    {
        float range = FiniteNonNegative(maxRangeM);
        if (range <= 0f || remainingBurnS <= 0.02f) return 0f;
        float d2 = FiniteNonNegative(distSq);
        float rangeSq = range * range;
        if (d2 >= rangeSq) return 0f;
        float proximity = 1f - (float)System.Math.Sqrt(d2) / range;
        float frontWeight = inFront ? 1.5f : 0.45f;
        float burnWeight = Scalar.Clamp01(remainingBurnS / 0.5f);
        return proximity * proximity * frontWeight * burnWeight;
    }

    private static float Finite(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    private static float FiniteNonNegative(float v) => float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? 0f : v;
}
