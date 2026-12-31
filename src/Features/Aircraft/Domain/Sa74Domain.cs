using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Airframes.Domain;

internal readonly struct Sa74BlastZones
{
    public readonly float Crater;
    public readonly float Severe20Psi;
    public readonly float Moderate5Psi;
    public readonly float Light1Psi;
    public readonly float Thermal3rdDeg;
    public readonly float MachTriplePoint;
    public readonly float FireballMax;

    public Sa74BlastZones(
        float crater,
        float severe20Psi,
        float moderate5Psi,
        float light1Psi,
        float thermal3rdDeg,
        float machTriplePoint,
        float fireballMax)
    {
        Crater = crater;
        Severe20Psi = severe20Psi;
        Moderate5Psi = moderate5Psi;
        Light1Psi = light1Psi;
        Thermal3rdDeg = thermal3rdDeg;
        MachTriplePoint = machTriplePoint;
        FireballMax = fireballMax;
    }
}

/// <summary>
/// Pure blast maths of the SA-74N nuclear warhead: burst height, shock front radius and arrival time, overpressure at a
/// distance, and the damage rings shown on the map.
/// </summary>
internal static class Sa74BlastShape
{
    public const float MinimumRadius = 75000f, InitialRadius = 2100f;
    public const float MaximumVisualAge = 2400f;
    public const float DefaultYieldKt = 74000f;
    public const float AcousticSpeedMps = 340f;
    private const float FirstSeconds = 12f, InitialSpeed = 1650f, OuterSpeed = 850f;

    public static float BurstHeightMeters(byte burstMode)
    {
        switch (burstMode)
        {
            case 0: return 4000f;
            case 1: return 1200f;
            case 2: return 0f;
            default: return 0f;
        }
    }

    // Glasstone: optimal airburst height scales as 220 * W^(1/3) m (W in kt).
    public static float OptimalBurstHeightM(float yieldKt)
    {
        float w = IsFinite(yieldKt) && yieldKt > 0f ? yieldKt : DefaultYieldKt;
        return 220f * (float)System.Math.Cbrt(w);
    }

    public static float BurstHeightMeters(byte burstMode, float yieldKt)
    {
        if (burstMode > 2) return 0f;
        if (burstMode == 2) return 0f;
        float w = IsFinite(yieldKt) && yieldKt > 0f ? yieldKt : DefaultYieldKt;
        float cubeScale = (float)System.Math.Cbrt(w);
        return burstMode == 0 ? 220f * cubeScale : 60f * cubeScale;
    }

    // Calibrated to bombcalc / Ground Zero fireball radius (20 Mt ~3.5-3.7 km average).
    public static float FireballRadiusM(float yieldKt) => 5400f * YieldScale(yieldKt);

    public static float YieldScale(float yieldKt)
    {
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : DefaultYieldKt;
        return (float)System.Math.Pow(w / DefaultYieldKt, 1.0 / 3.0);
    }

    public static float Radius(float mapWidth, float mapHeight) =>
        System.Math.Max(MinimumRadius, System.Math.Max(ValidSpan(mapWidth), ValidSpan(mapHeight)) * .55f);

    public static float FrontRadius(float age, float radius) =>
        System.Math.Min(radius, InitialRadius + System.Math.Max(0f, System.Math.Min(age, FirstSeconds)) * InitialSpeed
            + System.Math.Max(0f, age - FirstSeconds) * OuterSpeed);

    public static float FrontRadius(float age, float yieldKt, float maxRadius)
    {
        if (!IsFinite(maxRadius) || maxRadius <= 0f) return 0f;
        float s = YieldScale(yieldKt);
        float r0 = 450f * s;
        if (!IsFinite(age) || age <= 0f) return System.Math.Min(maxRadius, r0);
        // Smooth C-infinity Sedov-Taylor strong-shock -> Rankine-Hugoniot -> 340 m/s acoustic propagation.
        float r = r0
            + AcousticSpeedMps * age
            + 7500f * s * (1f - (float)System.Math.Exp(-age / (1.8f * s)))
            + 14500f * s * (1f - (float)System.Math.Exp(-age / (14f * s)));
        return System.Math.Min(maxRadius, r);
    }

    public static float ArrivalSeconds(float distance)
    {
        float travel = System.Math.Max(0f, distance - InitialRadius);
        float firstLeg = FirstSeconds * InitialSpeed;
        return System.Math.Min(travel, firstLeg) / InitialSpeed + System.Math.Max(0f, travel - firstLeg) / OuterSpeed;
    }

    public static float ArrivalSeconds(float distance, float yieldKt)
    {
        if (!IsFinite(distance) || distance <= 0f) return 0f;
        float s = YieldScale(yieldKt);
        float r0 = 450f * s;
        if (distance <= r0) return 0f;

        float hi = (distance - r0) / AcousticSpeedMps;
        float lo = 0f;
        float t = hi * 0.5f;
        for (int i = 0; i < 16; i++)
        {
            float e1 = (float)System.Math.Exp(-t / (1.8f * s));
            float e2 = (float)System.Math.Exp(-t / (14f * s));
            float f = r0 + AcousticSpeedMps * t + 7500f * s * (1f - e1) + 14500f * s * (1f - e2) - distance;
            if (System.Math.Abs(f) < 0.01f) break;
            if (f < 0f) lo = t;
            else hi = t;
            float df = AcousticSpeedMps + (7500f / 1.8f) * e1 + (14500f / 14f) * e2;
            float next = t - f / df;
            t = next > lo && next < hi ? next : 0.5f * (lo + hi);
        }
        return t;
    }

    public static float OverpressurePsi(float distance, float yieldKt, float burstHeightM)
    {
        if (!IsFinite(distance) || !IsFinite(yieldKt) || !IsFinite(burstHeightM)) return 0f;
        float wKt = System.Math.Max(1f, yieldKt);
        float cubeScale = (float)System.Math.Pow(wKt, 1.0 / 3.0);
        float dx = System.Math.Max(1f, distance);
        float h = System.Math.Max(0f, burstHeightM);
        float slantM = (float)System.Math.Sqrt(dx * dx + h * h);
        float z100 = System.Math.Max(0.15f, slantM / (cubeScale * 100f));
        float basePsi = 85f / (z100 * z100 * z100) + 22f / (float)System.Math.Pow(z100, 1.2);

        if (h <= 1f) return basePsi;
        float zH = h / cubeScale;
        float machWindow = SmoothStep(0.45f * h, 1.1f * h, dx);
        float optimalHob = (float)System.Math.Exp(-System.Math.Pow((zH - 105f) / 85f, 2.0));
        float machBoost = 1f + 0.72f * machWindow * optimalHob;
        return basePsi * machBoost;
    }

    public static Sa74BlastZones ZoneRadii(float yieldKt, float burstHeightM)
    {
        float wKt = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : DefaultYieldKt;
        float s = YieldScale(wKt);
        float h = IsFinite(burstHeightM) && burstHeightM > 0f ? burstHeightM : 0f;
        float fireballMax = FireballRadiusM(wKt);
        float crater = Sa74Effects.CraterProfile(wKt, h).LipRadiusM;
        float severe = SolvePsiRadius(20f, wKt, h, s);
        float moderate = SolvePsiRadius(5f, wKt, h, s);
        float light = SolvePsiRadius(1f, wKt, h, s);
        float thermal = Sa74Effects.Thermal3rdDegreeRadiusM(wKt, h);
        float machTriple = h > 10f ? 0.68f * h : 0f;
        return new Sa74BlastZones(crater, severe, moderate, light, thermal, machTriple, fireballMax);
    }

