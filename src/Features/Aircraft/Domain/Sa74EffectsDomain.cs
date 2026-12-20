using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Airframes.Domain;

internal readonly struct Sa74CraterProfile
{
    public readonly float ApparentRadiusM;
    public readonly float LipRadiusM;
    public readonly float DepthM;
    public readonly float RimHeightM;

    public Sa74CraterProfile(float apparentRadiusM, float lipRadiusM, float depthM, float rimHeightM)
    {
        ApparentRadiusM = apparentRadiusM;
        LipRadiusM = lipRadiusM;
        DepthM = depthM;
        RimHeightM = rimHeightM;
    }
}

// Calibrated nuclear-effects domain model based on bombcalc, Glasstone and Ground Zero.
internal static class Sa74Effects
{
    public const float ThirdDegreeFluenceCalCm2 = 10f;
    public const float SecondDegreeFluenceCalCm2 = 5f;
    public const float MaxThermalFluenceCalCm2 = 5000f;
    public const float PromptRadiationRem = 500f;

    private const float MaxThermalRadiusM = 500000f;

    private static float ValidYield(float yieldKt) =>
        IsFinite(yieldKt) && yieldKt > 0f ? yieldKt : Sa74BlastShape.DefaultYieldKt;

    private static float ContactFactor(float yieldKt, float burstHeightM)
    {
        float h = IsFinite(burstHeightM) && burstHeightM > 0f ? burstHeightM : 0f;
        float fb = Sa74BlastShape.FireballRadiusM(yieldKt);
        return 1f - SmoothStep(0f, 1.8f * fb, h);
    }

    // Ground Zero / KT-adapted third-degree burn radius: A(Y) absorbs atmospheric attenuation at high yield.
    private static float ThermalThirdDegreeBase(float yieldKt, float burstHeightM)
    {
        float w = ValidYield(yieldKt);
        double wd = w;
        double absorb = 1.0 / (1.0 + 0.0035 * System.Math.Pow(wd, 0.32));
        double y41 = System.Math.Pow(wd, 0.41);
        float air = (float)(710.0 * y41 * absorb);
        float surface = (float)(590.0 * y41 * absorb);
        float c = ContactFactor(w, burstHeightM);
        return Lerp(air, surface, c);
    }

    public static float Thermal3rdDegreeRadiusM(float yieldKt, float burstHeightM) =>
        ThermalThirdDegreeBase(yieldKt, burstHeightM);

    public static float ThermalSecondDegreeRadiusM(float yieldKt, float burstHeightM) =>
        ThermalRadiusM(yieldKt, burstHeightM, SecondDegreeFluenceCalCm2);

    public static float ThermalRadiusM(float yieldKt, float burstHeightM, float fluenceCalCm2)
    {
        if (!IsFinite(fluenceCalCm2)) return 0f;
        float r3 = ThermalThirdDegreeBase(yieldKt, burstHeightM);
        float f = System.Math.Max(fluenceCalCm2, 0.01f);
        float r = r3 * (float)System.Math.Sqrt(ThirdDegreeFluenceCalCm2 / f);
        return System.Math.Min(MaxThermalRadiusM, r);
    }

    public static float ThermalFluenceCalCm2(float distanceM, float yieldKt, float burstHeightM)
    {
        if (!IsFinite(distanceM)) return 0f;
        float r3 = ThermalThirdDegreeBase(yieldKt, burstHeightM);
        float d = System.Math.Max(distanceM, 1f);
        float ratio = r3 / d;
        float f = ThirdDegreeFluenceCalCm2 * ratio * ratio;
        return Clamp(f, 0f, MaxThermalFluenceCalCm2);
    }

    // Ideal-gas Rankine-Hugoniot dynamic pressure at sea level from peak overpressure.
    public static float DynamicPressurePsi(float overpressurePsi)
    {
        if (!IsFinite(overpressurePsi) || overpressurePsi <= 0f) return 0f;
        const double gamma = 1.4;
        const double patmPsi = 14.696;
        const double rho = 1.225;
        const double soundMps = 340.3;
        const double pascalPerPsi = 6894.757;
        const double maxPsi = 100000.0;

        double p = System.Math.Min((double)overpressurePsi, 1.0e7);
        double x = 1.0 + p / patmPsi;
        if (!double.IsFinite(x)) return (float)maxPsi;
        double m2 = 1.0 + (x - 1.0) * (gamma + 1.0) / (2.0 * gamma);
        double mach = System.Math.Sqrt(m2);
        double shockSpeed = mach * soundMps;
        double densityRatio = ((gamma + 1.0) * x + (gamma - 1.0)) / ((gamma - 1.0) * x + (gamma + 1.0));
        double wind = shockSpeed * (1.0 - 1.0 / densityRatio);
        double qPsi = 0.5 * rho * densityRatio * wind * wind / pascalPerPsi;
        if (!double.IsFinite(qPsi) || qPsi > maxPsi) qPsi = maxPsi;
        if (qPsi < 0.0) qPsi = 0.0;
        return (float)qPsi;
    }

