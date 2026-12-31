using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// Atmospheric inputs for the filmic colour grade: sun elevation, cloud shade, liquid precipitation, camera altitude
/// and instantaneous lightning flash strength. Pure value type (game-free).
/// </summary>
internal readonly struct CinematicAtmosphere
{
    internal readonly bool Valid;
    internal readonly float SunHeight, CloudShade, Precipitation, Altitude, StormFlash01;
    internal readonly float CloudDensity, DirectTransmission, BreakoutPulse01;

    internal CinematicAtmosphere(float sunHeight, float cloudShade, float precipitation, float altitude,
        float stormFlash01 = 0f, float cloudDensity = 0f, float directTransmission = 1f, float breakoutPulse01 = 0f)
    {
        Valid = true;
        SunHeight = Finite(sunHeight, 1f, -1f, 1f);
        CloudShade = Finite(cloudShade, 0f, 0f, 1f);
        Precipitation = Finite(precipitation, 0f, 0f, 1f);
        Altitude = Finite(altitude, 0f, 0f, 200000f);
        StormFlash01 = Finite(stormFlash01, 0f, 0f, 1f);
        CloudDensity = Finite(cloudDensity, 0f, 0f, 1f);
        DirectTransmission = Finite(directTransmission, 1f, 0f, 1f);
        BreakoutPulse01 = Finite(breakoutPulse01, 0f, 0f, 1f);
    }

    private static float Finite(float value, float fallback, float min, float max) =>
        Scalar.IsFinite(value) ? Scalar.Clamp(value, min, max) : fallback;
}

/// <summary>
/// Pure game-free in-cloud optical scatter, sun-shadow softening, enveloping fog tint, and diffused Sun-in-Cloud
/// Mie halo state evaluated from live weather density, transmission, overcast, sun elevation, and storm flashes.
/// </summary>
internal readonly struct InCloudOpticalState
{
    public readonly float Immersion01;
    public readonly float DirectSunScale;
    public readonly float AmbientScatterBoost;
    public readonly float InCloudFogDensity;
    public readonly float FogBlend01;
    public readonly float FogTintR, FogTintG, FogTintB;
    public readonly float SunMieHalo01;
    public readonly float InCloudFlashLift01;

    public InCloudOpticalState(float immersion01, float directSunScale, float ambientScatterBoost,
        float inCloudFogDensity, float fogBlend01, float fogTintR, float fogTintG, float fogTintB,
        float sunMieHalo01, float inCloudFlashLift01)
    {
        Immersion01 = immersion01;
        DirectSunScale = directSunScale;
        AmbientScatterBoost = ambientScatterBoost;
        InCloudFogDensity = inCloudFogDensity;
        FogBlend01 = fogBlend01;
        FogTintR = fogTintR;
        FogTintG = fogTintG;
        FogTintB = fogTintB;
        SunMieHalo01 = sunMieHalo01;
        InCloudFlashLift01 = inCloudFlashLift01;
    }
}

/// <summary>
/// Fast per-frame dynamic flight and combat cues (high-G load, wet afterburner, blast/lightning flash, Mach speed).
/// All cues stay subtle and never compromise HUD/MFD readability.
/// </summary>
internal readonly struct CinematicFlightCues
{
    internal readonly float GForce;
    internal readonly float Afterburner01;
    internal readonly float ExplosionFlash01;
    internal readonly float StormFlash01;
    internal readonly float Mach;
    internal readonly bool IsCockpit;
    internal readonly bool ReducedFlashes;

    internal CinematicFlightCues(float gForce, float afterburner01, float explosionFlash01,
        float stormFlash01, float mach, bool isCockpit, bool reducedFlashes)
    {
        GForce = Scalar.IsFinite(gForce) ? Scalar.Clamp(gForce, -6f, 15f) : 1f;
        Afterburner01 = Scalar.IsFinite(afterburner01) ? Scalar.Clamp01(afterburner01) : 0f;
        ExplosionFlash01 = Scalar.IsFinite(explosionFlash01) ? Scalar.Clamp01(explosionFlash01) : 0f;
        StormFlash01 = Scalar.IsFinite(stormFlash01) ? Scalar.Clamp01(stormFlash01) : 0f;
        Mach = Scalar.IsFinite(mach) ? Scalar.Clamp(mach, 0f, 6f) : 0f;
        IsCockpit = isCockpit;
        ReducedFlashes = reducedFlashes;
    }
}

/// <summary>
/// Optional user display-grade offsets folded into the single unified URP Volume (zero duplicate Volume).
/// </summary>
internal readonly struct CinematicDisplayOffsets
{
    internal readonly bool Enabled;
    internal readonly float Contrast;
    internal readonly float Saturation;
    internal readonly float Temperature;

    internal CinematicDisplayOffsets(bool enabled, float contrast, float saturation, float temperature)
    {
        Enabled = enabled;
        Contrast = Scalar.IsFinite(contrast) ? Scalar.Clamp(contrast, -100f, 100f) : 0f;
        Saturation = Scalar.IsFinite(saturation) ? Scalar.Clamp(saturation, -100f, 100f) : 0f;
        Temperature = Scalar.IsFinite(temperature) ? Scalar.Clamp(temperature, -100f, 100f) : 0f;
    }
}

