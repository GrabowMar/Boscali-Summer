using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Pure rules for land-surface wakes (low-pass dust/snow wake, hovering rotor/VTOL ground-blast wash,
/// runway wetness/spray/touchdown smoke), coastal humidity condensation floor, and minor combat impact/spark culling.
/// </summary>
internal static class SurfaceWakeMath
{
    internal const float FastWakeMinSpeedMps = 55f;
    internal const float HoverMaxSpeedMps = 46f;

    internal static float LowPassDustIntensity(float speedMps, float aglM, float aircraftRadiusM)
    {
        float speed = FiniteNonNegative(speedMps);
        float agl = FiniteNonNegative(aglM);
        float radius = Scalar.Clamp(FiniteNonNegative(aircraftRadiusM), 3f, 45f);
        float ceiling = 10f + radius * 2f;
        if (speed < FastWakeMinSpeedMps || agl >= ceiling) return 0f;
        float speedFactor = Scalar.Clamp01((speed - FastWakeMinSpeedMps) / 115f);
        float altFactor = Scalar.Clamp01(1f - agl / ceiling);
        return speedFactor * altFactor;
    }

    /// <summary>
    /// Computes radial downwash dust intensity under hovering helicopters or VTOL aircraft near land.
    /// Peaks in low hover (AGL 1..14 m) and transitions smoothly out as forward speed increases past ~35 m/s.
    /// </summary>
    internal static float HoverWashIntensity(float aglM, float speedMps, float rotorRadiusM, float rpmRatio, float thrustFraction)
    {
        float agl = FiniteNonNegative(aglM);
        float speed = FiniteNonNegative(speedMps);
        float r = Scalar.Clamp(FiniteNonNegative(rotorRadiusM), 3.5f, 18f);
        float rpm = Scalar.Clamp01(Finite(rpmRatio));
        float thrust = Scalar.Clamp01(Finite(thrustFraction));

        float ceiling = System.Math.Max(14f, r * 3.1f);
        if (agl >= ceiling || speed >= HoverMaxSpeedMps || rpm < 0.35f) return 0f;

        float altFactor = 1f - Scalar.SmoothStep(2f, ceiling, agl);
        float speedFade = 1f - Scalar.SmoothStep(18f, HoverMaxSpeedMps, speed);
        float powerFactor = Scalar.SmoothStep(0.35f, 0.90f, rpm) * (0.45f + 0.55f * thrust);
        return Scalar.Clamp01(altFactor * speedFade * powerFactor);
    }

    /// <summary>
    /// Provides a realistic maritime/coastal atmospheric humidity baseline near sea level so high-G turns
    /// and Mach cones still form crisp aerodynamic condensation on clear days (fixing clear-map zero vapor),
    /// while tapering naturally with altitude.
    /// </summary>
    internal static float EffectiveVapourHumidity(float weatherHumidity01, float altitudeM)
    {
        float h = Scalar.Clamp01(Finite(weatherHumidity01));
        float alt = FiniteNonNegative(altitudeM);
        // Coastal Boscali air holds ~0.54 RH near sea level, drying toward ~0.18 by 8.5 km.
        float coastalFloor = 0.18f + 0.36f * (1f - Scalar.SmoothStep(0f, 8500f, alt));
        return System.Math.Max(h, coastalFloor);
    }

    /// <summary>
    /// Returns the cull range in meters for a vanilla PrefabEffect impact, or 0 to never distance-cull
    /// major explosions (nukes, bombs, fuel depots, shockwaves).
    /// </summary>
    internal static float ImpactCullRange(float profileImpactCullM, bool isLargeExplosion)
    {
        if (isLargeExplosion) return 0f;
        return FiniteNonNegative(profileImpactCullM);
    }

    internal static bool IsMajorExplosionName(string effectName)
    {
        if (string.IsNullOrEmpty(effectName)) return false;
        return ContainsIgnoreCase(effectName, "nuke")
            || ContainsIgnoreCase(effectName, "nuclear")
            || ContainsIgnoreCase(effectName, "mushroom")
            || ContainsIgnoreCase(effectName, "shockwave")
            || ContainsIgnoreCase(effectName, "bomb")
            || ContainsIgnoreCase(effectName, "fuel")
            || ContainsIgnoreCase(effectName, "large")
            || ContainsIgnoreCase(effectName, "huge")
            || ContainsIgnoreCase(effectName, "missile")
            || ContainsIgnoreCase(effectName, "wreck");
    }

    internal static int ArmorSparkCount(float distM, float maxRangeM, float particleScale)
    {
        float range = FiniteNonNegative(maxRangeM);
        float d = FiniteNonNegative(distM);
        if (range <= 1f || d >= range) return 0;
        float falloff = 1f - Scalar.SmoothStep(range * 0.25f, range, d);
        float scale = Scalar.Clamp(Finite(particleScale), 0.35f, 1.25f);
        int count = (int)System.Math.Round((3f + 7f * falloff) * scale);
        return count < 0 ? 0 : count > 12 ? 12 : count;
    }

    private static bool ContainsIgnoreCase(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static float Finite(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    private static float FiniteNonNegative(float v) => float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? 0f : v;
}

internal static class RunwaySurfaceMath
{
    public static float AdvanceWetness(float current, float rain01, float dt)
    {
        float from = Scalar.Clamp01(current);
        float target = Scalar.Clamp01(rain01);
        float step = System.Math.Max(0f, dt) / (target > from ? 30f : 150f);
        return target > from ? System.Math.Min(target, from + step) : System.Math.Max(target, from - step);
    }

    public static float SprayStrength(float speedMps, float agl, float wetness)
    {
        if (wetness <= 0.08f || speedMps < 14f || agl > 2.2f) return 0f;
        float speed = Scalar.SmoothStep(14f, 85f, speedMps);
        float ground = 1f - Scalar.SmoothStep(0.6f, 2.2f, agl);
        return Scalar.Clamp01(speed * ground * Scalar.Clamp01(wetness));
    }

    public static float TouchdownIntensity(float sinkMps, float speedMps)
    {
        if (speedMps < 15f) return 0f;
        float impact = Scalar.SmoothStep(0.4f, 6.5f, System.Math.Abs(sinkMps));
        float roll = Scalar.SmoothStep(15f, 65f, speedMps);
        return Scalar.Clamp01((0.35f + 0.65f * impact) * roll);
    }
}

/// <summary>
/// Pure game-free atmospheric rules for cockpit lighting scatter, storm/cloud MFD readability boost,
/// peripheral visor moisture mist &amp; high-altitude frost, visor optical tint/coating harmony, and
/// in-cloud vapour humidity saturation + cloud-breakout carry.
/// </summary>
internal static class CockpitAtmosphereMath
{
    /// <summary>
    /// Computes storm/overcast cockpit gloom in [0, 1] from cloud shade, precipitation, and local cloud density.
    /// </summary>
    public static float OvercastGloom(float cloudShade01, float precipitation01, float cloudDensity01)
    {
        float shade = Scalar.Clamp01(Finite(cloudShade01));
        float precip = Scalar.Clamp01(Finite(precipitation01));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float storm = System.Math.Max(shade, precip * 0.90f);
        return Scalar.Clamp01(storm * (0.60f + 0.40f * cloud));
    }

    /// <summary>
    /// Evaluates directional/omnidirectional atmospheric cockpit bounce lighting (reusing the cockpit flash
    /// point light when no blast/lightning pulse is active): soft silver-white diffused scatter inside sunlit
    /// clouds, brooding suppression inside dark storm bellies, warm golden-hour directional sun bounce, and
    /// subtle afterburner rear warmth in dark air. Capped strictly &lt;= 0.34 so gauges/HUD never wash out.
    /// </summary>
    public static void EvaluateCockpitScatter(
        float sunHeight,
        float ambient01,
        float cloudDensity01,
        float cloudShade01,
        float precipitation01,
        float directTrans01,
        float sunFacing01,
        float afterburner01,
        out float intensity,
        out float r,
        out float g,
        out float b,
        out float overcastGloom,
        out float cloudWeight)
    {
        float sh = Scalar.Clamp(Finite(sunHeight), -1f, 1f);
        float amb = Scalar.Clamp01(Finite(ambient01));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float trans = Scalar.Clamp01(Finite(directTrans01));
        float facing = Scalar.Clamp01(Finite(sunFacing01));
        float ab = Scalar.Clamp01(Finite(afterburner01));

        overcastGloom = OvercastGloom(cloudShade01, precipitation01, cloud);
        float daylight = Scalar.SmoothStep(-0.04f, 0.16f, sh) * (0.25f + 0.75f * amb);

        // 1. Inside sunlit clouds: omnidirectional cool silver-white scatter bathes the cockpit interior.
        // Heavy dark storm bellies attenuate bright white scatter so storm mood stays dramatic.
        float cloudEnter = Scalar.SmoothStep(0.04f, 0.55f, cloud);
        float stormDamp = 1f - 0.72f * Scalar.SmoothStep(0.35f, 0.92f, overcastGloom);
        float cloudInt = 0.28f * cloudEnter * daylight * stormDamp;

        // 2. Golden-hour / low-sun directional warm bounce through the canopy when direct sun shines in.
        float golden = Scalar.SmoothStep(-0.01f, 0.08f, sh) * (1f - Scalar.SmoothStep(0.16f, 0.36f, sh));
        float sunInt = 0.19f * golden * trans * (1f - cloudEnter * 0.75f) * (0.45f + 0.55f * facing);

        // 3. Subtle warm rear-canopy tint under full afterburner in dark/stormy air.
        float abInt = 0.06f * ab * (1f - 0.65f * amb * (1f - overcastGloom));

        float total = cloudInt + sunInt + abInt;
        if (total <= 0.002f)
        {
            intensity = 0f;
            r = g = b = 1f;
            cloudWeight = 0f;
            return;
        }

        float inv = 1f / total;
        r = (cloudInt * 0.86f + sunInt * 1.00f + abInt * 1.00f) * inv;
        g = (cloudInt * 0.92f + sunInt * 0.72f + abInt * 0.56f) * inv;
        b = (cloudInt * 1.00f + sunInt * 0.40f + abInt * 0.24f) * inv;
        intensity = Scalar.Clamp(total, 0f, 0.34f);
        cloudWeight = Scalar.Clamp01(cloudInt * inv);
    }

    /// <summary>
    /// Computes storm-aware in-cloud lightning cockpit bounce multiplier (1.0 in clear air, rising up to ~1.65x
    /// when enveloped inside a storm cell where surrounding droplets diffuse nearby lightning).
    /// </summary>
    public static float StormCloudBounceScale(float cloudDensity01, float cloudShade01)
    {
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float shade = Scalar.Clamp01(Finite(cloudShade01));
        return 1f + 0.45f * cloud + 0.20f * shade;
    }

    /// <summary>
    /// Computes auto-mode cockpit floodlight intensity: rises at dusk/night and lifts subtly under heavy dark
    /// storm ceilings so gauges stay legible without washing out night vision or bright daytime cockpits.
    /// </summary>
    public static float AutoFloodLevel(float night01, float overcastGloom01)
    {
        float night = Scalar.Clamp01(Finite(night01));
        float gloom = Scalar.Clamp01(Finite(overcastGloom01));
        float stormFloor = 0.28f * Scalar.SmoothStep(0.35f, 0.90f, gloom);
        return Scalar.Clamp01(System.Math.Max(night, stormFloor));
    }

    /// <summary>
    /// Computes MFD glow boost in [1.0, 1.15]: boosts cockpit display readability at night AND inside/under
    /// brooding storm clouds where ambient light drops.
    /// </summary>
    public static float MfdGlowBoost(float ambient01, float overcastGloom01, float cloudDensity01)
    {
        float amb = Scalar.Clamp01(Finite(ambient01));
        float gloom = Scalar.Clamp01(Finite(overcastGloom01));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float effectiveBright = Scalar.Clamp01(amb * (1f - 0.52f * gloom) * (1f - 0.14f * cloud * gloom));
        return Scalar.Clamp(1f + 0.15f * (1f - effectiveBright), 1f, 1.15f);
    }

    /// <summary>
    /// Computes target peripheral visor mist/frost intensity in [0, 0.58] (rendered strictly through the
    /// peripheral VisorMask G-channel so the center HUD/gunsight remains 100% clear):
    /// combines in-cloud/rain moisture mist with high-altitude sub-zero cold rim frost.
    /// </summary>
    public static float VisorAtmosphericMistTarget(
        float cloudDensity01,
        float precipitation01,
        float temperatureC,
        bool temperatureKnown,
        float altitudeM,
        float airspeedMps)
    {
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float precip = Scalar.Clamp01(Finite(precipitation01));
        float alt = FiniteNonNegative(altitudeM);
        float temp = temperatureKnown && Scalar.IsFinite(temperatureC)
            ? temperatureC
            : 15f - 0.0065f * alt;

        // 1. In-cloud / rain peripheral moisture mist halo (subtle, clears cleanly outside cloud).
        float wetInput = System.Math.Max(Scalar.SmoothStep(0.05f, 0.65f, cloud), precip * 0.55f);
        float mist = 0.38f * wetInput;

        // 2. High-altitude / cold-cloud peripheral frost rim (begins gently below -2 C, stronger in cold wet clouds).
        float cold = Scalar.SmoothStep(-2f, -32f, temp);
        float moistureBoost = 0.55f + 0.45f * System.Math.Max(wetInput, Scalar.SmoothStep(5500f, 13000f, alt));
        float frost = 0.44f * cold * moistureBoost;

        // High-speed aerodynamic ram-air heating subtly trims extreme low-alt mist without erasing cold high-alt frost.
        float speed = FiniteNonNegative(airspeedMps);
        float dryShear = 1f - 0.18f * Scalar.SmoothStep(240f, 440f, speed) * (1f - cold);

        return Scalar.Clamp(System.Math.Max(mist, frost) * dryShear + 0.22f * System.Math.Min(mist, frost), 0f, 0.58f);
    }

    /// <summary>
    /// Smoothly steps accumulated peripheral visor mist/frost: builds over ~1.8 s on cloud/cold entry and
    /// clears smoothly over ~2.4 s (faster in bright sunlight) after cloud breakout.
    /// </summary>
    public static float StepAtmosphericMist(float current, float target, float dt, float directSunTrans01)
    {
        float cur = Scalar.Clamp01(Finite(current));
        float tgt = Scalar.Clamp01(Finite(target));
        float delta = FiniteNonNegative(dt);
        if (delta <= 0f) return cur;
        float sunClear = 1f + 0.55f * Scalar.Clamp01(Finite(directSunTrans01));
        float tau = tgt > cur ? 1.85f : 2.60f / sunClear;
        float alpha = 1f - (float)System.Math.Exp(-delta / tau);
        float next = cur + (tgt - cur) * alpha;
        return next < 0.002f && tgt <= 0.002f ? 0f : Scalar.Clamp01(next);
    }

    /// <summary>
    /// Evaluates optical visor coating reflection strength [0.65..1.55] and atmospheric tint color for
    /// VisorOverlay.shader: crisp warm bronze glint in direct golden sun, luminous silver-blue Fresnel
    /// scatter inside sunlit clouds, and cool restrained slate in heavy storm overcast.
    /// </summary>
    public static void EvaluateVisorOptics(
        float sunHeight,
        float sunFacing01,
        float directTrans01,
        float cloudDensity01,
        float overcastGloom01,
        float light01,
        out float reflectStrength,
        out float tintR,
        out float tintG,
        out float tintB)
    {
        float sh = Scalar.Clamp(Finite(sunHeight), -1f, 1f);
        float facing = Scalar.Clamp01(Finite(sunFacing01));
        float trans = Scalar.Clamp01(Finite(directTrans01));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float gloom = Scalar.Clamp01(Finite(overcastGloom01));
        float light = Scalar.Clamp01(Finite(light01));

        float golden = Scalar.SmoothStep(-0.02f, 0.08f, sh) * (1f - Scalar.SmoothStep(0.16f, 0.36f, sh)) * trans;
        float coolMix = Scalar.Clamp01(System.Math.Max(gloom * 0.85f, cloud * 0.65f) * (1f - golden * 0.5f));

        reflectStrength = Scalar.Clamp(
            0.88f + 0.42f * facing * trans + 0.28f * cloud * light * (1f - 0.65f * gloom) - 0.22f * gloom,
            0.65f, 1.55f);

        // Warm golden bronze -> neutral smoky optical tint -> cool storm/cloud steel tint.
        float baseR = 0.29f + 0.06f * golden;
        float baseG = 0.26f + 0.02f * golden;
        float baseB = 0.21f - 0.04f * golden;
        tintR = baseR + (0.22f - baseR) * coolMix;
        tintG = baseG + (0.26f - baseG) * coolMix;
        tintB = baseB + (0.33f - baseB) * coolMix;
    }

    /// <summary>
    /// Tracks lingering humid cloud air after an aircraft pierces or exits a cloud deck (~2.6 s exponential decay),
    /// allowing wingtip &amp; LEX condensation ribbons to flare dramatically in bright sunlight on cloud breakout.
    /// </summary>
    public static float StepCloudHumidityCarry(float currentCarry, float cloudDensity01, float dt)
    {
        float cur = Scalar.Clamp01(Finite(currentCarry));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float delta = FiniteNonNegative(dt);
        float instant = Scalar.SmoothStep(0.04f, 0.38f, cloud);
        if (instant >= cur) return instant;
        if (delta <= 0f) return cur;
        float decayed = cur * (float)System.Math.Exp(-delta / 2.6f);
        return decayed < 0.005f ? 0f : decayed;
    }

    /// <summary>
    /// Combines ambient weather humidity, snapshot condensation, live cloud density, and cloud-exit carry
    /// so aircraft skimming or breaking out of humid cloud decks receive near-saturated air for Vapour.
    /// </summary>
    public static float InCloudVapourHumidity(float baseHumidity01, float condensation01, float cloudDensity01, float cloudCarry01)
    {
        float h = Scalar.Clamp01(Finite(baseHumidity01));
        float cond = Scalar.Clamp01(Finite(condensation01));
        float cloud = Scalar.Clamp01(Finite(cloudDensity01));
        float carry = Scalar.Clamp01(Finite(cloudCarry01));
        float inCloud = 0.96f * Scalar.SmoothStep(0.03f, 0.32f, cloud);
        float breakout = 0.90f * carry;
        float peak = System.Math.Max(System.Math.Max(h, cond), System.Math.Max(inCloud, breakout));
        return Scalar.Clamp01(peak);
    }

    private static float Finite(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
    private static float FiniteNonNegative(float v) => float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? 0f : v;
}
