using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Pure math for water-surface spray, hovering rotor/VTOL downwash over oceans and lakes, water-impact canopy splash
/// impulses, canopy tier capability budgets, and high-G apparent droplet gravity.
/// </summary>
internal static class WaterSplashMath
{
    private const float GravityMps2 = 9.81f;

    /// <summary>
    /// Determines whether an aircraft is flying over open water (ocean or inland WaterBlock lake) rather than land, a
    /// coastal runway, or a carrier deck, accounting for Nuclear Option's fuselage belly offset (<c>definition.spawnOffset.y</c>)
    /// that <c>Aircraft.CheckRadarAlt()</c> subtracts from height above surface.
    /// </summary>
    internal static bool IsOverOpenWater(float waterHeightM, float spawnOffsetY, float radarAltM, float maxHeightM,
        out float bellyHeightM)
    {
        bellyHeightM = 0f;
        if (!Scalar.IsFinite(waterHeightM) || !Scalar.IsFinite(radarAltM) || !Scalar.IsFinite(maxHeightM))
            return false;
        float offset = Scalar.IsFinite(spawnOffsetY) && spawnOffsetY > 0f ? spawnOffsetY : 0f;
        bellyHeightM = waterHeightM - offset;
        if (bellyHeightM < -1.5f || bellyHeightM >= maxHeightM) return false;
        return radarAltM >= bellyHeightM - 1.5f;
    }

    /// <summary>Aerodynamic sea/lake-skim spray intensity in [0, 1] for low, fast flight over water.</summary>
    internal static float SeaSkimIntensity(float heightAboveWaterM, float speedMps, float craftRadiusM)
    {
        if (!Scalar.IsFinite(heightAboveWaterM) || !Scalar.IsFinite(speedMps) || !Scalar.IsFinite(craftRadiusM))
            return 0f;
        if (heightAboveWaterM < -0.5f || speedMps < 15f) return 0f;
        float ceiling = Math.Max(26f, Math.Max(craftRadiusM, 5f) * 2.5f);
        if (heightAboveWaterM >= ceiling) return 0f;
        float h = 1f - Scalar.SmoothStep(3.5f, ceiling, heightAboveWaterM);
        float s = Scalar.SmoothStep(15f, 95f, speedMps);
        return Scalar.Clamp01(h * s);
    }

    /// <summary>
    /// Hovering / slow-flight rotor and VTOL downwash spray intensity in [0, 1] over ocean or inland lakes
    /// (fills the 0..55 m/s band seamlessly into <see cref="SeaSkimIntensity"/>).
    /// </summary>
    internal static float HoverDownwashIntensity(float heightAboveWaterM, float speedMps, float craftRadiusM, bool poweredAirborne)
    {
        if (!poweredAirborne || !Scalar.IsFinite(heightAboveWaterM) || !Scalar.IsFinite(speedMps) || !Scalar.IsFinite(craftRadiusM))
            return 0f;
        if (heightAboveWaterM < 0.35f || speedMps > 60f) return 0f;
        float ceiling = Math.Max(28f, Math.Max(craftRadiusM, 5f) * 2.6f);
        if (heightAboveWaterM >= ceiling) return 0f;
        float h = 1f - Scalar.SmoothStep(2.0f, ceiling, heightAboveWaterM);
        float slow = 1f - Scalar.SmoothStep(18f, 58f, Math.Max(0f, speedMps));
        return Scalar.Clamp01(h * slow);
    }

    /// <summary>
    /// Instantaneous splash drive in [0, 1] for cockpit canopy droplets (uploaded as <c>_Splash</c> in CanopyDroplets.shader),
    /// combining ultra-low sea/lake skim mist, hovering rotor/VTOL wash recirculation, and nearby water-impact splashes.
    /// </summary>
    internal static float CanopySplashDrive(float heightAboveWaterM, float speedMps, float craftRadiusM,
        bool poweredAirborne, bool overWater, float impactBurst01)
    {
        float impact = Scalar.IsFinite(impactBurst01) ? Scalar.Clamp01(impactBurst01) : 0f;
        if (!overWater || !Scalar.IsFinite(heightAboveWaterM) || !Scalar.IsFinite(speedMps))
            return impact;

        // Low-altitude sea/lake skim throws dense rooster-tail mist and wave-crest spray onto the windscreen (< 24 m).
        float skimCeiling = Math.Max(24f, Math.Max(craftRadiusM, 5f) * 2.1f);
        float skimHeight = 1f - Scalar.SmoothStep(2.5f, skimCeiling, heightAboveWaterM);
        float skimSpeed = Scalar.SmoothStep(18f, 105f, Math.Max(0f, speedMps));
        float skimSplash = heightAboveWaterM >= -0.5f && heightAboveWaterM < skimCeiling
            ? skimHeight * skimSpeed * 0.88f
            : 0f;

        // Hovering rotor/VTOL downwash recirculates a spray halo straight across the canopy glass.
        float hover = HoverDownwashIntensity(heightAboveWaterM, speedMps, craftRadiusM, poweredAirborne) * 0.78f;
        return Scalar.Clamp01(Math.Max(impact, Math.Max(skimSplash, hover)));
    }