    private static float SolvePsiRadius(float targetPsi, float yieldKt, float burstHeightM, float scale)
    {
        float lo = 0f;
        float hi = 350000f * System.Math.Max(0.25f, scale);
        if (OverpressurePsi(lo, yieldKt, burstHeightM) <= targetPsi) return 0f;
        for (int i = 0; i < 24; i++)
        {
            float mid = 0.5f * (lo + hi);
            if (OverpressurePsi(mid, yieldKt, burstHeightM) > targetPsi) lo = mid;
            else hi = mid;
        }
        return 0.5f * (lo + hi);
    }

    public static float InitializationYield(float radius) => (float)(System.Math.Pow(radius / 13f, 1.0 / .3333) / 1000000.0);

    // Positive-phase overpressure duration before negative-phase suction/reverse wind begins.
    // Calibrated to Glasstone/bombcalc (100 kt @ 1.6 mi -> 1.70 s) with W^(1/3) scaling.
    public static float PositivePhaseDurationSeconds(float distanceMeters, float yieldKt)
    {
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : DefaultYieldKt;
        float cbrtW = (float)System.Math.Cbrt(w);
        float d = IsFinite(distanceMeters) && distanceMeters > 0f ? distanceMeters : 0f;
        float z = d / cbrtW;
        float scaled = 0.16f + 0.48f * (z / (z + 740f));
        return System.Math.Max(0.25f, scaled * cbrtW);
    }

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
        float span = System.Math.Max(System.Math.Abs(spanX), System.Math.Abs(spanY));
        return span <= 0f ? 0f : System.Math.Min(MaxRadius, span * MapShare);
    }

    public static float Reach(float spanX, float spanY, float yieldKt)
    {
        float r = Reach(spanX, spanY);
        return r <= 0f ? 0f : r * Clamp(Sa74BlastShape.YieldScale(yieldKt), 0.35f, 1.6f);
    }

    public static float EffectiveRadius(float maxReach, float frontRadius, float groundClearance)
    {
        if (!Finite(maxReach) || !Finite(frontRadius) || !Finite(groundClearance) || maxReach <= 0f || frontRadius <= 0f)
            return 0f;
        float r = System.Math.Min(maxReach, frontRadius);
        float c = System.Math.Max(0f, groundClearance);
        return c >= r ? 0f : (float)System.Math.Sqrt(r * r - c * c);
    }

    public static float Strength(float age)
    {
        if (!Finite(age) || age <= StartSeconds) return 0f;
        float t = System.Math.Min(1f, (age - StartSeconds) / (FullSeconds - StartSeconds));
        return t * t * (3f - 2f * t);
    }

    public static int Step(float age) => (int)System.Math.Round(Strength(age) * Steps);

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

internal static class Sa74Firestorm
{
    public const int CandidateSites = 120, ActivePool = 32;

    public static float Reach(float spanX, float spanY) => Sa74Burn.Reach(spanX, spanY);
    public static float Reach(float spanX, float spanY, float yieldKt) => Sa74Burn.Reach(spanX, spanY, yieldKt);

    public static float Scale(float distance, float reach)
    {
        if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 1f;
        float near = System.Math.Max(0f, 1f - 2f * distance / reach);
        return 1f + 2.4f * near;
    }

    public static float IgnitionDelay(uint seed, float distance, float reach)
    {
        if (!IsFinite(distance) || !IsFinite(reach) || reach <= 0f) return 2f;
        float share = System.Math.Max(0f, System.Math.Min(1f, distance / reach));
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

/// <summary>
/// Brightness over time of the SA-74N nuclear flash: the double pulse, white-out and dazzle by distance and view direction,
/// then how firestorm, ash fall and nuclear winter build up.
/// </summary>
internal static class Sa74Flash
{
    public static float Pulse(float age)
    {
        if (age < 0f) return 0f;
        float prompt = (float)System.Math.Exp(-age / .06f);
        float thermal = .86f * (.04f + .96f * SmoothStep(.45f, 5.8f, age)) * (float)System.Math.Exp(-System.Math.Max(0f, age - 5.8f) / 12f);
        return System.Math.Max(prompt, thermal);
    }

    public static float DoubleFlash(float age, float yieldKt)
    {
        if (!IsFinite(age) || age < 0f) return 0f;
        float prompt = (float)System.Math.Exp(-age / 0.045f);
        return Clamp01(System.Math.Max(prompt, ThermalPulse(age, yieldKt)));
    }

    // Time of the first (shock-opaque) brightness minimum between prompt flash and thermal maximum (~0.0115 * W^0.4 s).
    public static float PromptMinimumSeconds(float yieldKt)
    {
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float tPeak2 = ThermalPeakSeconds(w);
        float tMin = 0.0115f * (float)System.Math.Pow(w, 0.40);
        return Clamp(tMin, 0.025f, tPeak2 * 0.35f);
    }

    // Time of the second (thermal) maximum. Glasstone and Dolan's 0.0417 W^0.44 s runs short at megaton yields: Ivy Mike
    // peaked near 3-3.5 s and Tsar Bomba near 7 s, which 0.032 W^0.5 tracks (8.7 s at 74 Mt), so the later of the two applies.
    public static float ThermalPeakSeconds(float yieldKt)
    {
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        return System.Math.Max(0.0417f * (float)System.Math.Pow(w, 0.44), 0.032f * (float)System.Math.Sqrt(w));
    }

    // Effective radiating temperature of the fireball across the double flash:
    // ~9000 K actinic prompt -> ~2800 K shock-opaque dip -> ~7600 K thermal Peak 2 -> ~1200 K ember cooling.
    public static float FireballTemperatureK(float ageSeconds, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || ageSeconds < 0f) return 0f;
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float tPeak2 = System.Math.Max(0.05f, ThermalPeakSeconds(w));
        float tMin = PromptMinimumSeconds(w);
        const float PromptK = 9000f, MinimumK = 2800f, SecondPeakK = 7600f, TailK = 1200f;
        if (ageSeconds <= 0f) return PromptK;
        if (ageSeconds < tMin)
        {
            float tauPrompt = System.Math.Max(0.015f, tMin * 0.34f);
            float edge = (float)System.Math.Exp(-tMin / tauPrompt);
            float frac = Clamp01(((float)System.Math.Exp(-ageSeconds / tauPrompt) - edge) / System.Math.Max(1e-5f, 1f - edge));
            return MinimumK + (PromptK - MinimumK) * frac;
        }
        if (ageSeconds < tPeak2)
            return Lerp(MinimumK, SecondPeakK, SmoothStep(tMin, tPeak2, ageSeconds));
        float tauCool = System.Math.Max(3f, tPeak2 * 2.05f);
        return TailK + (SecondPeakK - TailK) * (float)System.Math.Exp(-(ageSeconds - tPeak2) / tauCool);
    }

    // Normalized linear RGB chromaticity (max channel = 1) for radiating fireball plasma from 1000 K ember red through
    // 2800 K shock-opaque orange, 6800-7600 K Peak 2 blazing white-gold, to 9000+ K prompt actinic blue-white.
    public static Vec3 BlackbodyRgb(float kelvin)
    {
        if (!IsFinite(kelvin)) return new Vec3(1f, 0.14f, 0.02f);
        float k = Clamp(kelvin, 1000f, 12000f);
        if (k < 1600f)
            return Vec3.Lerp(new Vec3(1f, 0.08f, 0.01f), new Vec3(1f, 0.22f, 0.03f), (k - 1000f) / 600f);
        if (k < 2800f)
            return Vec3.Lerp(new Vec3(1f, 0.22f, 0.03f), new Vec3(1f, 0.46f, 0.12f), (k - 1600f) / 1200f);
        if (k < 4800f)
            return Vec3.Lerp(new Vec3(1f, 0.46f, 0.12f), new Vec3(1f, 0.82f, 0.56f), (k - 2800f) / 2000f);
        if (k < 6800f)
            return Vec3.Lerp(new Vec3(1f, 0.82f, 0.56f), new Vec3(1f, 0.96f, 0.88f), (k - 4800f) / 2000f);
        if (k < 7600f)
            return Vec3.Lerp(new Vec3(1f, 0.96f, 0.88f), new Vec3(0.97f, 0.97f, 1f), (k - 6800f) / 800f);
        if (k < 9000f)
            return Vec3.Lerp(new Vec3(0.97f, 0.97f, 1f), new Vec3(0.76f, 0.89f, 1f), (k - 7600f) / 1400f);
        return Vec3.Lerp(new Vec3(0.76f, 0.89f, 1f), new Vec3(0.66f, 0.83f, 1f), (k - 9000f) / 3000f);
    }

    // 1 while the hero mesh owns the early double-flash fireball, fading smoothly to 0 across 3.5..6.5 s (scaled mildly
    // by yield) so FlightCloud.shader ramps its volumetric fireball in with zero double-stack washout.
    public static float MeshFireballMask(float ageSeconds, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || ageSeconds < 0f) return 0f;
        float scale = Clamp(Sa74BlastShape.YieldScale(yieldKt), 0.55f, 1.25f);
        return 1f - SmoothStep(3.5f * scale, 6.5f * scale, ageSeconds);
    }