/// <summary>
/// Complete evaluated URP post-processing frame produced by <see cref="CinematicGradeMath.Evaluate"/>.
/// Consumed directly by the single unified Volume in <c>CinematicPost</c>.
/// </summary>
internal struct CinematicGradeFrame
{
    public bool VolumeEnabled;
    public bool ApplyGrade;
    public bool ApplyAcesTonemapping;
    public float Strength;
    public float Overcast;
    public float GoldenAir;
    public float BlueHour;
    public float Night;
    public float HighAlt;

    // Split toning (0..1 sRGB-style UI colour values)
    public float ShadowR, ShadowG, ShadowB;
    public float HighlightR, HighlightG, HighlightB;
    public float SplitBalance;

    // Shadows / Midtones / Highlights wheels (rgb, lift/offset w)
    public float SmhShadowR, SmhShadowG, SmhShadowB, SmhShadowW;
    public float SmhMidW;
    public float SmhHighW;

    // Lift / Gamma / Gain
    public float GammaW;
    public float GainR, GainG, GainB, GainW;

    // ColorAdjustments & WhiteBalance & ChannelMixer
    public bool OverrideContrast;
    public float Contrast;
    public bool OverridePostExposure;
    public float PostExposureDelta;
    public bool OverrideWhiteBalance;
    public float Temperature;
    public float Tint;
    public bool OverrideSaturationMixer;
    public float SaturationScale;

    // ColorCurves
    public bool UseColorCurves;
    public float CurveAmount;
    public float CurveOvercast;

    // Bloom (also clamps vanilla Bloom at T0/T1 for GPU savings)
    public bool OverrideBloom;
    public bool BloomDownscaleQuarter;
    public int BloomMaxIterations;
    public bool BloomHighQuality;
    public bool OverrideBloomLook;
    public float BloomIntensity;
    public float BloomThreshold;
    public float BloomScatter;
    public float BloomTintR, BloomTintG, BloomTintB;

    // Vignette (GLOC-safe: yields whenever vanilla GLOC tunnel vision is active)
    public bool OverrideVignette;
    public float VignetteIntensity;
    public float VignetteSmoothness;
    public float VignetteColorR, VignetteColorG, VignetteColorB;

    // Film grain (Cinematic tier only, ultra-fine dark-weighted)
    public bool OverrideGrain;
    public float GrainIntensity;
    public float GrainResponse;
}

/// <summary>
/// Pure game-free colour grading, bloom budgeting, GLOC-safe vignette and dynamic flight-cue math.
/// Aims for an Arma 3 + Ace Combat 8 filmic palette: crisp warm/cool shadow-highlight separation,
/// vibrant golden-hour and blue-hour horizons, slate-blue storm drama (never crushed muddy brown),
/// smooth night-bloom damping against vanilla's 0.03 ambient cliff, and zero HUD/MFD readability loss.
/// </summary>
internal static class CinematicGradeMath
{
    public const float GlocYieldThreshold = 0.43f;
    public const float MaxVignetteIntensity = 0.42f;
    public const float MaxFilmGrain = 0.06f;

