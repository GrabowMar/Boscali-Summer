using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Pure visual physics math for vanilla jet nozzles and afterburners: dry-thrust liner thermal glow,
/// Mach shock-diamond plume sizing with altitude expansion, ignition-burst pop, subtle flicker,
/// and harmonized vanilla pink-ring attenuation.
/// </summary>
internal static class EngineVfxMath
{
    internal const float MinNozzleRadiusM = 0.24f;
    internal const float MaxNozzleRadiusM = 0.85f;
    internal const float SeaLevelDensityKgM3 = 1.225f;

    internal static float EstimateNozzleRadius(float maxThrustNewtons, float measuredExtentM)
    {
        float extent = FiniteNonNegative(measuredExtentM);
        if (extent >= MinNozzleRadiusM && extent <= MaxNozzleRadiusM)
            return extent;
        float thrustKn = FiniteNonNegative(maxThrustNewtons) * 0.001f;
        if (thrustKn <= 1f) return 0.40f;
        // ~45 kN -> 0.34 m (Compass), ~110 kN -> 0.46 m (Revoker/Ifrit), ~190 kN -> 0.58 m (Darkreach).
        float est = 0.23f + 0.025f * (float)System.Math.Sqrt(thrustKn);
        return Scalar.Clamp(est, MinNozzleRadiusM, MaxNozzleRadiusM);
    }

    /// <summary>
    /// Normalized inner turbine/flameholder thermal glow in [0, 1]: subtle cherry-amber glow at high dry
    /// military power, rising to blazing white-amber under full afterburner.
    /// </summary>
    internal static float NozzleGlowLevel(float rpmRatio, float thrustRatio, float afterburnerAmount)
    {
        float rpm = Scalar.Clamp01(Finite(rpmRatio));
        float thrust = Scalar.Clamp01(Finite(thrustRatio));
        float ab = Scalar.Clamp01(Finite(afterburnerAmount));

        float dry = Scalar.SmoothStep(0.58f, 0.98f, rpm) * Scalar.SmoothStep(0.35f, 0.95f, thrust) * 0.48f;
        float wet = 0.42f + 0.58f * ab;
        return Scalar.Clamp01(ab > 0.02f ? System.Math.Max(dry, wet * Scalar.SmoothStep(0f, 0.18f, ab)) : dry);
    }

    internal static void NozzleGlowColor(float glowLevel, float afterburnerAmount, out float r, out float g, out float b)
    {
        float lvl = Scalar.Clamp01(Finite(glowLevel));
        float ab = Scalar.Clamp01(Finite(afterburnerAmount));
        // Dry mil: deep furnace orange; full AB: restrained amber-white core so URP bloom never blows out the tail.
        float boost = Scalar.Clamp(0.55f + 0.72f * lvl + 0.18f * ab, 0.55f, 1.38f);
        r = (0.95f + 0.05f * ab) * boost;
        g = (0.28f + 0.42f * lvl + 0.16f * ab) * boost;
        b = (0.04f + 0.14f * lvl + 0.34f * ab * ab) * boost;
    }

    internal static float IgnitionBurstStep(float prevAb, float currAb, float prevBurst, float dt)
    {
        float delta = FiniteNonNegative(dt);
        float pAb = Scalar.Clamp01(Finite(prevAb));
        float cAb = Scalar.Clamp01(Finite(currAb));
        float burst = Scalar.Clamp01(Finite(prevBurst));
        if (delta > 0f)
            burst *= (float)System.Math.Exp(-delta / 0.20f);
        float rise = cAb - pAb;
        if (pAb < 0.15f && cAb > 0.12f && rise > 0.01f)
            burst = Scalar.Clamp01(burst + rise * 3.8f);
        return burst;
    }

    internal static float PlumeFlicker(float timeS, float seed)
    {
        float t = Finite(timeS);
        float s = Finite(seed);
        float f1 = (float)System.Math.Sin(t * 53.0 + s * 11.7);
        float f2 = (float)System.Math.Cos(t * 29.0 + s * 23.3);
        return 0.96f + 0.055f * f1 + 0.035f * f2;
    }

    /// <summary>
    /// Computes crisp Mach-diamond core &amp; outer shear-envelope geometry along local -Z.
    /// Thin high-altitude air lets the supersonic exhaust plume expand radially and axially.
    /// </summary>
    internal static void PlumeDimensions(
        float afterburnerAmount,
        float nozzleRadiusM,
        float airDensityRatio,
        float ignitionBurst,
        float flicker,
        out float coreRadius,
        out float coreLength,
        out float outerRadius,
        out float outerLength)
    {
        float ab = Scalar.Clamp01(Finite(afterburnerAmount));
        float r = Scalar.Clamp(Finite(nozzleRadiusM), MinNozzleRadiusM, MaxNozzleRadiusM);
        float rho = Scalar.Clamp(Finite(airDensityRatio), 0.18f, 1.15f);
        float burst = Scalar.Clamp01(Finite(ignitionBurst));
        float flk = Scalar.Clamp(Finite(flicker), 0.85f, 1.15f);

        // Underexpanded supersonic jet swells gently at high altitude (low ambient pressure).
        float altExpandRad = 1f + 0.28f * (1f - Scalar.Clamp01(rho));
        float altExpandLen = 1f + 0.16f * (1f - Scalar.Clamp01(rho));
        float abCurve = Scalar.SmoothStep(0.02f, 1f, ab);

        coreRadius = r * (0.56f + 0.14f * abCurve + 0.08f * burst) * altExpandRad;
        coreLength = r * (2.2f + 5.2f * abCurve + 1.2f * burst) * altExpandLen * flk;

        outerRadius = r * (0.76f + 0.18f * abCurve + 0.14f * burst) * altExpandRad;
        outerLength = r * (2.6f + 6.4f * abCurve + 1.6f * burst) * altExpandLen * flk;
    }