    // The second (thermal) maximum on its own. The screen grade drives the first pulse through Dazzle instead, so it does
    // not count twice.
    public static float ThermalPulse(float age, float yieldKt)
    {
        if (!IsFinite(age) || age < 0f) return 0f;
        float tPeak2 = ThermalPeakSeconds(yieldKt);
        float tDipStart = System.Math.Max(0.11f, tPeak2 * 0.08f);
        float decayTau = System.Math.Max(3f, tPeak2 * 2.05f);
        return 0.88f * (0.03f + 0.97f * SmoothStep(tDipStart, tPeak2, age))
            * (float)System.Math.Exp(-System.Math.Max(0f, age - tPeak2) / decayTau);
    }

    // Post-exposure stops at the screen peak. The first pulse is over in milliseconds but the retina is not: the display
    // stays pegged white for ~0.15 s and recovers on a log scale over a second or two. The thermal maximum then glares, but
    // only about a stop: at 3.4 the whole sky bloomed white and the fireball itself vanished into it.
    public const float WhiteoutStops = 9f, ThermalStops = 1.3f;

    public static float Dazzle(float age) =>
        !IsFinite(age) || age < 0f ? 0f : age < 0.15f ? 1f : (float)System.Math.Exp(-(age - 0.15f) / 0.55f);

    // Flash blindness reaches much further than the lighting falloff in Range(): a 74 Mt pulse still dazzles at 100 km,
    // and the burst brightens the whole scene even when the observer looks away (Facing's floor).
    public static float ExposureStops(float age, float yieldKt, float distance, float facingDot)
    {
        if (!IsFinite(distance) || !IsFinite(facingDot)) return 0f;
        float r = System.Math.Max(0f, distance) / 60000f;
        float seen = Facing(facingDot) / (1f + r * r);
        return seen * System.Math.Max(Dazzle(age) * WhiteoutStops, ThermalPulse(age, yieldKt) * ThermalStops);
    }

    // Surface radiance of the fireball as a multiple of a sunlit cloud top: the ball is a ~8000 K source at its second
    // maximum, far brighter than anything it lights, and fades with the pulse (dull red by ~90 s). The real ratio is
    // hundreds, but the display tops out: at 30 the whole disc clipped to peach-white and lost its orange rim.
    public static float FireballRadiance(float age, float yieldKt)
    {
        float p = Clamp01(ThermalPulse(age, yieldKt) / 0.88f);
        return 1.3f + 14f * (float)System.Math.Pow(p, 1.2);
    }

    public static float IonHalo(float age)
    {
        if (!IsFinite(age) || age < 0f || age >= 0.45f) return 0f;
        return (float)System.Math.Exp(-age / 0.14f) * (1f - SmoothStep(0.28f, 0.45f, age));
    }

    // Staged aftermath: firestorm dusk builds after the mushroom forms, ash spreads over minutes, winter peaks at 20 minutes.
    public static float Firestorm(float age) => SmoothStep(35f, 240f, age) * (1f - SmoothStep(360f, 1080f, age));
    // Ash fall builds over minutes (it takes time for the debris curtain to spread), not within the first two minutes.
    public static float Fallout(float age) => SmoothStep(45f, 420f, age);
    public static float Winter(float age) => SmoothStep(120f, 1200f, age);
    public static float Range(float distance)
    {
        float radius = System.Math.Max(0f, distance) / 32000f;
        return 1f / (1f + radius * radius);
    }
    public static float Facing(float dot)
    {
        float facing = System.Math.Max(0f, System.Math.Min(1f, (dot + .05f) / 1.05f));
        return .25f + .75f * facing * facing;
    }
}

// The aftermath's light as one set of numbers: the sun, the sky's fill, the fog and the colour grade all read it, so they move
// together. Identity (nothing changed) at dark = fire = 0.
internal readonly struct Sa74LookSample
{
    public readonly float SunDim;          // multiplier on the sun's intensity
    public readonly float SunTintG;        // multiplier on the sun's green: dust takes the blue out of the sun first, then the green
    public readonly float SunTintB;
    public readonly float AmbientScale;    // multiplier on ambient intensity
    public readonly float FogScale;        // multiplier on the fog density, >= 1
    public readonly float FogBlend;        // 0..1 toward the dust colour of the fog
    public readonly float FogWarmth;       // 0..1: how warm that dust colour is (firestorm) against slate (ash)
    public readonly float Saturation;      // URP colour adjustments, -100..100
    public readonly float Contrast;
    public readonly float Temperature;     // URP white balance, -100..100
    public readonly float ShadowCool;      // 0..1 split toning: shadows toward blue
    public readonly float HighlightWarm;   // 0..1 split toning: highlights toward amber
    public readonly float SplitBalance;    // -100..100

    public Sa74LookSample(float sunDim, float sunTintG, float sunTintB, float ambientScale, float fogScale, float fogBlend,
        float fogWarmth, float saturation, float contrast, float temperature, float shadowCool, float highlightWarm, float splitBalance)
    {
        SunDim = sunDim;
        SunTintG = sunTintG;
        SunTintB = sunTintB;
        AmbientScale = ambientScale;
        FogScale = fogScale;
        FogBlend = fogBlend;
        FogWarmth = fogWarmth;
        Saturation = saturation;
        Contrast = contrast;
        Temperature = temperature;
        ShadowCool = shadowCool;
        HighlightWarm = highlightWarm;
        SplitBalance = splitBalance;
    }
}

internal static class Sa74Look
{
    // dark: how far ash has darkened the day (0..1); fire: the firestorm's share (0..1); night: how dark the real sky already is
    // (0..1), which eases the grade so a night mission stays playable without goggles.
    public static Sa74LookSample Evaluate(float dark, float fire, float night)
    {
        float d = IsFinite(dark) ? Clamp01(dark) : 0f;
        float f = IsFinite(fire) ? Clamp01(fire) : 0f;
        float n = IsFinite(night) ? Clamp01(night) : 0f;
        float ease = 1f - 0.7f * n;
        float dust = Clamp01(0.55f * d + 0.45f * f);

        return new Sa74LookSample(
            sunDim: System.Math.Max(0.20f, 1f - 0.58f * d - 0.24f * f),
            sunTintG: Lerp(1f, 0.72f, dust),
            sunTintB: Lerp(1f, 0.48f, dust),
            ambientScale: 1f - (0.34f * d + 0.16f * f) * ease,
            fogScale: 1f + 1.4f * f + 2.2f * d,
            fogBlend: Clamp01(0.42f * d + 0.20f * f),
            fogWarmth: Clamp01(f * 0.55f * (1f - 0.6f * d)),
            saturation: -52f * d + 8f * f * (1f - d),
            contrast: (16f * d + 9f * f) * (1f - 0.6f * n),
            temperature: 18f * f * (1f - 0.5f * d) - 14f * d,
            shadowCool: Clamp01(0.50f * d + 0.18f * f) * ease,
            highlightWarm: Clamp01(0.55f * f + 0.28f * d) * ease,
            splitBalance: 18f * f - 12f * d);
    }
}