    /// <summary>
    /// Evaluates the full post-FX frame from the active <see cref="VisualProfile"/>, optional legacy override,
    /// atmospheric snapshot, dynamic flight cues, and current native Volume baselines.
    /// </summary>
    public static CinematicGradeFrame Evaluate(
        in VisualProfile profile,
        bool? legacyCinematicOverride,
        in CinematicAtmosphere atmosphere,
        in CinematicFlightCues cues,
        in CinematicDisplayOffsets display,
        float nativeBloomIntensity,
        float nativeBloomThreshold,
        float nativeBloomScatter,
        bool nativeBloomActive,
        float nativeExposureEv,
        float nativeLevelVignette,
        float nativeLevelVignetteSmoothness,
        float nativeGlocVignette,
        float nativeGrainIntensity,
        float nuclearYield01 = 0f)
    {
        var f = new CinematicGradeFrame();

        // Determine effective cinematic grade enablement & strength.
        bool gradeOn = legacyCinematicOverride.HasValue
            ? legacyCinematicOverride.Value
            : profile.CinematicEnabled;
        float strength = gradeOn
            ? (legacyCinematicOverride == true && profile.CinematicStrength <= 0f ? 0.55f : Scalar.Clamp01(profile.CinematicStrength)) * (1f - Scalar.Clamp01(nuclearYield01))
            : 0f;

        // Even at T0 Performance (gradeOff) or legacy override false, we still clamp vanilla Bloom iterations/HQ
        // whenever native Bloom is active and our tier asks for cheaper filtering — direct GPU ms win over vanilla.
        bool clampVanillaBloom = nativeBloomActive && (profile.BloomMaxIterations < 6 || !profile.BloomHighQuality);
        bool wantDisplay = display.Enabled;

        if (!gradeOn && !wantDisplay && !clampVanillaBloom)
        {
            f.VolumeEnabled = false;
            return f;
        }

        f.VolumeEnabled = true;
        f.ApplyGrade = gradeOn && strength > 0.001f;
        f.Strength = strength;

        // --- Atmospheric phase weights ---
        float overcast = 0f, night = 0f, goldenAir = 0f, blueHour = 0f, highAlt = 0f, rain01 = 0f;
        float cloudImmersion = 0f, breakoutPulse = 0f, inCloudFlashLift = 0f;
        if (atmosphere.Valid)
        {
            rain01 = Scalar.Clamp01(atmosphere.Precipitation);
            overcast = Scalar.Clamp01(System.Math.Max(atmosphere.CloudShade, rain01 * 0.90f));
            night = 1f - Scalar.SmoothStep(-0.14f, -0.01f, atmosphere.SunHeight);

            float overcastClear = 1f - Scalar.SmoothStep(0.18f, 0.82f, overcast);
            float golden = Scalar.SmoothStep(-0.04f, 0.07f, atmosphere.SunHeight) *
                (1f - Scalar.SmoothStep(0.14f, 0.34f, atmosphere.SunHeight)) * overcastClear;
            float lowAir = 1f - Scalar.SmoothStep(1800f, 7500f, System.Math.Max(0f, atmosphere.Altitude));
            goldenAir = golden * lowAir;

            // Civil twilight / blue hour: sun just below to barely grazing the horizon.
            blueHour = Scalar.SmoothStep(-0.16f, -0.05f, atmosphere.SunHeight) *
                (1f - Scalar.SmoothStep(-0.01f, 0.07f, atmosphere.SunHeight)) * (1f - overcast * 0.45f);

            highAlt = Scalar.SmoothStep(7000f, 16000f, System.Math.Max(0f, atmosphere.Altitude));

            cloudImmersion = Scalar.SmoothStep(0.04f, 0.58f, atmosphere.CloudDensity);
            breakoutPulse = profile.ReducedFlashes || cues.ReducedFlashes ? 0f : Scalar.Clamp01(atmosphere.BreakoutPulse01);
            if (!profile.ReducedFlashes && !cues.ReducedFlashes)
                inCloudFlashLift = cloudImmersion * Scalar.Clamp01(atmosphere.StormFlash01);
        }

        f.Overcast = overcast;
        f.GoldenAir = goldenAir;
        f.BlueHour = blueHour;
        f.Night = night;
        f.HighAlt = highAlt;

        // --- Dynamic flight impulses (restrained, High+ tiers only, zero motion blur) ---
        bool allowCues = f.ApplyGrade && profile.DynamicFlightCues;
        float gTension = 0f;
        float burnerCue = 0f;
        float flashCue = 0f;
        float machCue = 0f;
        if (allowCues)
        {
            if (cues.IsCockpit)
            {
                float absG = System.Math.Abs(cues.GForce);
                gTension = Scalar.SmoothStep(4.0f, 8.2f, absG);
            }
            burnerCue = Scalar.SmoothStep(0.10f, 1.0f, cues.Afterburner01);
            machCue = Scalar.SmoothStep(0.92f, 1.04f, cues.Mach) * (1f - Scalar.SmoothStep(1.06f, 1.25f, cues.Mach));
            if (!cues.ReducedFlashes && !profile.ReducedFlashes)
            {
                float stormPeak = System.Math.Max(cues.StormFlash01, atmosphere.Valid ? atmosphere.StormFlash01 : 0f);
                flashCue = Scalar.Clamp01(System.Math.Max(cues.ExplosionFlash01 * 0.85f, stormPeak * 0.55f));
            }
        }

        // --- Filmic colour grading ---
        if (f.ApplyGrade)
        {
            f.ApplyAcesTonemapping = true;

            // Shadows: cool steel-blue in clear day/golden hour, deep cobalt in blue hour,
            // crisp slate-blue in storms (NEVER muddy warm brown like old baseline-09b!).
            float shR = Lerp(0.468f, 0.448f, overcast);
            float shG = Lerp(0.488f, 0.484f, overcast);
            float shB = Lerp(0.518f, 0.526f, overcast);

            // Blue hour & high altitude deepen cool shadow poise
            float coolBoost = Scalar.Clamp01(blueHour * 0.85f + highAlt * 0.45f + night * 0.40f);
            shR = Lerp(shR, 0.436f, coolBoost * 0.65f);
            shG = Lerp(shG, 0.476f, coolBoost * 0.50f);
            shB = Lerp(shB, 0.540f, coolBoost * 0.70f);

            // Golden hour keeps crisp cool cobalt-indigo shadows for rich warm-vs-cool contrast
            shR = Lerp(shR, 0.440f, goldenAir * 0.50f);
            shG = Lerp(shG, 0.478f, goldenAir * 0.35f);
            shB = Lerp(shB, 0.534f, goldenAir * 0.50f);

            f.ShadowR = Lerp(0.5f, shR, strength);
            f.ShadowG = Lerp(0.5f, shG, strength);
            f.ShadowB = Lerp(0.5f, shB, strength);

            // Highlights: warm ivory in daylight, rich golden-amber at sunset/dawn, crisp cool steel-white in storms/night
            float hiR = 0.522f, hiG = 0.508f, hiB = 0.486f;
            float coolSky = Scalar.Clamp01(System.Math.Max(night, overcast * 0.85f));
            hiR = Lerp(hiR, 0.490f, coolSky);
            hiG = Lerp(hiG, 0.505f, coolSky);
            hiB = Lerp(hiB, 0.528f, coolSky);

            // Golden hour sunlit warmth
            hiR = Lerp(hiR, 0.562f, goldenAir);
            hiG = Lerp(hiG, 0.508f, goldenAir);
            hiB = Lerp(hiB, 0.436f, goldenAir);

            // Blue hour subtle apricot-silver rim
            hiR = Lerp(hiR, 0.514f, blueHour * 0.45f);
            hiG = Lerp(hiG, 0.502f, blueHour * 0.45f);
            hiB = Lerp(hiB, 0.516f, blueHour * 0.45f);

            f.HighlightR = Lerp(0.5f, hiR, strength);
            f.HighlightG = Lerp(0.5f, hiG, strength);
            f.HighlightB = Lerp(0.5f, hiB, strength);

            f.SplitBalance = (-5f + 16f * goldenAir - 8f * overcast - 4f * blueHour) * strength;

            // SMH wheels: NEVER crush storms, nights, or luminous cumulus interiors (baseline-09b fix).
            float sunlitCloud = cloudImmersion * (1f - System.Math.Max(night, overcast * 0.85f));
            float baseShadowLift = Lerp(-0.055f, -0.025f, System.Math.Max(overcast, night));
            baseShadowLift = Lerp(baseShadowLift, -0.010f, cloudImmersion * 0.75f);
            float midShift = Lerp(-0.008f, 0.012f, overcast) + 0.016f * sunlitCloud;
            float hiShift = 0.036f + 0.024f * goldenAir + 0.020f * overcast + 0.018f * breakoutPulse;

            f.SmhShadowR = Lerp(1f, Lerp(0.986f, 0.976f, overcast), strength);
            f.SmhShadowG = Lerp(1f, 0.994f, strength);
            f.SmhShadowB = Lerp(1f, Lerp(1.006f, 1.018f, System.Math.Max(overcast, blueHour)), strength);
            f.SmhShadowW = baseShadowLift * strength;
            f.SmhMidW = midShift * strength;
            f.SmhHighW = hiShift * strength;

            // Lift / Gamma / Gain
            f.GammaW = -0.008f * (1f - System.Math.Max(System.Math.Max(night, overcast), cloudImmersion) * 0.75f) * strength;
            float warmGain = goldenAir + burnerCue * 0.12f + breakoutPulse * 0.22f;
            f.GainR = Lerp(1f, 1f + 0.034f * warmGain - 0.010f * overcast, strength);
            f.GainG = Lerp(1f, 1f + 0.010f * warmGain, strength);
            f.GainB = Lerp(1f, 1f - 0.024f * warmGain + 0.014f * overcast, strength);
            f.GainW = (0.012f * goldenAir + 0.010f * overcast + 0.014f * sunlitCloud) * strength;

            // Subtle ACES filmic contrast & white balance harmony (softens gently inside foggy cloud interiors)
            float filmContrast = (5.5f + 2.5f * goldenAir - 1.5f * night - 3.5f * cloudImmersion + 2.5f * gTension + 1.5f * machCue) * strength;
            f.OverrideContrast = true;
            f.Contrast = Scalar.Clamp(filmContrast + (wantDisplay ? display.Contrast : 0f), -100f, 100f);

            float filmTemp = (2.5f + 7.2f * goldenAir - 6.0f * overcast - 4.5f * blueHour - 2.5f * highAlt - 2.5f * cloudImmersion * (1f - goldenAir) + 2.0f * burnerCue) * strength;
            float filmTint = (1.0f * goldenAir - 1.5f * overcast + 2.0f * blueHour) * strength;
            f.OverrideWhiteBalance = true;
            f.Temperature = Scalar.Clamp(filmTemp + (wantDisplay ? display.Temperature : 0f), -100f, 100f);
            f.Tint = Scalar.Clamp(filmTint, -100f, 100f);

            // Restrained exposure micro-impulse: nearby blast/lightning, in-cloud lightning bounce, or cloud-breakout eye adaptation.
            // Only overrides when active so ExposureController keeps 100% ownership in steady flight (and HUD/MFDs stay crisp!).
            float expImpulse = flashCue * 0.14f + burnerCue * 0.025f + inCloudFlashLift * 0.16f + breakoutPulse * 0.24f;
            if (expImpulse > 0.004f)
            {
                f.OverridePostExposure = true;
                f.PostExposureDelta = Scalar.Clamp(expImpulse, -0.15f, 0.26f);
            }

            // ColorCurves (High / Ultra / Cinematic tiers)
            f.UseColorCurves = profile.UseColorCurves;
            f.CurveAmount = strength;
            f.CurveOvercast = overcast;
        }
        else if (wantDisplay)
        {
            f.OverrideContrast = true;
            f.Contrast = display.Contrast;
            f.OverrideWhiteBalance = true;
            f.Temperature = display.Temperature;
            f.Tint = 0f;
        }

        // Display saturation via ChannelMixer (never overrides ColorAdjustments.saturation so vanilla GLOC desaturation stays intact!)
        if (wantDisplay && System.Math.Abs(display.Saturation) > 0.05f)
        {
            f.OverrideSaturationMixer = true;
            f.SaturationScale = Scalar.Clamp(1f + display.Saturation / 100f, 0f, 2f);
        }
        else if (f.ApplyGrade)
        {
            // Subtle crisp filmic vibrancy lift in clear/golden light; restrained cool desaturation in heavy storm
            float filmSatOffset = (4.5f * (1f - overcast * 0.85f) + 3.0f * goldenAir - 4.0f * overcast * (1f - night * 0.5f)) * strength;
            if (System.Math.Abs(filmSatOffset) > 0.2f)
            {
                f.OverrideSaturationMixer = true;
                f.SaturationScale = Scalar.Clamp(1f + filmSatOffset / 100f, 0.5f, 1.5f);
            }
        }

        // --- Bloom: GPU budget clamp + smooth night-cliff damping + directional cinematic glow ---
        f.BloomMaxIterations = System.Math.Max(2, System.Math.Min(8, profile.BloomMaxIterations));
        f.BloomHighQuality = profile.BloomHighQuality;
        f.BloomDownscaleQuarter = profile.Visual <= VisualTier.Low || profile.Optimization >= OptimizationTier.MaxFps;

        float bloomStrength = f.ApplyGrade ? Scalar.Clamp01(profile.CinematicBloom) * strength : 0f;
        if (bloomStrength > 0.001f || clampVanillaBloom)
        {
            f.OverrideBloom = true;
            if (bloomStrength > 0.001f)
            {
                f.OverrideBloomLook = true;
                float baseInt = nativeBloomActive && Scalar.IsFinite(nativeBloomIntensity) ? System.Math.Max(0f, nativeBloomIntensity) : 0f;
                float baseThr = Scalar.IsFinite(nativeBloomThreshold) ? System.Math.Max(0f, nativeBloomThreshold) : 0.9f;
                float baseScat = Scalar.IsFinite(nativeBloomScatter) ? Scalar.Clamp01(nativeBloomScatter) : 0.65f;

                // Vanilla LevelInfo.UpdateBloom snaps intensity from 0.5 -> 3.0 at ambient <= 0.03!
                // Smoothly tame excessive night bloom so runway/city lights and HUD stay crisp instead of washing out.
                bool vanillaNightCliff = baseInt > 1.8f;
                float tamedBase = vanillaNightCliff ? Lerp(baseInt, 1.35f, 0.55f * strength) : baseInt;
                float nightDamp = Lerp(1f, 0.22f, Scalar.Clamp01((baseInt - 1.1f) / 1.4f));

                float impulseBloom = flashCue * 0.16f + burnerCue * 0.05f + inCloudFlashLift * 0.14f + breakoutPulse * 0.22f;
                const float bloomGain = 0.68f;
                // Stratospheric compression (Dawn-Visual-Pack AirScattering.Disc concept): prevent bloom blowout > 6 km.
                float stratBloomScale = Lerp(1f, 0.78f, highAlt);
                f.BloomIntensity = Scalar.Clamp((tamedBase + (bloomGain * bloomStrength + impulseBloom) * nightDamp) * stratBloomScale, 0f, 2.4f);

                float ev = Scalar.IsFinite(nativeExposureEv) ? Scalar.Clamp(nativeExposureEv, -12f, 12f) : 0f;
                float linearCut = 1.18f * (float)System.Math.Pow(2.0, -ev);
                float gammaCut = LinearToGamma(linearCut) + 0.18f * highAlt;
                float minNightThr = vanillaNightCliff ? 0.62f : baseThr;
                f.BloomThreshold = System.Math.Max(gammaCut, minNightThr);

                float targetScatter = 0.72f + 0.06f * goldenAir + 0.04f * overcast + 0.06f * cloudImmersion + 0.05f * breakoutPulse;
                f.BloomScatter = Scalar.Clamp(Lerp(baseScat, targetScatter, strength), 0.35f, 0.88f);

                float warmTint = Scalar.Clamp01(goldenAir * 0.80f + burnerCue * 0.20f + breakoutPulse * 0.35f) * strength;
                float coolTint = Scalar.Clamp01(overcast * 0.55f + blueHour * 0.45f + inCloudFlashLift * 0.75f) * strength * (1f - warmTint);
                f.BloomTintR = Lerp(Lerp(1.00f, 1.00f, warmTint), 0.90f, coolTint);
                f.BloomTintG = Lerp(Lerp(1.00f, 0.93f, warmTint), 0.95f, coolTint);
                f.BloomTintB = Lerp(Lerp(1.00f, 0.82f, warmTint), 1.00f, coolTint);
            }
        }

        // --- Vignette (GLOC-safe & non-crushing!) ---
        bool glocActive = Scalar.IsFinite(nativeGlocVignette) && nativeGlocVignette > GlocYieldThreshold;
        float vigStrength = f.ApplyGrade ? Scalar.Clamp01(profile.CinematicVignette) * strength : 0f;
        float cueVig = allowCues ? gTension * 0.055f + machCue * 0.015f : 0f;
        if (!glocActive && (vigStrength > 0.001f || cueVig > 0.001f))
        {
            // Vanilla CameraStateManager already carries a 0.40 baseline vignette, while LevelInfo may carry 0..0.25.
            // Never stack blindly on top of 0.40 to produce muddy brown corners (baseline-09b fix)!
            float baseEdge = Scalar.IsFinite(nativeLevelVignette) ? Scalar.Clamp01(nativeLevelVignette) : 0f;
            float baseSmooth = Scalar.IsFinite(nativeLevelVignetteSmoothness) ? Scalar.Clamp(nativeLevelVignetteSmoothness, 0.1f, 1f) : 0.35f;
            // Damp vignette in dark overcast storms so edges never crush
            float stormDamp = Lerp(1f, 0.55f, overcast);
            float added = 0.14f * vigStrength * stormDamp + cueVig;
            float target = Scalar.Clamp(baseEdge + added, 0f, MaxVignetteIntensity);
            f.OverrideVignette = true;
            f.VignetteIntensity = target;
            f.VignetteSmoothness = Scalar.Clamp(Lerp(baseSmooth, 0.58f, Scalar.Clamp01(vigStrength + gTension)), 0.25f, 0.80f);
            // Subtle cool-slate edge tint in storms/twilight instead of muddy brown
            f.VignetteColorR = Lerp(0.01f, 0.015f, overcast);
            f.VignetteColorG = Lerp(0.01f, 0.022f, overcast);
            f.VignetteColorB = Lerp(0.015f, 0.036f, System.Math.Max(overcast, blueHour));
        }

        // --- Film Grain (ultra-fine dark-weighted on Cinematic tier only) ---
        if (f.ApplyGrade && profile.UseFilmGrain && profile.CinematicGrain > 0.001f)
        {
            float baseNoise = Scalar.IsFinite(nativeGrainIntensity) ? Scalar.Clamp01(nativeGrainIntensity) : 0f;
            float addedGrain = Scalar.Clamp(profile.CinematicGrain * strength, 0f, MaxFilmGrain);
            f.OverrideGrain = true;
            f.GrainIntensity = Scalar.Clamp(baseNoise + addedGrain, 0f, 0.14f);
            f.GrainResponse = 0.82f;
        }

        return f;
    }