    public static float DynamicPressurePsi(float distanceM, float yieldKt, float burstHeightM) =>
        DynamicPressurePsi(Sa74BlastShape.OverpressurePsi(distanceM, yieldKt, burstHeightM));

    // Ground Zero prompt-radiation fit for low yields: Y = r^2 * exp(r / 260 - 14.9), monotonic in r.
    // At high yields it falls behind NUKEMAP's 500 rem anchors (15 Mt ~3.6 km, 50 Mt ~5.1 km, 74 Mt ~6.0 km),
    // so take the larger of that root and a calibrated power law 175.4 * Y^0.315 m.
    public static float PromptRadiation500RemRadiusM(float yieldKt)
    {
        double y = ValidYield(yieldKt);
        double lo = 10.0, hi = 20000.0;
        for (int i = 0; i < 48; i++)
        {
            double mid = 0.5 * (lo + hi);
            double f = mid * mid * System.Math.Exp(mid / 260.0 - 14.9);
            if (f < y) lo = mid;
            else hi = mid;
        }
        double lowYieldFit = 0.5 * (lo + hi);
        double highYieldFit = 175.4 * System.Math.Pow(y, 0.315);
        return (float)System.Math.Max(lowYieldFit, highYieldFit);
    }

    // Calibrated to bombcalc 20 Mt surface burst: soil depth 257.5 m / lip radius 1046 m, rock 193 m / 837 m.
    public static Sa74CraterProfile CraterProfile(float yieldKt, float burstHeightM, bool rock = false)
    {
        float w = ValidYield(yieldKt);
        float factor = (float)System.Math.Pow(System.Math.Max(w, 1f) / 20000f, 1.0 / 3.0);
        float c = ContactFactor(w, burstHeightM);
        // Optimal airbursts sit just below 1.8x fireball radius with tiny SmoothStep tail (<0.01); cut off cratering there.
        if (c < 0.02f) return default;

        float depthBase = rock ? 193f : 257.5f;
        float lipBase = rock ? 837f : 1046f;
        float depth = depthBase * factor * c;
        float lip = lipBase * factor * c;
        return new Sa74CraterProfile(0.72f * lip, lip, depth, 0.09f * depth);
    }

    // Way-Wigner decay normalized to 1 at one hour after burst.
    public static float FalloutDecayFactor(float hoursSinceBurst)
    {
        if (!IsFinite(hoursSinceBurst)) return 0f;
        double h = System.Math.Max((double)hoursSinceBurst, 1.0 / 60.0);
        return (float)System.Math.Pow(h, -1.2);
    }

    public static float WinterIntensity(float ageSeconds, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || !IsFinite(yieldKt)) return 0f;
        float yieldShare = Clamp(
            (float)System.Math.Pow(System.Math.Max(yieldKt, 0f) / Sa74BlastShape.DefaultYieldKt, 1.0 / 3.0),
            0f, 1f);
        return Sa74Flash.Winter(ageSeconds) * yieldShare;
    }
}

// Pure-domain unit damage at shock-front arrival: combines overpressure, dynamic pressure and thermal fluence.
internal static class Sa74ExposureMath
{
    public static float DamageHealthMultiplier(float groundDistanceM, float yieldKt, float burstHeightM, bool aircraft)
    {
        if (!IsFinite(groundDistanceM) || groundDistanceM < 0f) return 0f;
        float w = IsFinite(yieldKt) && yieldKt > 0f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float h = IsFinite(burstHeightM) && burstHeightM > 0f ? burstHeightM : 0f;

        float p = Sa74BlastShape.OverpressurePsi(groundDistanceM, w, h);
        float q = Sa74Effects.DynamicPressurePsi(p);
        float f = Sa74Effects.ThermalFluenceCalCm2(groundDistanceM, w, h);

        float blast = Clamp01((float)System.Math.Pow(Clamp01(p / 20f), 0.65));
        float wind = Clamp01((float)System.Math.Pow(Clamp01(q / 8f), 0.70));
        float thermal = f >= 10f ? 0.90f : f >= 5f ? 0.55f : f >= 2.5f ? 0.20f : 0f;

        float severity = System.Math.Max(blast, System.Math.Max(wind, thermal));
        if (severity <= 0.01f) return 0f;
        float peak = aircraft ? 0.78f : 1.35f;
        return 0.20f + (peak - 0.20f) * severity;
    }

    public static float FalloutDoseRateFactorFromSeconds(float secondsSinceBurst)
    {
        if (!IsFinite(secondsSinceBurst)) return 0f;
        float seconds = System.Math.Max(secondsSinceBurst, 0f);
        float hours = System.Math.Max(1f / 60f, seconds / 3600f);
        return Sa74Effects.FalloutDecayFactor(hours);
    }
}