// Fallout as an observer meets it. Pure, so the curves are tested; Sa74AshFall reads them every frame.
internal static class Sa74Ash
{
    // Broad atmospheric loading. Only the part inside a site's footprint produces discrete flakes and visor noise.
    public static float Intensity(float fallout, float plume01, float distance)
    {
        if (!IsFinite(fallout) || !IsFinite(plume01) || !IsFinite(distance)) return 0f;
        float d = System.Math.Max(0f, distance) / 60000f;
        float near = 1f / (1f + d * d);
        float carry = System.Math.Max(Clamp01(plume01), near);
        return Clamp01(fallout) * (0.30f + 0.70f * carry);
    }

    // Evaluate each site separately before taking the maximum. An old site cannot advance the clock of a fresh one.
    public static float LocalFall(float age, float plume01, float horizontalRange, float heightAboveSite)
    {
        if (!IsFinite(age) || !IsFinite(heightAboveSite) || !IsFinite(plume01) || !IsFinite(horizontalRange)) return 0f;
        float local = 1f - SmoothStep(4500f, 24500f, horizontalRange);
        float footprint = System.Math.Max(local, Clamp01(plume01));
        float layer = 1f - SmoothStep(2000f, 9500f, heightAboveSite);
        float settling = 1f - SmoothStep(900f, 3600f, age);
        return footprint * layer * settling * Intensity(Sa74Flash.Fallout(age), plume01, horizontalRange);
    }

    // The rendered tile changes only by whole periods. Individual flakes wrap at its invisible outer edge in the vertex shader.
    public const float TileSize = 88f;
    public static float TileOrigin(float global) => TileSize * (float)System.Math.Floor(global / TileSize + 0.5f);

    // Slow gusts: the fall surges and thins over tens of seconds, 0.8..1.
    public static float Gust(float seconds)
    {
        if (!IsFinite(seconds)) return 1f;
        float wave = 0.5f + 0.5f * (float)System.Math.Sin(seconds * 0.19f + 0.6f * (float)System.Math.Sin(seconds * 0.071f));
        return 0.80f + 0.20f * wave;
    }

    // Flakes between the eye and the sun catch its light edge-on and glow: the gain on their colour for a view direction whose
    // dot with the direction to the sun is `cosSun`, 1 away from the sun and up to 2.8 straight into it.
    public static float ForwardGain(float cosSun, float sunVisible)
    {
        if (!IsFinite(cosSun) || !IsFinite(sunVisible)) return 1f;
        float k = Clamp01((cosSun - 0.35f) / 0.65f);
        return 1f + 1.8f * k * k * Clamp01(sunVisible);
    }

    public const int FlakeShapes = 4;

    // The alpha of one flake sprite at (u, v), each running -1..1 across its cell of the sheet. Four shapes: a soft disc, a clump of
    // three blobs, a ragged disc and a turned ellipse. Every one peaks near its core and is exactly zero before the cell's border, so
    // the quad never shows its own edge and a speck a few pixels wide is a round dot instead of a little square.
    public static float FlakeAlpha(int shape, float u, float v)
    {
        if (!IsFinite(u) || !IsFinite(v)) return 0f;
        float r2 = u * u + v * v;
        float r = (float)System.Math.Sqrt(r2);
        float core = (float)System.Math.Exp(-r2 * 2.0);
        switch (shape)
        {
            case 0:
                return 1f - SmoothStep(0.22f, 0.94f, r);
            case 1:
            {
                float blobs = System.Math.Max(FlakeBlob(u, v, -0.30f, -0.14f, 0.44f),
                    System.Math.Max(FlakeBlob(u, v, 0.28f, 0.20f, 0.40f), FlakeBlob(u, v, 0.02f, -0.36f, 0.34f)));
                return blobs * (0.60f + 0.40f * core);
            }
            case 2:
            {
                float th = (float)System.Math.Atan2(v, u);
                float edge = 0.62f + 0.12f * (float)System.Math.Sin(3f * th + 0.7f) + 0.08f * (float)System.Math.Sin(5f * th + 2.1f)
                    + 0.04f * (float)System.Math.Sin(9f * th + 0.3f);
                return (1f - SmoothStep(edge - 0.30f, edge + 0.10f, r)) * (0.55f + 0.45f * core);
            }
            default:
            {
                // An ellipse turned 35 degrees, with a ragged edge.
                const float cos = 0.819f, sin = 0.574f;
                float pu = u * cos - v * sin, pv = u * sin + v * cos;
                float re = (float)System.Math.Sqrt((pu / 0.40f) * (pu / 0.40f) + (pv / 0.80f) * (pv / 0.80f));
                float th = (float)System.Math.Atan2(pv, pu);
                float edge = 0.92f + 0.08f * (float)System.Math.Sin(4f * th + 1f) + 0.05f * (float)System.Math.Sin(7f * th);
                return (1f - SmoothStep(edge - 0.40f, edge + 0.10f, re)) * (0.55f + 0.45f * core);
            }
        }
    }

    private static float FlakeBlob(float u, float v, float cx, float cy, float radius)
    {
        float d = (float)System.Math.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy));
        return 1f - SmoothStep(radius - 0.26f, radius + 0.04f, d);
    }
}

internal readonly struct Sa74CloudSample
{
    public readonly float FireballRadius;
    public readonly float CapAltitude;
    public readonly float CapRadius;
    public readonly float CapHeight;
    public readonly float AnvilRadius;
    public readonly float OvershootHeight;
    public readonly float OvershootRadius;
    public readonly float StemRadius;
    public readonly float StemBaseGap;
    public readonly float PedestalHeight;
    public readonly float PedestalRadius;
    public readonly float RollTurns;
    public readonly float EmberStrength;
    public readonly float WilsonRadius;
    public readonly float WilsonAlpha;
    public readonly float MachHeight;
    public readonly float MachRadius;
    public readonly float MachAlpha;

    public Sa74CloudSample(
        float fireballRadius, float capAltitude, float capRadius, float capHeight,
        float anvilRadius, float overshootHeight, float overshootRadius,
        float stemRadius, float stemBaseGap, float pedestalHeight, float pedestalRadius,
        float rollTurns, float emberStrength,
        float wilsonRadius, float wilsonAlpha,
        float machHeight, float machRadius, float machAlpha)
    {
        FireballRadius = fireballRadius;
        CapAltitude = capAltitude;
        CapRadius = capRadius;
        CapHeight = capHeight;
        AnvilRadius = anvilRadius;
        OvershootHeight = overshootHeight;
        OvershootRadius = overshootRadius;
        StemRadius = stemRadius;
        StemBaseGap = stemBaseGap;
        PedestalHeight = pedestalHeight;
        PedestalRadius = pedestalRadius;
        RollTurns = rollTurns;
        EmberStrength = emberStrength;
        WilsonRadius = wilsonRadius;
        WilsonAlpha = wilsonAlpha;
        MachHeight = machHeight;
        MachRadius = machRadius;
        MachAlpha = machAlpha;
    }
}

