using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Full atmospheric lighting, fog, sky, post-processing and crater-ember parameters for one moment of the SA-74N nuclear
/// aftermath, evaluated purely from age, yield, night factor and camera altitude.
/// </summary>
internal readonly struct Sa74AtmosphereSample
{
    public readonly float Firestorm01;
    public readonly float AshDark01;
    public readonly float Winter01;
    public readonly float AshOvercast01;
    public readonly float SunDim;
    public readonly float SunTintR, SunTintG, SunTintB;
    public readonly float AmbientScale;
    public readonly float AmbientSkyR, AmbientSkyG, AmbientSkyB;
    public readonly float AmbientEquatorR, AmbientEquatorG, AmbientEquatorB;
    public readonly float AmbientGroundR, AmbientGroundG, AmbientGroundB;
    public readonly float AmbientTintBlend;
    public readonly float FogScale;
    public readonly float FogFloorDensity;
    public readonly float FogBlend;
    public readonly float FogR, FogG, FogB;
    public readonly float HorizonGlowR, HorizonGlowG, HorizonGlowB;
    public readonly float HorizonGlowStrength;
    public readonly float ExposureOffsetEv;
    public readonly float Contrast;
    public readonly float Saturation;
    public readonly float Temperature;
    public readonly float Tint;
    public readonly float ShadowCool;
    public readonly float HighlightWarm;
    public readonly float SplitBalance;
    public readonly float BloomIntensity;
    public readonly float BloomThreshold;
    public readonly float BloomWarmth;
    public readonly float VignetteIntensity;
    public readonly float GrainIntensity;
    public readonly float CraterEmberR, CraterEmberG, CraterEmberB;
    public readonly float CraterBounceStrength;

    public Sa74AtmosphereSample(
        float firestorm01, float ashDark01, float winter01, float ashOvercast01,
        float sunDim, float sunTintR, float sunTintG, float sunTintB,
        float ambientScale,
        float ambientSkyR, float ambientSkyG, float ambientSkyB,
        float ambientEquatorR, float ambientEquatorG, float ambientEquatorB,
        float ambientGroundR, float ambientGroundG, float ambientGroundB,
        float ambientTintBlend,
        float fogScale, float fogFloorDensity, float fogBlend, float fogR, float fogG, float fogB,
        float horizonGlowR, float horizonGlowG, float horizonGlowB, float horizonGlowStrength,
        float exposureOffsetEv, float contrast, float saturation, float temperature, float tint,
        float shadowCool, float highlightWarm, float splitBalance,
        float bloomIntensity, float bloomThreshold, float bloomWarmth,
        float vignetteIntensity, float grainIntensity,
        float craterEmberR, float craterEmberG, float craterEmberB, float craterBounceStrength)
    {
        Firestorm01 = firestorm01;
        AshDark01 = ashDark01;
        Winter01 = winter01;
        AshOvercast01 = ashOvercast01;
        SunDim = sunDim;
        SunTintR = sunTintR;
        SunTintG = sunTintG;
        SunTintB = sunTintB;
        AmbientScale = ambientScale;
        AmbientSkyR = ambientSkyR;
        AmbientSkyG = ambientSkyG;
        AmbientSkyB = ambientSkyB;
        AmbientEquatorR = ambientEquatorR;
        AmbientEquatorG = ambientEquatorG;
        AmbientEquatorB = ambientEquatorB;
        AmbientGroundR = ambientGroundR;
        AmbientGroundG = ambientGroundG;
        AmbientGroundB = ambientGroundB;
        AmbientTintBlend = ambientTintBlend;
        FogScale = fogScale;
        FogFloorDensity = fogFloorDensity;
        FogBlend = fogBlend;
        FogR = fogR;
        FogG = fogG;
        FogB = fogB;
        HorizonGlowR = horizonGlowR;
        HorizonGlowG = horizonGlowG;
        HorizonGlowB = horizonGlowB;
        HorizonGlowStrength = horizonGlowStrength;
        ExposureOffsetEv = exposureOffsetEv;
        Contrast = contrast;
        Saturation = saturation;
        Temperature = temperature;
        Tint = tint;
        ShadowCool = shadowCool;
        HighlightWarm = highlightWarm;
        SplitBalance = splitBalance;
        BloomIntensity = bloomIntensity;
        BloomThreshold = bloomThreshold;
        BloomWarmth = bloomWarmth;
        VignetteIntensity = vignetteIntensity;
        GrainIntensity = grainIntensity;
        CraterEmberR = craterEmberR;
        CraterEmberG = craterEmberG;
        CraterEmberB = craterEmberB;
        CraterBounceStrength = craterBounceStrength;
    }
}