    /// <summary>
    /// Evaluates the canopy splash burst impulse in [0, 1] from an ordnance detonation or aircraft crash into water.
    /// </summary>
    internal static float ImpactSplashImpulse(float horizontalDistM, float yieldOrScale, float cockpitHeightAboveWaterM)
    {
        if (!Scalar.IsFinite(horizontalDistM) || !Scalar.IsFinite(yieldOrScale) || !Scalar.IsFinite(cockpitHeightAboveWaterM))
            return 0f;
        if (horizontalDistM < 0f || cockpitHeightAboveWaterM < -1f) return 0f;
        float cubeRoot = (float)Math.Pow(Math.Max(1.0, yieldOrScale), 1.0 / 3.0);
        float reachM = Scalar.Clamp(60f + 24f * cubeRoot, 65f, 480f);
        float ceilingM = Scalar.Clamp(32f + 13f * cubeRoot, 35f, 240f);
        if (horizontalDistM >= reachM || cockpitHeightAboveWaterM >= ceilingM) return 0f;
        float radial = 1f - Scalar.SmoothStep(reachM * 0.12f, reachM, horizontalDistM);
        float vertical = 1f - Scalar.SmoothStep(ceilingM * 0.15f, ceilingM, Math.Max(0f, cockpitHeightAboveWaterM));
        return Scalar.Clamp01(radial * vertical);
    }

    /// <summary>Smoothly decays transient water-impact canopy splash burst over ~1.5 s.</summary>
    internal static float DecaySplashPulse(float current, float dt)
    {
        if (!Scalar.IsFinite(current) || current <= 0.0005f) return 0f;
        float step = Scalar.IsFinite(dt) && dt > 0f ? Math.Min(dt, 0.25f) : 0f;
        float next = current * (float)Math.Exp(-step * 1.35);
        return next < 0.001f ? 0f : Scalar.Clamp01(next);
    }

    /// <summary>Maximum droplet simulation substeps per 30 Hz step for the active visual tier.</summary>
    internal static int CanopySubstepCap(byte canopyTier) =>
        canopyTier <= 0 ? 0 : canopyTier == 1 ? 1 : canopyTier == 2 ? 2 : 3;

    /// <summary>Whether the half-resolution exterior scene-copy RT should be allocated for canopy refraction.</summary>
    internal static bool UseSceneRefraction(byte canopyTier, bool pipelineSupportsOpaque) =>
        canopyTier >= 2 && pipelineSupportsOpaque;

    /// <summary>
    /// Computes the apparent downward acceleration vector (in g units) acting on canopy droplets; at High+ tiers
    /// includes smoothed aircraft manoeuvre acceleration so high-G turns pull droplets across the glass.
    /// </summary>
    internal static void ApparentGravity(float accelX, float accelY, float accelZ, bool highGEnabled,
        out float gx, out float gy, out float gz)
    {
        if (!highGEnabled || !Scalar.IsFinite(accelX) || !Scalar.IsFinite(accelY) || !Scalar.IsFinite(accelZ))
        {
            gx = 0f;
            gy = -1f;
            gz = 0f;
            return;
        }
        float ax = Scalar.Clamp(accelX, -60f, 60f);
        float ay = Scalar.Clamp(accelY, -60f, 60f);
        float az = Scalar.Clamp(accelZ, -60f, 60f);
        gx = -ax / GravityMps2;
        gy = (-GravityMps2 - ay) / GravityMps2;
        gz = -az / GravityMps2;
        float mag = (float)Math.Sqrt((double)gx * gx + (double)gy * gy + (double)gz * gz);
        const float maxG = 3.2f;
        if (mag > maxG)
        {
            float s = maxG / mag;
            gx *= s;
            gy *= s;
            gz *= s;
        }
    }