    /// <summary>Computes the 5 lum-vs-sat and 4 sat-vs-sat curve knot values (0..1, 0.5 = neutral).</summary>
    public static void EvaluateCurveKnots(float amount, float overcast, float[] lumSat5, float[] satSat4)
    {
        float a = Scalar.Clamp01(amount);
        float o = Scalar.Clamp01(overcast);
        if (lumSat5 != null && lumSat5.Length >= 5)
        {
            // Keep deep shadows clean (avoid colour noise), rich midtones, gentle highlight rolloff to filmic ivory
            lumSat5[0] = Lerp(0.50f, 0.39f, a);
            lumSat5[1] = Lerp(0.50f, 0.505f, a);
            lumSat5[2] = Lerp(0.50f, 0.515f, a);
            lumSat5[3] = Lerp(0.50f, 0.465f, a);
            lumSat5[4] = Lerp(0.50f, 0.35f, a);
        }
        if (satSat4 != null && satSat4.Length >= 4)
        {
            // Subtle vibrancy on muted tones + clean highlight/neon rolloff so nothing oversaturates
            satSat4[0] = 0.50f;
            satSat4[1] = Lerp(0.50f, 0.515f - 0.030f * o, a);
            satSat4[2] = Lerp(0.50f, 0.465f - 0.035f * o, a);
            satSat4[3] = Lerp(0.50f, 0.410f - 0.035f * o, a);
        }
    }