/// <summary>
/// Pure post-detonation atmospheric model for the SA-74N three-act arc: flash/fireball, bruised firestorm dusk and cold
/// slate-ash nuclear winter twilight with strong value separation.
/// </summary>
internal static class Sa74AtmosphereModel
{
    public static float YieldFactor(float yieldKt)
    {
        if (!IsFinite(yieldKt) || yieldKt <= 0f) return 0f;
        return Clamp((float)Math.Pow(yieldKt / Sa74BlastShape.DefaultYieldKt, 1.0 / 3.0), 0.25f, 1.25f);
    }

    // High airbursts pull far less pulverized soil/bedrock into the stem than surface craters, keeping atmospheric haze cleaner.
    public static float AirburstCleanFactor(float burstHeightM, float yieldKt)
    {
        if (!IsFinite(burstHeightM) || burstHeightM <= 0f) return 0f;
        float fbMax = Sa74BlastShape.FireballRadiusM(yieldKt);
        return SmoothStep(fbMax * 0.20f, fbMax * 0.72f, burstHeightM);
    }

    // Staged firestorm ramp: strictly zero during T+0..22s (clean early fireball & airburst sky), ignites behind the
    // thermal wave (~22..115s), peaks across T+2..5.5 min, ebbs by ~18 min.
    public static float FirestormCurve(float ageSeconds, bool isWaterBurst, float burstHeightM = 0f, float yieldKt = Sa74BlastShape.DefaultYieldKt)
    {
        if (!IsFinite(ageSeconds) || ageSeconds <= 0f) return 0f;
        float land = SmoothStep(22f, 115f, ageSeconds) * (1f - SmoothStep(320f, 1080f, ageSeconds));
        if (isWaterBurst) return land * 0.12f;
        float airClean = AirburstCleanFactor(burstHeightM, yieldKt);
        return land * Lerp(1f, 0.72f, airClean);
    }

    // Choking ash pall stays zero across T+0..25s, rises organically as the stem/anvil spreads (T+25s..4.5min),
    // and carries significantly less soil-ejecta soot on high airbursts.
    public static float AshPallCurve(float ageSeconds, float yieldKt, float burstHeightM = 0f)
    {
        if (!IsFinite(ageSeconds) || ageSeconds <= 0f) return 0f;
        float y = Clamp01(YieldFactor(yieldKt));
        float airClean = AirburstCleanFactor(burstHeightM, yieldKt);
        return SmoothStep(25f, 260f, ageSeconds) * y * Lerp(1f, 0.48f, airClean);
    }

    // Early fireball contrast (T+0..20s): maintains strong raking directional fireball light even across the shock-opaque
    // dip (~0.3..1.2s) while stepping down competing daylight sun and sky fill so back-facing hillsides drop into dramatic silhouette.
    public static void EarlyFireballContrast(float ageSeconds, float yieldKt, float distanceM, float night01, bool reducedFlashes,
        out float fireballDrive, out float sunYield, out float ambientYield)
    {
        fireballDrive = 0f;
        sunYield = 1f;
        ambientYield = 1f;
        if (!IsFinite(ageSeconds) || ageSeconds < 0f || ageSeconds > 24f || !IsFinite(distanceM) || distanceM < 0f) return;
        float pulse = Sa74Flash.DoubleFlash(ageSeconds, yieldKt);
        float dipFloor = SmoothStep(0.02f, 0.12f, ageSeconds) * (1f - SmoothStep(10f, 22f, ageSeconds)) * 0.50f;
        float rangeW = Sa74Flash.Range(distanceM * 0.65f);
        float raw = Clamp01(Math.Max(pulse, dipFloor) * rangeW);
        if (reducedFlashes) raw *= 0.35f;
        fireballDrive = raw;
        float dayWeight = 1f - 0.68f * (IsFinite(night01) ? Clamp01(night01) : 0f);
        sunYield = Lerp(1f, 0.32f, raw * dayWeight);
        ambientYield = Lerp(1f, 0.40f, raw * dayWeight);
    }