/// <summary>
/// Shape of the SA-74N mushroom cloud at a given age and yield: fireball, cap, anvil, stem, dust base, condensation ring
/// and Mach stem, as pure numbers for the effects to draw.
/// </summary>
internal static class Sa74CloudKinematics
{
    public static Sa74CloudSample Evaluate(float age, float yieldKt, float burstHeightM)
    {
        if (!IsFinite(age) || age < 0f) return default;
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float s = Sa74BlastShape.YieldScale(w);
        float hScale = (float)System.Math.Pow(w / Sa74BlastShape.DefaultYieldKt, 0.22);
        float h = IsFinite(burstHeightM) && burstHeightM > 0f ? burstHeightM : 0f;

        // Fireball (Glasstone and Dolan 2.121-2.127): a shock-heated sphere to breakaway (2.7 km at 0.4 s for 74 Mt), then
        // logarithmic growth to its calibrated maximum radius near 1.35x the second thermal maximum (~11.7 s at 74 Mt,
        // matching Glasstone's ~10 * t_min), before radiative cooling contracts the glowing plasma into the rising cap.
        float fireballPeak = Sa74BlastShape.FireballRadiusM(w);
        float breakawayR = 30.5f * (float)System.Math.Pow(w, 0.4);
        float breakawayT = 0.015f * (float)System.Math.Pow(w / 20f, 0.4);
        float growT = System.Math.Max(breakawayT * 2f, 1.35f * Sa74Flash.ThermalPeakSeconds(w));
        float fireballGrown = age < breakawayT
            ? breakawayR * (float)System.Math.Pow(System.Math.Max(age, 1e-3f) / breakawayT, 0.4)
            : breakawayR + (fireballPeak - breakawayR) * Clamp01((float)System.Math.Log(age / breakawayT) / (float)System.Math.Log(growT / breakawayT));
        float coolStart = System.Math.Max(growT * 1.35f, 14f);
        float fireballCool = 1f - 0.42f * SmoothStep(coolStart, 95f, age);
        float fireballRadius = System.Math.Min(fireballGrown, fireballPeak) * fireballCool;

        // Cloud top: Glasstone and Dolan's 1 Mt rise table scaled by W^0.25 gives ~26 km at 1 min, 40 km at 2 min and 57 km
        // at ~4 min for 74 Mt, which one exponential with a 135 s time constant reproduces. It settles near 68 km (Tsar Bomba,
        // 50 Mt: ~64 km; Ivy Mike and Castle Bravo, 10-15 Mt: ~40 km, hence the W^0.30).
        float topScale = (float)System.Math.Pow(w / Sa74BlastShape.DefaultYieldKt, 0.30);
        float riseTau = 135f * (float)System.Math.Pow(w / Sa74BlastShape.DefaultYieldKt, 0.08);
        float settledTop = 68000f * topScale + h * 0.12f;
        float capTop = h + (settledTop - h) * (1f - (float)System.Math.Exp(-age / riseTau));
        // The head is a tall, rolling bulb while it climbs (about half as thick as it is wide at 2 min) and flattens to a
        // wide pancake under the spreading anvil by ~15 min, as Tsar's three tiers and Ivy Mike's late anvil did. Bold
        // early cap depth gives the rising crown violent vertical mass before gravity-current spreading widens it out.
        float capHeight = s * (2800f + 10200f * SmoothStep(3f, 46f, age) + 7800f * SmoothStep(46f, 210f, age)
                + 5900f * SmoothStep(150f, 520f, age) + 3300f * SmoothStep(400f, 900f, age))
            * (1f - 0.14f * SmoothStep(300f, 900f, age));
        float capAltitude = System.Math.Max(h, capTop - capHeight * 0.5f);

        // Head radius: ~8 km at 1 min, 13 at 2, 20 at 4, then the gravity-current spread to a wide ~130 km anvil by ~15 min.
        // Post-50 s terms are stronger while late head thickness is slimmer, so megaton frames at 2-20 min read wide and flat.
        float capForm = SmoothStep(4f, 22f, age);
        float capRadius = fireballRadius * (0.75f + 0.50f * capForm)
            + s * (8000f * SmoothStep(5f, 120f, age) + 7600f * SmoothStep(50f, 320f, age)
                + 23500f * SmoothStep(160f, 760f, age) + 13200f * SmoothStep(420f, 1100f, age));
        // Aggressive overhanging stratospheric umbrella flares early and boldly past the torus rim (T+16..95 s) before
        // settling near ~68 km radius at 15 min.
        float anvilOverhang = 0.96f + 0.34f * SmoothStep(16f, 95f, age) * (1f - 0.68f * SmoothStep(150f, 720f, age));
        float anvilRadius = capRadius * anvilOverhang + s * (4000f * SmoothStep(18f, 145f, age) + 6800f * SmoothStep(140f, 900f, age));

        float overshootProfile = SmoothStep(12f, 58f, age) * (1f - 0.14f * SmoothStep(240f, 700f, age));
        float overshootHeight = 6200f * hScale * overshootProfile;
        float overshootRadius = capRadius * 0.50f * SmoothStep(12f, 62f, age);

        // Real megaton frames (Arkansas, Truckee, Romeo) read imposing and violently thick-trunked, never a thin fragile wick:
        // chunkier early stem swell builds a rugged fluted trunk by T+20..75 s and converges near ~7.8 km mature radius.
        float stemRadius = s * (3100f + 1950f * SmoothStep(8f, 75f, age) + 2750f * SmoothStep(75f, 520f, age));
        float connect = SmoothStep(4f, 18f * hScale, age);
        float stemBaseGap = h > 50f ? System.Math.Max(0f, h * (1f - connect)) : 0f;

        float shockGroundS = h > 10f ? Sa74BlastShape.ArrivalSeconds(h, w) : 0f;
        float pedAge = System.Math.Max(0f, age - shockGroundS);
        // Surface/low airbursts throw a massive violent ground-coupled base surge collar; optimal airbursts stay cleaner.
        bool highAirburst = h > 1.5f * fireballPeak;
        float pedHeightBase = highAirburst ? 2250f : 3900f;
        float pedRadiusScale = highAirburst ? 0.95f : 1.24f;
        float pedestalHeight = pedHeightBase * hScale * SmoothStep(0.6f, 14f, pedAge) * (1f - 0.15f * SmoothStep(200f, 600f, pedAge));
        float pedestalRadius = (2950f * s + 6450f * s * SmoothStep(1.0f, 26f, pedAge)) * pedRadiusScale;

        float rollTurns = 0.046f * age * (1f / (1f + age / 220f)) + 0.0045f * age;
        float emberStrength = Clamp01((1f - SmoothStep(20f, 260f, age)) * 0.98f + 0.26f * Sa74Firestorm.EmberGlow(age));

        float frontR = Sa74BlastShape.FrontRadius(age, w, 120000f);
        // Swift supersonic Wilson condensation dome that clears top-down before T+10.5s * s instead of lingering as a 25 km bubble.
        float wilsonFadeOut = 1f - SmoothStep(5.5f * s, 10.5f * s, age);
        float wilsonAlpha = SmoothStep(0.25f, 1.4f, age) * wilsonFadeOut * 0.90f;
        float wilsonRadius = System.Math.Min(frontR * 0.62f, fireballPeak * 3.2f);

        float machAlpha = 0f;
        float machHeight = 0f;
        float machRadius = 0f;
        if (h > 50f && pedAge > 0f)
        {
            float triplePoint = 0.68f * h;
            machRadius = System.Math.Max(triplePoint, frontR);
            machHeight = System.Math.Min(1850f * hScale, h * 0.42f) * SmoothStep(0f, 3.5f, pedAge);
            machAlpha = SmoothStep(0f, 1.5f, pedAge) * (1f - SmoothStep(20f * s, 44f * s, pedAge)) * 0.85f;
        }

        return new Sa74CloudSample(
            fireballRadius, capAltitude, capRadius, capHeight,
            anvilRadius, overshootHeight, overshootRadius,
            stemRadius, stemBaseGap, pedestalHeight, pedestalRadius,
            rollTurns, emberStrength,
            wilsonRadius, wilsonAlpha,
            machHeight, machRadius, machAlpha);
    }