    /// <summary>
    /// Stratospheric solar disc compression factor (1.0 below 6 km, smoothly compressing to 0.45 above 18 km)
    /// so thin upper-atmosphere sunlight remains crisp without blowing out full-screen bloom.
    /// </summary>
    public static float StratosphericDiscCompression(float altitudeM)
    {
        if (!Scalar.IsFinite(altitudeM) || altitudeM <= 6000f) return 1f;
        float hi = Scalar.SmoothStep(6000f, 18000f, altitudeM);
        return Lerp(1f, 0.45f, hi);
    }

    /// <summary>
    /// Smooth ~0.65 s exponential filter for storm/rain lighting &amp; colour-grade transitions so flying into or
    /// out of overcast decks and rain curtains glides naturally without abrupt tone snaps.
    /// </summary>
    public static float SmoothAtmosphere(float current, float target, float dt, float tauSeconds = 0.65f)
    {
        float t = Scalar.IsFinite(target) ? target : 0f;
        if (!Scalar.IsFinite(current) || !Scalar.IsFinite(dt) || dt <= 0f || dt > 1.5f || tauSeconds <= 0.001f)
            return t;
        float k = 1f - (float)System.Math.Exp(-dt / tauSeconds);
        return current + (t - current) * Scalar.Clamp01(k);
    }