    // Nuclear winter twilight: noticeable by T+2min, haunting mature state by T+5..12min.
    public static float WinterTwilightCurve(float ageSeconds, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || ageSeconds <= 0f) return 0f;
        float y = Clamp01(YieldFactor(yieldKt));
        float early = 0.45f * SmoothStep(60f, 240f, ageSeconds);
        float full = 0.55f * SmoothStep(180f, 660f, ageSeconds);
        return Clamp01((early + full) * y);
    }

    // Rebalanced iris stop-down during Peak 2 thermal pulse so ExposureController + ColorAdjustments never double-crush
    // terrain/cockpit midtones to pitch black.
    public static float BalancedIrisStopEv(float thermalStop01, float night01, float nativeExposureEv, bool reducedFlashes)
    {
        if (!IsFinite(thermalStop01) || thermalStop01 <= 0f) return 0f;
        float t = Clamp01(thermalStop01);
        float n = IsFinite(night01) ? Clamp01(night01) : 0f;
        float nativeEv = IsFinite(nativeExposureEv) ? nativeExposureEv : 0f;
        // If native ExposureController already stopped down heavily (negative EV from bright capBounceLight), back off our manual stop.
        float alreadyStopped = Clamp01(-nativeEv / 2.2f);
        float maxStop = Lerp(-1.95f, -0.75f, alreadyStopped);
        float scale = (1f - 0.65f * n) * (reducedFlashes ? 0.32f : 1f);
        return maxStop * t * scale;
    }

    // Altitude-layered choking haze floor (1/m): dense apocalyptic veil across the battlefield (~3.3-4.5 km sea-level vis)
    // while keeping glowing trinitite crater fissures legible from 1.2-2.2 km, thinning smoothly above 3.5 km for anvils.
    public static float AltitudeFogFloor(float ashDark01, float firestorm01, float cameraAltitudeM)
    {
        float d = IsFinite(ashDark01) ? Clamp01(ashDark01) : 0f;
        float f = IsFinite(firestorm01) ? Clamp01(firestorm01) : 0f;
        float h = IsFinite(cameraAltitudeM) ? Math.Max(0f, cameraAltitudeM) : 0f;
        float lowAlt = (float)Math.Exp(-h / 3500.0);
        float highAlt = 0.20f + 0.80f * lowAlt;
        float baseFloor = 0.00023f * d + 0.00014f * f * (1f - 0.45f * d);
        return Clamp(baseFloor * highAlt, 0f, 0.00030f);
    }

    // Combines map base fog with nuclear fog scale & floor without multiplying an already-cloudy map's base fog into an
    // opaque 900 m soup wall that hides the glowing crater from 1.2-2.2 km away.
    public static float CappedAftermathFogDensity(float baseFog, float fogScale, float fogFloor)
    {
        float b = IsFinite(baseFog) && baseFog > 0f ? baseFog : 0f;
        float s = IsFinite(fogScale) && fogScale > 1f ? fogScale : 1f;
        float fl = IsFinite(fogFloor) && fogFloor > 0f ? fogFloor : 0f;
        if (fl <= 0f) return b;
        float ceiling = Math.Max(b, fl * 1.15f);
        float scaled = Math.Min(b * s, ceiling);
        return Math.Max(b, Math.Max(scaled, fl));
    }

    public static Sa74AtmosphereSample Evaluate(float ageSeconds, float yieldKt, float night01, float cameraAltitudeM, bool isWaterBurst,
        float burstHeightM = 0f)
    {
        if (!IsFinite(ageSeconds) || ageSeconds <= 0f)
        {
            return new Sa74AtmosphereSample(
                0f, 0f, 0f, 0f,
                1f, 1f, 1f, 1f,
                1f, 0.5f, 0.55f, 0.65f, 0.5f, 0.5f, 0.5f, 0.25f, 0.24f, 0.22f, 0f,
                1f, 0f, 0f, 0.5f, 0.5f, 0.5f,
                0f, 0f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f,
                0f, 0f, 0f,
                0f, 1.15f, 0f,
                0f, 0f,
                4.2f, 1.25f, 0.18f, 0f);
        }

        float n = IsFinite(night01) ? Clamp01(night01) : 0f;
        float ease = 1f - 0.72f * n;
        float airClean = AirburstCleanFactor(burstHeightM, yieldKt);
        float fire = FirestormCurve(ageSeconds, isWaterBurst, burstHeightM, yieldKt);
        float ash = AshPallCurve(ageSeconds, yieldKt, burstHeightM);
        float winter = WinterTwilightCurve(ageSeconds, yieldKt) * Lerp(1f, 0.68f, airClean);
        float dark = Math.Max(0.68f * ash, winter);
        float dust = Clamp01(0.62f * dark + 0.52f * fire);
        float ashOvercast = Clamp01(0.85f * ash + 0.35f * winter);

        // Sun dims deeply into a smoky blood-orange disc in firestorm, then a pale cold choked amber-ash disc in winter.
        float sunDim = Math.Max(0.14f, 1f - 0.66f * dark - 0.24f * fire);
        float sunTintR = Lerp(1f, 1.06f, fire * (1f - 0.5f * winter));
        float sunTintG = Lerp(1f, Lerp(0.64f, 0.44f, fire), dust);
        float sunTintB = Lerp(1f, Lerp(0.42f, 0.16f, fire), dust);

        // Trilight ambient: bruised ash-violet zenith + smoky amber horizon in firestorm -> cold steel-slate zenith + pale ash
        // equator + dark charcoal ground in winter, preserving strong top-to-bottom aircraft & cockpit silhouette separation.
        float ambientScale = 1f - (0.38f * dark + 0.16f * fire) * ease;
        float fireMix = Clamp01(fire * (1f - 0.72f * winter));
        float skyR = Lerp(0.19f, 0.30f, fireMix);
        float skyG = Lerp(0.22f, 0.20f, fireMix);
        float skyB = Lerp(0.30f, 0.28f, fireMix);
        float eqR = Lerp(0.34f, 0.62f, fireMix);
        float eqG = Lerp(0.35f, 0.34f, fireMix);
        float eqB = Lerp(0.38f, 0.22f, fireMix);
        float gndR = Lerp(0.14f, 0.34f, fireMix);
        float gndG = Lerp(0.14f, 0.16f, fireMix);
        float gndB = Lerp(0.16f, 0.10f, fireMix);
        float ambientTintBlend = Clamp01((0.78f * dark + 0.65f * fire) * ease);

        // Layered volcanic/nuclear fog: strictly zero during T+0..22s, cleaner on high airbursts, and cool slate-ash / smoky copper later.
        float airFogMul = Lerp(1f, 0.45f, airClean);
        float fogScale = 1f + (1.8f * fire + 2.8f * dark) * airFogMul;
        float fogFloor = AltitudeFogFloor(dark, fire, cameraAltitudeM) * airFogMul;
        float fogBlend = Clamp01((0.68f * dark + 0.42f * fire) * Lerp(1f, 0.58f, airClean));
        float fogR = Lerp(0.26f, 0.48f, fireMix);
        float fogG = Lerp(0.27f, 0.29f, fireMix);
        float fogB = Lerp(0.31f, 0.24f, fireMix);

        // Horizon firestorm glow: brooding amber-crimson band that lingers around ground zero & wildfire perimeter.
        float emberGlow = isWaterBurst ? 0f : Sa74Firestorm.EmberGlow(ageSeconds);
        float horizonGlowStrength = isWaterBurst ? 0f : Clamp01(fire * 0.92f + emberGlow * 0.28f);
        float horR = Lerp(0.85f, 1.0f, fireMix);
        float horG = Lerp(0.24f, 0.40f, fireMix);
        float horB = Lerp(0.08f, 0.12f, fireMix);

        // Filmic color grade: crisp contrast, controlled desaturation (-38 peak, NEVER -52 muddy grey soup), cool indigo-slate
        // shadows + warm ember highlights so cockpit instruments, jet silhouettes & glowing crater fissures pop cleanly.
        float exposureOffsetEv = -(0.68f * dark + 0.32f * fire * (1f - dark)) * (1f - 0.75f * n);
        float contrast = (17f * dark + 11f * fire * (1f - 0.35f * dark)) * (1f - 0.58f * n);
        float saturation = -38f * dark + 10f * fire * (1f - 0.75f * dark);
        float temperature = 16f * fire * (1f - 0.45f * dark) - 12f * dark;
        float tint = 4f * fire * (1f - dark) - 4f * dark;
        float shadowCool = Clamp01(0.62f * dark + 0.25f * fire) * ease;
        float highlightWarm = Clamp01(0.68f * fire + 0.30f * dark) * ease;
        float splitBalance = 16f * fire - 14f * dark;

        // Restrained persistent bloom so glowing crater embers & horizon firestorm keep HDR presence after T+30s.
        float bloomIntensity = (0.68f * fire + 0.36f * dark) * (1f - 0.40f * n);
        float bloomThreshold = Lerp(1.20f, 1.05f, fireMix);
        float bloomWarmth = Clamp01(fireMix * 0.85f + 0.18f * emberGlow);

        float vignetteIntensity = (0.16f * dark + 0.08f * fire) * (1f - 0.55f * n);
        float grainIntensity = 0.035f * dark + 0.02f * fire;

        // Crater trinitite ember color cools from searing molten gold-orange into brooding glowing magma crimson.
        float coolT = SmoothStep(45f, 480f, ageSeconds);
        float craterR = Lerp(5.6f, 3.6f, coolT);
        float craterG = Lerp(1.85f, 0.58f, coolT);
        float craterB = Lerp(0.28f, 0.07f, coolT);
        float craterBounce = isWaterBurst ? 0f : Clamp01(emberGlow * (0.35f + 0.65f * fire));

        return new Sa74AtmosphereSample(
            fire, dark, winter, ashOvercast,
            sunDim, sunTintR, sunTintG, sunTintB,
            ambientScale,
            skyR, skyG, skyB, eqR, eqG, eqB, gndR, gndG, gndB, ambientTintBlend,
            fogScale, fogFloor, fogBlend, fogR, fogG, fogB,
            horR, horG, horB, horizonGlowStrength,
            exposureOffsetEv, contrast, saturation, temperature, tint,
            shadowCool, highlightWarm, splitBalance,
            bloomIntensity, bloomThreshold, bloomWarmth,
            vignetteIntensity, grainIntensity,
            craterR, craterG, craterB, craterBounce);
    }

    // Deterministic triboelectric dirty-thunderstorm pulse inside the upper ash stem (T+16..280s).
    public static float StemLightningPulse01(float timeSeconds, float ageSeconds, float yieldScale, uint siteId)
    {
        if (!IsFinite(timeSeconds) || !IsFinite(ageSeconds) || ageSeconds < 16f || ageSeconds > 280f) return 0f;
        float envelope = SmoothStep(16f, 38f, ageSeconds) * (1f - SmoothStep(150f, 280f, ageSeconds));
        if (envelope <= 0.005f) return 0f;
        const float slotSeconds = 1.6f;
        int slot = (int)Math.Floor(timeSeconds / slotSeconds);
        float local = timeSeconds - slot * slotSeconds;
        float roll = Deterministic.UnitFloat(Deterministic.Hash((int)siteId, slot, 0x5A74, 1));
        if (roll > 0.34f * envelope) return 0f;
        float onset = Deterministic.UnitFloat(Deterministic.Hash((int)siteId, slot, 0x5A74, 2)) * 1.1f;
        float dt = local - onset;
        if (dt < 0f || dt > 0.42f) return 0f;
        float bolt = (float)Math.Exp(-dt / 0.065);
        if (dt >= 0.09f) bolt += 0.65f * (float)Math.Exp(-(dt - 0.09) / 0.08);
        float y = IsFinite(yieldScale) ? Clamp(yieldScale, 0.5f, 1.3f) : 1f;
        return Clamp01(bolt * envelope * y);
    }

    // Deterministic firestorm flicker multiplier (~0.84..1.16) — smooth enough for comfort/accessibility.
    public static float FirestormFlicker(float timeSeconds, bool reducedFlashes)
    {
        if (reducedFlashes || !IsFinite(timeSeconds)) return 1f;
        float wave = 0.55f * (float)Math.Sin(timeSeconds * 1.7f)
                   + 0.30f * (float)Math.Sin(timeSeconds * 4.3f + 1.1f)
                   + 0.15f * (float)Math.Sin(timeSeconds * 7.9f + 2.7f);
        return 1f + 0.15f * wave;
    }
}