    /// <summary>
    /// Advances exposure-integrated in-cloud canopy condensation in [0, 1]: builds smoothly as the aircraft punches
    /// through cloud density (faster at higher ram speed) and evaporates cleanly after breakout into sunlit dry air.
    /// </summary>
    internal static float AdvanceCloudCondensation(float current, float cloudDensity01, float speedMps, float sunlight01, float dt)
    {
        float cur = Scalar.IsFinite(current) ? Scalar.Clamp01(current) : 0f;
        float step = Scalar.IsFinite(dt) && dt > 0f ? Math.Min(dt, 0.25f) : 0f;
        if (step <= 0f) return cur;

        float density = Scalar.IsFinite(cloudDensity01) ? Scalar.Clamp01(cloudDensity01) : 0f;
        float speed = Scalar.IsFinite(speedMps) && speedMps > 0f ? speedMps : 0f;
        float sun = Scalar.IsFinite(sunlight01) ? Scalar.Clamp01(sunlight01) : 0f;

        float inCloud = Scalar.SmoothStep(0.05f, 0.55f, density);
        if (inCloud > 0.001f)
        {
            float ramBoost = 0.68f + 0.32f * Scalar.SmoothStep(20f, 160f, speed);
            float target = Scalar.Clamp01(inCloud * ramBoost);
            if (target >= cur)
            {
                float buildRate = 0.38f + 0.42f * inCloud;
                return Scalar.Clamp01(cur + (target - cur) * (1f - (float)Math.Exp(-step * buildRate)));
            }
        }

        // Smooth breakout clearing: warm sunlight + high slipstream evaporate condensation without abrupt pop.
        float clearRate = 0.11f + 0.17f * sun + 0.20f * Scalar.SmoothStep(30f, 220f, speed);
        float next = cur * (float)Math.Exp(-step * clearRate);
        return next < 0.0015f ? 0f : Scalar.Clamp01(next);
    }

    /// <summary>
    /// Computes strictly peripheral canopy rim frost target in [0, 0.65] from ambient temperature, in-cloud moisture,
    /// high altitude cold-soak, and recent liquid exposure (center sightline stays clear in CanopyRain.shader).
    /// </summary>
    internal static float CloudPerimeterFrostTarget(float temperatureC, float cloudCondensation01, float altitudeM, float recentLiquid01)
    {
        if (!Scalar.IsFinite(temperatureC)) return 0f;
        float coldCloud = Scalar.SmoothStep(0f, 12f, -temperatureC);
        float moist = Math.Max(
            (Scalar.IsFinite(recentLiquid01) ? Scalar.Clamp01(recentLiquid01) : 0f) * 0.52f,
            (Scalar.IsFinite(cloudCondensation01) ? Scalar.Clamp01(cloudCondensation01) : 0f) * 0.65f);
        float rime = coldCloud * moist;

        float alt = Scalar.IsFinite(altitudeM) && altitudeM > 0f ? altitudeM : 0f;
        float highAltCold = Scalar.SmoothStep(12f, 38f, -temperatureC) * Scalar.SmoothStep(4500f, 10500f, alt) * 0.42f;
        return Scalar.Clamp(Math.Max(rime, highAltCold), 0f, 0.65f);
    }

    /// <summary>
    /// Drive in [0, 1] for peripheral high-speed in-cloud vapor wisps whipping past the cockpit canopy (Balanced+).
    /// </summary>
    internal static float CloudWispDrive(float cloudDensity01, float apparentSpeedMps, byte canopyTier)
    {
        if (canopyTier < 2 || !Scalar.IsFinite(cloudDensity01) || !Scalar.IsFinite(apparentSpeedMps)) return 0f;
        if (cloudDensity01 <= 0.08f || apparentSpeedMps <= 30f) return 0f;
        float dens = Scalar.SmoothStep(0.08f, 0.60f, Scalar.Clamp01(cloudDensity01));
        float spd = Scalar.SmoothStep(30f, 175f, apparentSpeedMps);
        return Scalar.Clamp01(dens * spd);
    }

    /// <summary>Photosensitivity-safe canopy lightning glint strength in [0, 1].</summary>
    internal static float CanopyFlashGlint(float stormFlash01, bool reducedFlashes) =>
        reducedFlashes || !Scalar.IsFinite(stormFlash01) ? 0f : Scalar.Clamp01(stormFlash01);
}