    // Deterministic dirty-thunderstorm triboelectric flash pulse (0..1) inside the rising ash stem (16..280 s),
    // driving both volcanic lightning bolts and internal volumetric cloud illumination in lockstep.
    public static float StemLightningPulse(float ageSeconds, uint seed)
    {
        if (!IsFinite(ageSeconds) || ageSeconds < 16f || ageSeconds > 280f) return 0f;
        float env = SmoothStep(16f, 34f, ageSeconds) * (1f - SmoothStep(180f, 280f, ageSeconds));
        if (env <= 0.001f) return 0f;
        // 1.35 s slots; ~36% of slots fire a brief double-flicker discharge lasting ~0.18 s.
        const float SlotSeconds = 1.35f;
        int slot = (int)System.Math.Floor(ageSeconds / SlotSeconds);
        float localT = ageSeconds - slot * SlotSeconds;
        uint h = Deterministic.Hash((int)seed, slot, 7407);
        float chance = (h & 0xFFFFu) / 65535f;
        if (chance > 0.36f) return 0f;
        float onset = 0.08f + ((h >> 16) & 0xFFu) / 255f * 0.85f;
        float dt = localT - onset;
        if (dt < 0f || dt > 0.24f) return 0f;
        float stroke1 = (float)System.Math.Exp(-dt / 0.045f);
        float stroke2 = dt > 0.075f ? 0.82f * (float)System.Math.Exp(-(dt - 0.075f) / 0.055f) : 0f;
        float strength = 0.65f + 0.35f * ((h >> 24) / 255f);
        return Clamp01(System.Math.Max(stroke1, stroke2) * strength * env);
    }
}

internal static class Sa74ShockWaveMath
{
    // Horizontal intersection radius of a spherical shock front of radius R with a layer offset vertically by deltaHeight.
    public static float HorizontalRingRadius(float shockRadius, float deltaHeight)
    {
        if (!IsFinite(shockRadius) || !IsFinite(deltaHeight) || shockRadius <= 0f) return 0f;
        float dh = System.Math.Abs(deltaHeight);
        if (shockRadius <= dh) return 0f;
        return (float)System.Math.Sqrt((double)shockRadius * shockRadius - (double)dh * dh);
    }

    public static float ShockRingAlpha(float ringRadius, float maxRadius, float ageSinceHit, float fadeSeconds)
    {
        if (!IsFinite(ringRadius) || !IsFinite(maxRadius) || !IsFinite(ageSinceHit) || !IsFinite(fadeSeconds)) return 0f;
        if (ringRadius <= 0f || maxRadius <= 1f || ageSinceHit <= 0f || fadeSeconds <= 0.1f) return 0f;
        float onset = SmoothStep(0f, 0.45f, ageSinceHit);
        float radialFade = 1f - SmoothStep(maxRadius * 0.42f, maxRadius, ringRadius);
        float timeFade = 1f - SmoothStep(fadeSeconds * 0.40f, fadeSeconds, ageSinceHit);
        return Clamp01(onset * radialFade * timeFade);
    }
}

internal static class Sa74CraterMath
{
    public static float SurfaceHeight(
        float originalY,
        float groundY,
        float seaY,
        float normDist,
        float angleRad,
        float yieldKt,
        float burstHeightM,
        uint seed)
    {
        if (!IsFinite(originalY) || !IsFinite(groundY) || !IsFinite(seaY) || !IsFinite(normDist))
            return originalY;
        if (originalY <= seaY || normDist < 0f || normDist >= 1f)
            return originalY;

        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float h = IsFinite(burstHeightM) && burstHeightM > 0f ? burstHeightM : 0f;
        Sa74CraterProfile profile = Sa74Effects.CraterProfile(w, h);
        if (profile.LipRadiusM <= 0f || profile.DepthM <= 0f) return originalY;

        float depth = profile.DepthM;
        float u = Clamp01(normDist / 0.72f);
        float bowl = -depth * (1f - u * u);
        float rebound = depth * 0.16f * (float)System.Math.Exp(-(normDist / 0.11f) * (normDist / 0.11f));
        float terraceBand = SmoothStep(0.45f, 0.56f, normDist) * (1f - SmoothStep(0.72f, 0.84f, normDist));
        float terrace = depth * 0.045f * (float)System.Math.Sin((normDist - 0.48f) * 28f) * terraceBand;

        float a = IsFinite(angleRad) ? angleRad : 0f;
        float p1 = Sa74Firestorm.Hash(seed) * 6.2831853f;
        float p2 = Sa74Firestorm.Hash(seed + 13u) * 6.2831853f;
        float p3 = Sa74Firestorm.Hash(seed + 37u) * 6.2831853f;
        float rimNoise = 1f
            + 0.18f * (float)System.Math.Sin(3f * a + p1)
            + 0.12f * (float)System.Math.Cos(7f * a + p2)
            + 0.07f * (float)System.Math.Sin(13f * a + p3);
        float rimArg = (normDist - 0.83f) / 0.085f;
        float rim = profile.RimHeightM * rimNoise * (float)System.Math.Exp(-(rimArg * rimArg));

        float blend = 1f - SmoothStep(0.84f, 1f, normDist);
        float target = System.Math.Max(groundY + bowl + rebound + terrace + rim, System.Math.Min(originalY, seaY + 6f));
        return Lerp(originalY, target, blend);
    }
}

internal static class Sa74Plume
{
    public static float Exposure01(float dx, float dz, float windDirX, float windDirZ, float yieldKt, float age)
    {
        if (!IsFinite(dx) || !IsFinite(dz) || !IsFinite(age) || age < 0f) return 0f;
        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float s = Sa74BlastShape.YieldScale(w);

        float wx = IsFinite(windDirX) ? windDirX : 1f;
        float wz = IsFinite(windDirZ) ? windDirZ : 0f;
        float wLen = (float)System.Math.Sqrt(wx * wx + wz * wz);
        if (wLen > 1e-4f) { wx /= wLen; wz /= wLen; }
        else { wx = 1f; wz = 0f; }

        float dist = (float)System.Math.Sqrt(dx * dx + dz * dz);
        float gzRadius = 6000f * s;
        float promptGz = dist < gzRadius
            ? (1f - SmoothStep(0.25f * gzRadius, gzRadius, dist)) * (float)System.Math.Exp(-age / 3600f)
            : 0f;

        float along = dx * wx + dz * wz;
        float perp = System.Math.Abs(-dx * wz + dz * wx);
        float reach = gzRadius + 55000f * s * SmoothStep(15f, 450f, age);
        float plume = 0f;
        if (along >= -gzRadius && along <= reach)
        {
            float sigmaCross = 2800f * s + 0.24f * System.Math.Max(0f, along);
            float cross = (float)System.Math.Exp(-0.5 * (perp / sigmaCross) * (perp / sigmaCross));
            float longit = SmoothStep(-gzRadius, gzRadius * 0.6f, along) * (1f - SmoothStep(reach * 0.45f, reach, along));
            float arrival = SmoothStep(15f, 90f, age);
            float timeDecay = 1f - 0.35f * SmoothStep(1800f, 7200f, age);
            plume = cross * longit * arrival * timeDecay;
        }
        return Clamp01(System.Math.Max(promptGz, plume));
    }
}

internal enum Sa74IcbmPhase : byte
{
    ColdLaunch = 0,
    Stage1Boost = 1,
    Stage2Ascent = 2,
    MidcourseCoast = 3,
    TerminalReentry = 4,
    Impact = 5,
    /// <summary>Orbital launch: the third stage's burn, then payload separation.</summary>
    UpperStage = 6,
    /// <summary>Orbital launch: end of the ascent, the payload is in orbit.</summary>
    Orbit = 7
}

internal readonly struct Sa74TrajectorySpec
{
    public readonly Vec3 LaunchPos;
    public readonly Vec3 TargetPos;
    public readonly byte LaunchMode;
    public readonly float BurstHeightM;
    public readonly float YieldKt;

    public Sa74TrajectorySpec(Vec3 launchPos, Vec3 targetPos, byte launchMode, float burstHeightM, float yieldKt = Sa74BlastShape.DefaultYieldKt)
    {
        LaunchPos = launchPos;
        TargetPos = targetPos;
        LaunchMode = launchMode;
        BurstHeightM = burstHeightM;
        YieldKt = yieldKt;
    }
}