/// <summary>
/// Pure cloud-clearance curve for SA-74N detonations: carves a dramatic shock-cleared ring early, then softens as the
/// nuclear winter ash overcast closes back overhead.
/// </summary>
internal static class Sa74ClearanceCurve
{
    public static void Evaluate(float ageSeconds, float yieldKt, float shockFrontRadiusM,
        out float radiusM, out float strength, out float edgeM)
    {
        radiusM = strength = edgeM = 0f;
        if (!IsFinite(ageSeconds) || ageSeconds < 0f || !IsFinite(shockFrontRadiusM) || shockFrontRadiusM <= 1f) return;
        float yScale = Sa74BlastShape.YieldScale(yieldKt);
        // Cap the punched cloud ring around ~32-44 km * yScale so it frames the rising mushroom with a backlit cloud wall
        // instead of wiping the entire 160 km map clean forever.
        float maxHole = Clamp(38000f * yScale, 16000f, 48000f);
        radiusM = Math.Min(shockFrontRadiusM, maxHole);

        // Strong crisp punch during shock passage (T+0..110s), gradually relaxing into the brooding ash overcast (T+120..480s).
        float earlyStrength = Lerp(0.95f, 0.80f, SmoothStep(16000f * yScale, maxHole, radiusM));
        float relax = SmoothStep(120f, 480f, ageSeconds);
        strength = Lerp(earlyStrength, 0.22f, relax);
        // Wide feathered organic rim (prevents razor circular cutout).
        edgeM = Math.Max(3200f * yScale, radiusM * Lerp(0.36f, 0.58f, relax));
    }
}