    /// <summary>
    /// Ace Combat 8 / Arma 3 realistic turbine palette: crisp pale-blue/white-gold Mach shock diamonds
    /// wrapped in a restrained translucent amber shear sheath (capped HDR so URP bloom stays tight to the plume).
    /// </summary>
    internal static void PlumeColors(
        float afterburnerAmount,
        float ignitionBurst,
        float flicker,
        float distLod,
        out float coreR, out float coreG, out float coreB, out float coreA,
        out float outerR, out float outerG, out float outerB, out float outerA)
    {
        float ab = Scalar.Clamp01(Finite(afterburnerAmount));
        float burst = Scalar.Clamp01(Finite(ignitionBurst));
        float flk = Scalar.Clamp(Finite(flicker), 0.85f, 1.15f);
        float lod = Scalar.Clamp01(Finite(distLod));
        float vis = Scalar.SmoothStep(0.015f, 0.20f, ab) * lod;

        // Core: hot pale blue-white near full burner, warmer gold at low/ignition burner; peak RGB <= 1.18 to keep diamonds sharp.
        float blueHot = Scalar.SmoothStep(0.25f, 0.95f, ab) * (1f - 0.55f * burst);
        float coreGain = Scalar.Clamp((0.76f + 0.30f * ab + 0.12f * burst) * flk, 0f, 1.18f);
        coreR = (1.00f - 0.10f * blueHot) * coreGain;
        coreG = (0.76f + 0.16f * blueHot) * coreGain;
        coreB = (0.48f + 0.52f * blueHot) * coreGain;
        coreA = Scalar.Clamp01((0.54f + 0.18f * ab) * vis);

        // Outer shear envelope: delicate translucent amber-orange sheath so internal shock diamonds read cleanly.
        float outerGain = Scalar.Clamp((0.50f + 0.20f * ab + 0.12f * burst) * flk, 0f, 0.78f);
        outerR = 0.96f * outerGain;
        outerG = (0.40f + 0.14f * ab) * outerGain;
        outerB = (0.11f + 0.09f * ab) * outerGain;
        outerA = Scalar.Clamp01((0.14f + 0.10f * ab + 0.06f * burst) * vis);
    }

    /// <summary>
    /// Caps vanilla <c>nozzleGlowRenderer</c> <c>_EmissionColor</c> HDR luminance while preserving chromaticity
    /// whenever our plume stack owns the nozzle (Tier >= 1), preventing uncapped vanilla <c>nozzleGlowBrightness</c>
    /// from exploding URP Bloom down the tailpipe axis.
    /// </summary>
    internal static void ClampVanillaNozzleGlow(float r, float g, float b, byte enginePlumeTier,
        out float outR, out float outG, out float outB)
    {
        float cr = FiniteNonNegative(r);
        float cg = FiniteNonNegative(g);
        float cb = FiniteNonNegative(b);
        if (enginePlumeTier < 1)
        {
            outR = cr;
            outG = cg;
            outB = cb;
            return;
        }
        const float maxPeak = 1.40f;
        float peak = System.Math.Max(cr, System.Math.Max(cg, cb));
        if (peak <= maxPeak)
        {
            outR = cr;
            outG = cg;
            outB = cb;
            return;
        }
        float scale = maxPeak / peak;
        outR = cr * scale;
        outG = cg * scale;
        outB = cb * scale;
    }

    /// <summary>
    /// Attenuates vanilla Shader Graphs/Afterburner's muddy pink ring brightness when our crisp
    /// Mach-diamond plume owns the nozzle (Tier >= 2), reaching zero near the camera so vanilla's
    /// high-brightness shader (~140) never stacks HDR on top of our shock diamonds.
    /// </summary>
    internal static float VanillaFlameMultiplier(byte enginePlumeTier, float distLod)
    {
        if (enginePlumeTier < 2) return 1f;
        float lod = Scalar.Clamp01(Finite(distLod));
        return 1f - Scalar.SmoothStep(0f, 0.85f, lod);
    }

    internal static float AirDensityRatio(float airDensityKgM3)
    {
        float rho = Finite(airDensityKgM3);
        if (rho <= 0.001f) return 1f;
        return Scalar.Clamp(rho / SeaLevelDensityKgM3, 0.12f, 1.15f);
    }

    private static float Finite(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    private static float FiniteNonNegative(float v) => float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? 0f : v;
}