internal readonly struct Sa74TrajectorySample
{
    public readonly Vec3 Pos;
    public readonly Vec3 Vel;
    public readonly Vec3 Forward;
    public readonly Sa74IcbmPhase Phase;
    public readonly bool Stage1Detached;
    public readonly bool Stage2Detached;
    public readonly bool FairingDetached;
    public readonly bool Stage3Detached;
    public readonly float PlumeThrust01;
    public readonly float PlumeExpansion01;
    public readonly float PlasmaHeat01;
    public readonly float AltitudeM;
    public readonly float SpeedMps;
    public readonly float TimeToImpactS;

    public Sa74TrajectorySample(
        Vec3 pos, Vec3 vel, Vec3 forward, Sa74IcbmPhase phase,
        bool stage1Detached, bool stage2Detached, bool fairingDetached, bool stage3Detached,
        float plumeThrust01, float plumeExpansion01, float plasmaHeat01,
        float altitudeM, float speedMps, float timeToImpactS)
    {
        Pos = pos;
        Vel = vel;
        Forward = forward;
        Phase = phase;
        Stage1Detached = stage1Detached;
        Stage2Detached = stage2Detached;
        FairingDetached = fairingDetached;
        Stage3Detached = stage3Detached;
        PlumeThrust01 = plumeThrust01;
        PlumeExpansion01 = plumeExpansion01;
        PlasmaHeat01 = plasmaHeat01;
        AltitudeM = altitudeM;
        SpeedMps = speedMps;
        TimeToImpactS = timeToImpactS;
    }
}

/// <summary>
/// Flight path of the SA-74 missile second by second, for the full arc, the final dive or the SA-74K satellite launch:
/// position, speed, stage separations, plume and time to impact.
/// </summary>
internal static class Sa74Trajectory
{
    public const float FullArcDurationS = 85f;
    public const float TerminalDurationS = 22f;
    public const float FullArcOffsetM = 75000f;
    public const float TerminalOffsetM = 32000f;
    public const float TerminalStartAltM = 38000f;
    public const float Stage1SepS = 22f;
    public const float FairingSepS = 34f;
    public const float Stage2SepS = 46f;
    public const float Stage3SepS = 61f;

    // Orbital launch (mode 3): the SA-74K satellite launcher, cold-launched like the ICBM, then three burns to orbit.
    // Target is the insertion point's ground projection, OrbitalDownrangeM out; Stage3Detached means payload separation.
    public const float OrbitalDurationS = 150f;
    public const float OrbitalDownrangeM = 190000f;
    public const float OrbitalStage1SepS = 55f;
    public const float OrbitalFairingSepS = 70f;
    public const float OrbitalStage2SepS = 105f;
    public const float OrbitalPayloadSepS = 136f;
    private const float OrbitalUpperBurnoutS = 133f;

    private readonly struct Knot
    {
        public readonly float T, DownrangeFrac, DownrangeRate, AltM, AltRate;
        public Knot(float t, float dr, float drRate, float alt, float altRate)
        {
            T = t; DownrangeFrac = dr; DownrangeRate = drRate; AltM = alt; AltRate = altRate;
        }
    }

    // Smooth C1 cubic Hermite profile for FullArc (~85 s, ~75 km offset, apogee ~36 km).
    private static readonly Knot[] FullKnots =
    {
        new Knot(0f,    0.000f, 0.0000f,     0f,     18f),
        new Knot(1.8f,  0.000f, 0.0005f,    42f,     52f),
        new Knot(22.0f, 0.145f, 0.0155f, 10800f,    980f),
        new Knot(46.0f, 0.490f, 0.0160f, 32600f,    460f),
        new Knot(52.5f, 0.600f, 0.0170f, 36000f,      0f),
        new Knot(63.0f, 0.770f, 0.0155f, 31500f,   -750f),
        new Knot(85.0f, 1.000f, 0.0065f,     0f,  -2050f),
    };

    // Gravity turn compressed ~4x: slow rise off the silo, ~52 deg at staging (28 km), ~5 deg at insertion (118 km).
    // Altitudes are above the launch point.
    private static readonly Knot[] OrbitalKnots =
    {
        new Knot(0f,     0.0000f, 0.00000f,      0f,   18f),
        new Knot(1.8f,   0.000018f, 0.00002f,   42f,   20f),
        new Knot(20f,    0.0040f, 0.00035f,   2600f,  300f),
        new Knot(55f,    0.0800f, 0.00450f,  28000f, 1100f),
        new Knot(105f,   0.4500f, 0.00950f,  85000f, 1100f),
        new Knot(135f,   0.8000f, 0.01350f, 112000f,  500f),
        new Knot(150f,   1.0000f, 0.01400f, 118000f,  250f),
    };

    public static float DurationSeconds(byte launchMode)
    {
        switch (launchMode)
        {
            case 0: return FullArcDurationS;
            case 1: return TerminalDurationS;
            case 3: return OrbitalDurationS;
            default: return 0f;
        }
    }

    public static Sa74TrajectorySample Evaluate(Sa74TrajectorySpec spec, float elapsed)
    {
        float t = IsFinite(elapsed) ? System.Math.Max(0f, elapsed) : 0f;
        Vec3 burstTarget = new Vec3(spec.TargetPos.X, spec.TargetPos.Y + System.Math.Max(0f, spec.BurstHeightM), spec.TargetPos.Z);
        Vec3 flatDelta = new Vec3(burstTarget.X - spec.LaunchPos.X, 0f, burstTarget.Z - spec.LaunchPos.Z);
        float flatRange = flatDelta.Length;
        Vec3 dir = flatRange > 1f ? flatDelta / flatRange : Vec3.Forward;

        if (spec.LaunchMode == 2)
        {
            Vec3 down = new Vec3(dir.X * 0.2f, -0.98f, dir.Z * 0.2f).Normalized;
            return new Sa74TrajectorySample(
                burstTarget, down * 2100f, down, Sa74IcbmPhase.Impact,
                true, true, true, true, 0f, 0f, 1f, burstTarget.Y, 2100f, 0f);
        }

        if (spec.LaunchMode == 1)
            return EvaluateTerminal(spec.LaunchPos, burstTarget, dir, flatRange, t);

        if (spec.LaunchMode == 3)
            return EvaluateOrbital(spec.LaunchPos, dir, flatRange, t);

        return EvaluateFullArc(spec.LaunchPos, burstTarget, dir, flatRange, t);
    }

    private static Sa74TrajectorySample EvaluateOrbital(Vec3 launchPos, Vec3 dir, float flatRange, float t)
    {
        t = System.Math.Min(t, OrbitalDurationS);
        int seg = 0;
        while (seg < OrbitalKnots.Length - 2 && t >= OrbitalKnots[seg + 1].T) seg++;
        Knot a = OrbitalKnots[seg];
        Knot b = OrbitalKnots[seg + 1];
        float dt = b.T - a.T;
        float u = Clamp01((t - a.T) / dt);
        Hermite(u, dt, a.DownrangeFrac, a.DownrangeRate, b.DownrangeFrac, b.DownrangeRate, out float drFrac, out float drVel);
        Hermite(u, dt, a.AltM, a.AltRate, b.AltM, b.AltRate, out float climb, out float altVel);

        float altM = launchPos.Y + climb;
        Vec3 pos = new Vec3(launchPos.X + dir.X * (drFrac * flatRange), altM, launchPos.Z + dir.Z * (drFrac * flatRange));
        Vec3 vel = new Vec3(dir.X * (drVel * flatRange), altVel, dir.Z * (drVel * flatRange));
        float speed = vel.Length;
        Vec3 fwd = speed > 0.5f ? vel / speed : Vec3.Up;

        Sa74IcbmPhase phase;
        float thrust;
        if (t >= OrbitalDurationS) { phase = Sa74IcbmPhase.Orbit; thrust = 0f; }
        else if (t < 1.8f) { phase = Sa74IcbmPhase.ColdLaunch; thrust = SmoothStep(1.1f, 1.8f, t); }
        else if (t < OrbitalStage1SepS) { phase = Sa74IcbmPhase.Stage1Boost; thrust = 1f; }
        else if (t < OrbitalStage2SepS)
        {
            phase = Sa74IcbmPhase.Stage2Ascent;
            thrust = SmoothStep(OrbitalStage1SepS + 0.6f, OrbitalStage1SepS + 1.4f, t);
        }
        else
        {
            phase = Sa74IcbmPhase.UpperStage;
            thrust = SmoothStep(OrbitalStage2SepS + 0.6f, OrbitalStage2SepS + 1.4f, t) * (1f - SmoothStep(OrbitalUpperBurnoutS, OrbitalUpperBurnoutS + 0.6f, t));
        }

        return new Sa74TrajectorySample(
            pos, vel, fwd, phase,
            t >= OrbitalStage1SepS, t >= OrbitalStage2SepS, t >= OrbitalFairingSepS, t >= OrbitalPayloadSepS,
            thrust, Clamp01((altM - 10000f) / 18000f), 0f, altM, speed, OrbitalDurationS - t);
    }