/// <summary>
/// Pure deterministic power-grid collapse model for SA-74N: prompt EMP surge flicker near ground zero, shock-front
/// substation sputter further out, and instant dead-grid replay for late joiners.
/// </summary>
internal static class Sa74BlackoutModel
{
    public const float EmpBaseRadiusM = 35000f;

    // Overall grid deadness 0..1 for atmospheric consumers (e.g. extinguishing night airbase skyglow).
    public static float GridDeadness01(float oldestSiteAgeSeconds, float maxYieldScale)
    {
        if (!IsFinite(oldestSiteAgeSeconds) || oldestSiteAgeSeconds < 0f) return 0f;
        float y = IsFinite(maxYieldScale) ? Clamp(maxYieldScale, 0.4f, 1.4f) : 1f;
        return SmoothStep(0.35f, 12f * y, oldestSiteAgeSeconds);
    }

    // Returns true when the light/renderer at distanceFromGzM should be ON right now, false when dark.
    // Deterministic in (distance, frontRadius, age, seed) so late joiners jump cleanly to dead state with zero flicker replay.
    public static bool IsGridLit(float distanceFromGzM, float frontRadiusM, float siteAgeSeconds, float yieldScale,
        int entitySeed, bool reducedFlashes)
    {
        if (!IsFinite(distanceFromGzM) || !IsFinite(siteAgeSeconds) || siteAgeSeconds < 0f) return true;
        float y = IsFinite(yieldScale) ? Clamp(yieldScale, 0.4f, 1.4f) : 1f;
        float empRadius = EmpBaseRadiusM * y;
        float h0 = Deterministic.UnitFloat(Deterministic.Hash(entitySeed, 0xE11F, 1));
        float h1 = Deterministic.UnitFloat(Deterministic.Hash(entitySeed, 0xE11F, 2));

        // Zone 1: Prompt EMP surge radius — brief chaotic sputter over 0..1.35s, then permanently dead.
        if (distanceFromGzM <= empRadius)
        {
            float dieAt = 0.20f + 1.05f * h0;
            if (siteAgeSeconds >= dieAt) return false;
            if (reducedFlashes) return siteAgeSeconds < dieAt * 0.5f;
            float phase = siteAgeSeconds * (14f + 12f * h1) + h0 * 6.2831853f;
            return Math.Sin(phase) > -0.15;
        }

        // Zone 2: Outer grid — survives until shock front (or cascade substation failure lag) arrives, flickers 1.5..4.2s, then dies.
        float front = IsFinite(frontRadiusM) ? Math.Max(0f, frontRadiusM) : 0f;
        float cascadeRadius = Math.Max(front, empRadius + siteAgeSeconds * 950f * y);
        if (distanceFromGzM > cascadeRadius) return true;

        float approxTriggerAge = Math.Max(0f, (distanceFromGzM - empRadius) / Math.Max(450f, 950f * y));
        float elapsedInOutage = Math.Max(0f, siteAgeSeconds - Math.Min(siteAgeSeconds, approxTriggerAge));
        // Guarantee outer lights always finish collapsing within ~30s of blast even on huge maps.
        float flickerWindow = 1.6f + 2.4f * h0;
        if (elapsedInOutage >= flickerWindow || siteAgeSeconds >= 28f + 6f * h0) return false;
        if (reducedFlashes) return elapsedInOutage < flickerWindow * 0.4f;

        float tNorm = Clamp01(elapsedInOutage / flickerWindow);
        float gate = (float)Math.Sin(elapsedInOutage * (9f + 11f * h1) + h0 * 19.7f)
                   + 0.45f * (float)Math.Sin(elapsedInOutage * 23.3f + h1 * 11.1f);
        // Probability of staying on drops smoothly toward 0 through the sputter window.
        return gate > Lerp(-0.65f, 1.15f, tNorm);
    }
}