    /// <summary>
    /// Computes an altitude-clearance step multiplier for volumetric cloud raymarching (1.0 inside or within
    /// 300 m of the cloud deck; smoothly relaxes to 0.82 when >= 1800 m clear of the layer).
    /// </summary>
    public static float CloudClearanceStepScale(float cameraAltitudeM, float layerBottomM, float layerTopM)
    {
        if (!Scalar.IsFinite(cameraAltitudeM) || !Scalar.IsFinite(layerBottomM) || !Scalar.IsFinite(layerTopM) ||
            layerTopM <= layerBottomM + 50f)
            return 1f;
        float below = layerBottomM - cameraAltitudeM;
        float above = cameraAltitudeM - layerTopM;
        float clearance = System.Math.Max(below, above);
        if (clearance <= 300f) return 1f;
        return Lerp(1f, 0.82f, Scalar.SmoothStep(300f, 1800f, clearance));
    }

    /// <summary>
    /// Evaluates enveloping in-cloud optics: smooth fog density &amp; colour (luminous silver-white sunlit cumulus,
    /// warm golden-edge mist, brooding slate-grey storm, or midnight indigo), direct sun-shadow softening,
    /// omnidirectional cloud ambient scatter, Sun-in-Cloud diffused Mie forward halo, and storm lightning bounce.
    /// </summary>
    public static InCloudOpticalState EvaluateInCloudOptics(
        float cloudDensity01,
        float sunTransmission01,
        float cloudShade01,
        float precipitation01,
        float sunHeight,
        float stormFlash01,
        bool reducedFlashes)
    {
        float dens = Scalar.IsFinite(cloudDensity01) ? Scalar.Clamp01(cloudDensity01) : 0f;
        float trans = Scalar.IsFinite(sunTransmission01) ? Scalar.Clamp01(sunTransmission01) : 1f;
        float shade = Scalar.IsFinite(cloudShade01) ? Scalar.Clamp01(cloudShade01) : 0f;
        float rain = Scalar.IsFinite(precipitation01) ? Scalar.Clamp01(precipitation01) : 0f;
        float sunY = Scalar.IsFinite(sunHeight) ? Scalar.Clamp(sunHeight, -1f, 1f) : 1f;
        float flash = !reducedFlashes && Scalar.IsFinite(stormFlash01) ? Scalar.Clamp01(stormFlash01) : 0f;

        float immersion = Scalar.SmoothStep(0.03f, 0.58f, dens);
        float day = Scalar.SmoothStep(-0.08f, 0.14f, sunY);
        float golden = Scalar.SmoothStep(-0.04f, 0.06f, sunY) * (1f - Scalar.SmoothStep(0.14f, 0.34f, sunY));
        float stormDark = Scalar.Clamp01(System.Math.Max(rain, shade * 0.85f));

        // Direct sun intensity smoothly softens as cloud optical depth encloses the airframe.
        float opticalBlock = Scalar.Clamp01(immersion * (1f - 0.30f * trans));
        float directSunScale = Lerp(1f, 0.22f, opticalBlock);

        // Omnidirectional cloud scatter lifts ambient inside sunlit cumulus; stays brooding slate in heavy storms.
        float sunlitCumulus = day * (1f - stormDark * 0.85f);
        float ambientBoost = 1f + 0.34f * immersion * sunlitCumulus + 0.28f * immersion * flash;

        // Enveloping interior cloud fog: smooth rise up to ~0.0032 1/m (~310 m e-folding scatter) with zero pop.
        float inCloudFog = 0.0032f * immersion * (0.42f + 0.58f * immersion);
        float fogBlend = Scalar.Clamp01(immersion * 0.88f);

        // Cloud interior fog palette (linear-friendly sRGB target tint):
        // Sunlit cumulus = crisp silver-white; golden edge = warm pearl-amber; storm = brooding slate; night = deep indigo.
        float r = Lerp(0.84f, 0.30f, stormDark);
        float g = Lerp(0.88f, 0.34f, stormDark);
        float b = Lerp(0.93f, 0.40f, stormDark);

        // Golden-hour warm tint in sunlit cloud tops/edges (fades cleanly to 0 in opaque storm cores)
        float warmEdge = golden * (1f - Scalar.SmoothStep(0.25f, 0.75f, stormDark));
        r = Lerp(r, 0.96f, warmEdge * 0.55f);
        g = Lerp(g, 0.79f, warmEdge * 0.45f);
        b = Lerp(b, 0.65f, warmEdge * 0.55f);

        // Night darkening toward midnight cobalt
        r = Lerp(0.045f, r, day);
        g = Lerp(0.060f, g, day);
        b = Lerp(0.095f, b, day);

        // In-cloud lightning sheet bounce briefly illuminates enveloping mist in electric blue-white
        float flashLift = immersion * flash;
        if (flashLift > 0.005f)
        {
            r = Scalar.Clamp01(r + 0.36f * flashLift);
            g = Scalar.Clamp01(g + 0.44f * flashLift);
            b = Scalar.Clamp01(b + 0.62f * flashLift);
        }

        // Sun-in-Cloud diffused Mie forward glow: peaks in thin/upper cloud edges where sun still leaks through,
        // fades smoothly to 0 in clear air or deep opaque storm cores.
        float edgeEntry = Scalar.SmoothStep(0.02f, 0.22f, dens) * (1f - Scalar.SmoothStep(0.55f, 0.94f, dens));
        float transPeek = Scalar.SmoothStep(0.04f, 0.35f, trans) * (1f - Scalar.SmoothStep(0.78f, 0.99f, trans));
        float sunMieHalo = Scalar.Clamp01(System.Math.Max(edgeEntry * (0.35f + 0.65f * trans), transPeek * 0.75f)) *
            day * (1f - rain * 0.82f);

        return new InCloudOpticalState(
            immersion, directSunScale, ambientBoost,
            inCloudFog, fogBlend, r, g, b,
            sunMieHalo, flashLift);
    }