    private static Sa74TrajectorySample EvaluateFullArc(Vec3 launchPos, Vec3 burstTarget, Vec3 dir, float flatRange, float t)
    {
        if (t >= FullArcDurationS)
        {
            Vec3 endVel = dir * (FullKnots[FullKnots.Length - 1].DownrangeRate * flatRange) + new Vec3(0f, -2050f, 0f);
            Vec3 endFwd = endVel.Normalized;
            return new Sa74TrajectorySample(
                burstTarget, endVel, endFwd, Sa74IcbmPhase.Impact,
                true, true, true, true, 0f, 0f, 1f, burstTarget.Y, endVel.Length, 0f);
        }

        int seg = 0;
        while (seg < FullKnots.Length - 2 && t >= FullKnots[seg + 1].T) seg++;
        Knot a = FullKnots[seg];
        Knot b = FullKnots[seg + 1];
        float dt = b.T - a.T;
        float u = Clamp01((t - a.T) / dt);

        Hermite(u, dt, a.DownrangeFrac, a.DownrangeRate, b.DownrangeFrac, b.DownrangeRate, out float drFrac, out float drVel);
        float startAlt = a.T == 0f ? launchPos.Y : a.AltM;
        float endAlt = b.T >= FullArcDurationS ? burstTarget.Y : b.AltM;
        if (seg == 0) startAlt = launchPos.Y;
        if (seg == FullKnots.Length - 2) endAlt = burstTarget.Y;
        // Blend launch terrain elevation cleanly into early climb and burstHeightM into final dive.
        float aAlt = seg == 0 ? launchPos.Y : a.AltM + (launchPos.Y * (1f - a.DownrangeFrac));
        float bAlt = seg == FullKnots.Length - 2 ? burstTarget.Y : b.AltM + (launchPos.Y * (1f - b.DownrangeFrac));
        Hermite(u, dt, aAlt, a.AltRate, bAlt, b.AltRate, out float altM, out float altVel);

        Vec3 pos = new Vec3(launchPos.X + dir.X * (drFrac * flatRange), altM, launchPos.Z + dir.Z * (drFrac * flatRange));
        Vec3 vel = new Vec3(dir.X * (drVel * flatRange), altVel, dir.Z * (drVel * flatRange));
        float speed = vel.Length;
        Vec3 fwd = speed > 0.5f ? vel / speed : Vec3.Up;

        Sa74IcbmPhase phase;
        float thrust;
        if (t < 1.8f)
        {
            phase = Sa74IcbmPhase.ColdLaunch;
            thrust = SmoothStep(1.1f, 1.8f, t);
        }
        else if (t < Stage1SepS)
        {
            phase = Sa74IcbmPhase.Stage1Boost;
            thrust = 1f;
        }
        else if (t < Stage2SepS)
        {
            phase = Sa74IcbmPhase.Stage2Ascent;
            thrust = t < Stage1SepS + 0.6f ? 0f : SmoothStep(Stage1SepS + 0.6f, Stage1SepS + 1.4f, t);
        }
        else if (t < 63f)
        {
            phase = Sa74IcbmPhase.MidcourseCoast;
            thrust = t >= 47f && t <= 54f ? 0.35f : 0f;
        }
        else
        {
            phase = Sa74IcbmPhase.TerminalReentry;
            thrust = 0f;
        }

        float expansion = Clamp01((altM - 10000f) / 18000f);
        float plasma = phase == Sa74IcbmPhase.TerminalReentry
            ? SmoothStep(32000f, 14000f, altM) * Clamp01(speed / 1200f)
            : 0f;

        return new Sa74TrajectorySample(
            pos, vel, fwd, phase,
            t >= Stage1SepS, t >= Stage2SepS, t >= FairingSepS, t >= Stage3SepS,
            thrust, expansion, plasma, altM, speed, FullArcDurationS - t);
    }

    private static Sa74TrajectorySample EvaluateTerminal(Vec3 launchPos, Vec3 burstTarget, Vec3 dir, float flatRange, float t)
    {
        float startAlt = launchPos.Y > 1000f ? launchPos.Y : TerminalStartAltM;
        if (t >= TerminalDurationS)
        {
            Vec3 endVel = new Vec3(dir.X * (flatRange / TerminalDurationS * 0.85f), -2250f, dir.Z * (flatRange / TerminalDurationS * 0.85f));
            return new Sa74TrajectorySample(
                burstTarget, endVel, endVel.Normalized, Sa74IcbmPhase.Impact,
                true, true, true, true, 0f, 0f, 1f, burstTarget.Y, endVel.Length, 0f);
        }

        float u = Clamp01(t / TerminalDurationS);
        float drRate0 = 1.25f / TerminalDurationS;
        float drRate1 = 0.72f / TerminalDurationS;
        Hermite(u, TerminalDurationS, 0f, drRate0, 1f, drRate1, out float drFrac, out float drVel);
        Hermite(u, TerminalDurationS, startAlt, -950f, burstTarget.Y, -2350f, out float altM, out float altVel);

        Vec3 pos = new Vec3(launchPos.X + dir.X * (drFrac * flatRange), altM, launchPos.Z + dir.Z * (drFrac * flatRange));
        Vec3 vel = new Vec3(dir.X * (drVel * flatRange), altVel, dir.Z * (drVel * flatRange));
        float speed = vel.Length;
        Vec3 fwd = speed > 0.5f ? vel / speed : new Vec3(0f, -1f, 0f);
        float plasma = SmoothStep(35000f, 14000f, altM) * Clamp01(speed / 1200f);

        return new Sa74TrajectorySample(
            pos, vel, fwd, Sa74IcbmPhase.TerminalReentry,
            true, true, true, true,
            0f, 0f, plasma, altM, speed, TerminalDurationS - t);
    }

    private static void Hermite(float u, float dt, float p0, float v0, float p1, float v1, out float pos, out float vel)
    {
        float u2 = u * u;
        float u3 = u2 * u;
        float h00 = 2f * u3 - 3f * u2 + 1f;
        float h10 = u3 - 2f * u2 + u;
        float h01 = -2f * u3 + 3f * u2;
        float h11 = u3 - u2;
        pos = h00 * p0 + h10 * (dt * v0) + h01 * p1 + h11 * (dt * v1);

        float dh00 = (6f * u2 - 6f * u) / dt;
        float dh10 = 3f * u2 - 4f * u + 1f;
        float dh01 = (-6f * u2 + 6f * u) / dt;
        float dh11 = 3f * u2 - 2f * u;
        vel = dh00 * p0 + dh10 * v0 + dh01 * p1 + dh11 * v1;
    }
}