    /// <summary>
    /// Advances cloud-breakout eye adaptation: charges <paramref name="inCloudSoak"/> while flying inside dense
    /// cloud and fires a brief, restrained ~0.80 s sunlit reveal pulse when punching out into bright sunlight.
    /// </summary>
    public static void StepCloudBreakout(
        float cloudDensity01,
        float sunTransmission01,
        float sunHeight,
        float dt,
        bool reducedFlashes,
        ref float inCloudSoak,
        ref float breakoutPulse)
    {
        if (!Scalar.IsFinite(dt) || dt <= 0f || dt > 1.5f)
        {
            if (!Scalar.IsFinite(inCloudSoak)) inCloudSoak = 0f;
            if (!Scalar.IsFinite(breakoutPulse)) breakoutPulse = 0f;
            return;
        }

        float dens = Scalar.IsFinite(cloudDensity01) ? Scalar.Clamp01(cloudDensity01) : 0f;
        float trans = Scalar.IsFinite(sunTransmission01) ? Scalar.Clamp01(sunTransmission01) : 1f;
        float sunY = Scalar.IsFinite(sunHeight) ? Scalar.Clamp(sunHeight, -1f, 1f) : 0f;
        float immersion = Scalar.SmoothStep(0.04f, 0.50f, dens);

        if (immersion > 0.25f)
        {
            // Charge soak over ~1.8 s inside cloud
            float targetSoak = Scalar.Clamp01(immersion);
            float chargeRate = 1f - (float)System.Math.Exp(-dt / 1.8f);
            inCloudSoak = Scalar.Clamp01(inCloudSoak + (targetSoak - inCloudSoak) * chargeRate);
        }
        else
        {
            // Punching out of soaked cloud into bright sunlit air triggers the reveal pulse once
            float daySun = Scalar.SmoothStep(0.02f, 0.20f, sunY);
            float clearSun = Scalar.SmoothStep(0.42f, 0.82f, trans);
            if (!reducedFlashes && inCloudSoak > 0.22f && immersion < 0.14f && daySun * clearSun > 0.25f)
            {
                float impulse = Scalar.Clamp01(inCloudSoak * daySun * clearSun);
                if (impulse > breakoutPulse) breakoutPulse = impulse;
                inCloudSoak *= 0.35f; // consume soak so pulse triggers cleanly once per cloud exit
            }
            // Gently decay residual soak in clear air
            inCloudSoak *= (float)System.Math.Exp(-dt / 1.1f);
            if (inCloudSoak < 0.002f) inCloudSoak = 0f;
        }

        if (reducedFlashes)
        {
            breakoutPulse = 0f;
            return;
        }

        // Smooth ~0.80 s exponential eye-adaptation decay
        if (breakoutPulse > 0f)
        {
            breakoutPulse *= (float)System.Math.Exp(-dt / 0.80f);
            if (breakoutPulse < 0.003f) breakoutPulse = 0f;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Scalar.Clamp01(t);

    private static float LinearToGamma(float linear)
    {
        if (linear <= 0f) return 0f;
        if (linear <= 0.0031308f) return linear * 12.92f;
        return 1.055f * (float)System.Math.Pow(linear, 1.0 / 2.4) - 0.055f;
    }
}
