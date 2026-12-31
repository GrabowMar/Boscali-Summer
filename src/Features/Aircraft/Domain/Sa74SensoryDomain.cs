using System;
using BoscaliSummer.Core.Math;
using static BoscaliSummer.Core.Math.Scalar;

namespace BoscaliSummer.Features.Airframes.Domain;

internal readonly struct Sa74RetinalSample
{
    public readonly float GlareAlpha;
    public readonly float GlareR;
    public readonly float GlareG;
    public readonly float GlareB;
    public readonly float AfterimageAlpha;
    public readonly float AfterimageR;
    public readonly float AfterimageG;
    public readonly float AfterimageB;
    public readonly float AfterimageScale;

    public Sa74RetinalSample(
        float glareAlpha, float glareR, float glareG, float glareB,
        float afterimageAlpha, float afterimageR, float afterimageG, float afterimageB,
        float afterimageScale)
    {
        GlareAlpha = glareAlpha;
        GlareR = glareR;
        GlareG = glareG;
        GlareB = glareB;
        AfterimageAlpha = afterimageAlpha;
        AfterimageR = afterimageR;
        AfterimageG = afterimageG;
        AfterimageB = afterimageB;
        AfterimageScale = afterimageScale;
    }
}

internal readonly struct Sa74EmpSample
{
    public readonly float Severity01;
    public readonly float DurationSeconds;
    public readonly float JamLevel;
    public readonly float FlickerSeconds;

    public Sa74EmpSample(float severity01, float durationSeconds, float jamLevel, float flickerSeconds)
    {
        Severity01 = severity01;
        DurationSeconds = durationSeconds;
        JamLevel = jamLevel;
        FlickerSeconds = flickerSeconds;
    }
}

internal readonly struct Sa74GeigerMix
{
    public readonly float ClicksPerSecond;
    public readonly float ClickGain;
    public readonly float SaturationBedGain;
    public readonly float SaturationPitch;

    public Sa74GeigerMix(float clicksPerSecond, float clickGain, float saturationBedGain, float saturationPitch)
    {
        ClicksPerSecond = clicksPerSecond;
        ClickGain = clickGain;
        SaturationBedGain = saturationBedGain;
        SaturationPitch = saturationPitch;
    }
}

internal readonly struct Sa74AmbienceMix
{
    public readonly float FirestormGain;
    public readonly float FirestormCutoffHz;
    public readonly float FirestormPan;
    public readonly float WinterWindGain;
    public readonly float WinterWindCutoffHz;
    public readonly float WinterWindPitch;

    public Sa74AmbienceMix(
        float firestormGain, float firestormCutoffHz, float firestormPan,
        float winterWindGain, float winterWindCutoffHz, float winterWindPitch)
    {
        FirestormGain = firestormGain;
        FirestormCutoffHz = firestormCutoffHz;
        FirestormPan = firestormPan;
        WinterWindGain = winterWindGain;
        WinterWindCutoffHz = winterWindCutoffHz;
        WinterWindPitch = winterWindPitch;
    }
}

/// <summary>
/// Pure math for the speed-of-light flash to speed-of-sound shockwave acoustic vacuum duck and close seismic precursor.
/// </summary>
internal static class Sa74AudioVacuumMath
{
    private const float ReleaseLeadSeconds = 0.08f;
    private const float ReleaseSpanSeconds = 0.10f;
    private const float SeismicSpeedMps = 4800f;

    /// <summary>
    /// Linear gain multiplier (0..1) applied to ordinary world Effects between flash and shock arrival.
    /// Returns 1f outside the eerie pre-shock silence gap or at point-blank distances.
    /// </summary>
    public static float PreShockDuckGain(float ageSeconds, float arrivalSeconds, float distanceM, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || !IsFinite(arrivalSeconds) || !IsFinite(distanceM) || !IsFinite(yieldKt))
            return 1f;
        if (ageSeconds <= 0f || arrivalSeconds < 1.2f || distanceM < 0f)
            return 1f;

        float releaseEnd = arrivalSeconds - ReleaseLeadSeconds;
        if (ageSeconds >= releaseEnd) return 1f;

        float yScale = Sa74BlastShape.YieldScale(yieldKt);
        float maxReach = 120000f * Clamp(yScale, 0.5f, 1.5f);
        if (distanceM >= maxReach) return 1f;

        float proximity = 1f - SmoothStep(8000f * yScale, maxReach, distanceM);
        // -13 dB (~0.22) near/mid range -> -6 dB (~0.50) at outer horizon, never full mute.
        float targetGain = Lerp(0.56f, 0.22f, proximity);
        if (proximity <= 0.01f) return 1f;

        // Attack over 0.06..0.42s (just as the prompt flash snaps), snap-release right before shock impact.
        float engage = SmoothStep(0.06f, 0.42f, ageSeconds);
        float releaseStart = System.Math.Max(0.45f, releaseEnd - ReleaseSpanSeconds);
        float release = SmoothStep(releaseStart, releaseEnd, ageSeconds);
        float depth = Clamp01(engage * (1f - release));
        return Lerp(1f, targetGain, depth);
    }

    /// <summary>
    /// Subtle ground-coupled seismic P-wave tremor arriving ahead of the air shock front at close/mid range.
    /// </summary>
    public static float SeismicPrecursorGain(float ageSeconds, float distanceM, float arrivalSeconds, float altitudeAglM, float yieldKt)
    {
        if (!IsFinite(ageSeconds) || !IsFinite(distanceM) || !IsFinite(arrivalSeconds) || !IsFinite(altitudeAglM) || !IsFinite(yieldKt))
            return 0f;
        if (ageSeconds <= 0f || distanceM < 500f || arrivalSeconds <= 2.2f || altitudeAglM > 2200f)
            return 0f;

        float yScale = Sa74BlastShape.YieldScale(yieldKt);
        float maxDist = 48000f * Clamp(yScale, 0.5f, 1.4f);
        if (distanceM >= maxDist) return 0f;

        float pArrival = distanceM / SeismicSpeedMps;
        if (ageSeconds < pArrival || ageSeconds >= arrivalSeconds) return 0f;

        float dt = ageSeconds - pArrival;
        float env = SmoothStep(0f, 0.35f, dt) * (float)System.Math.Exp(-dt / 3.2f);
        float groundCoupling = 1f - SmoothStep(120f, 2200f, System.Math.Max(0f, altitudeAglM));
        float distFade = 1f - SmoothStep(4000f * yScale, maxDist, distanceM);
        return Clamp01(env * groundCoupling * distFade * 0.55f);
    }
}

/// <summary>
/// Frame-rate-independent trauma-squared camera shake with directional damped-spring shock buffet and accessibility caps.
/// Stepped on real/unscaled time so slow-motion or hit-stop never freezes the camera off-center.
/// </summary>
internal sealed class Sa74CameraTrauma
{
    public const float MaxPitchDeg = 3.8f;
    public const float MaxYawDeg = 2.6f;
    public const float MaxRollDeg = 3.4f;
    private const float BaseDecayPerSec = 0.36f;

    private SpringDamper pitchSpring;
    private SpringDamper rollSpring;
    private SpringDamper yawSpring;
    private float trauma;
    private float clock;

    public float Trauma => trauma;

    public bool IsActive =>
        trauma > 0.0005f
        || System.Math.Abs(pitchSpring.Value) > 0.001f || System.Math.Abs(pitchSpring.Velocity) > 0.005f
        || System.Math.Abs(rollSpring.Value) > 0.001f || System.Math.Abs(rollSpring.Velocity) > 0.005f
        || System.Math.Abs(yawSpring.Value) > 0.001f || System.Math.Abs(yawSpring.Velocity) > 0.005f;

    public void AddEmpJolt(float severity01)
    {
        if (!IsFinite(severity01) || severity01 <= 0f) return;
        float s = Clamp01(severity01);
        trauma = System.Math.Min(1f, trauma + 0.16f * s);
        pitchSpring.Velocity -= 5.5f * s;
    }

    public void AddShockImpact(float overpressurePsi, float distGain, float rightDot, float forwardDot, float upDot)
    {
        if (!IsFinite(overpressurePsi) || !IsFinite(distGain) || distGain <= 0f) return;
        float p = System.Math.Max(0f, overpressurePsi);
        float g = Clamp01(distGain);
        float r = IsFinite(rightDot) ? Clamp(rightDot, -1f, 1f) : 0f;
        float f = IsFinite(forwardDot) ? Clamp(forwardDot, -1f, 1f) : 0f;
        float u = IsFinite(upDot) ? Clamp(upDot, -1f, 1f) : 0f;

        float impact = Clamp01((0.30f + 0.36f * (float)System.Math.Log10(1.0 + p)) * g);
        trauma = System.Math.Min(1f, System.Math.Max(trauma, impact * 0.75f) + impact * 0.45f);

        // Directional blast shove: pressure front from right rolls camera left and pitches away from burst.
        float kick = Clamp01((0.40f + 0.32f * (float)System.Math.Sqrt(p)) * g);
        rollSpring.Velocity += -r * 22f * kick;
        pitchSpring.Velocity += (-f * 13f + u * 8f - 4f) * kick;
        yawSpring.Velocity += -r * 10f * kick;
    }

    public void AddNegativePhaseTug(float strength, float rightDot, float forwardDot)
    {
        if (!IsFinite(strength) || strength <= 0f) return;
        float s = Clamp01(strength);
        float r = IsFinite(rightDot) ? Clamp(rightDot, -1f, 1f) : 0f;
        float f = IsFinite(forwardDot) ? Clamp(forwardDot, -1f, 1f) : 0f;
        trauma = System.Math.Min(1f, trauma + 0.22f * s);
        // Suction pulls subtly back toward ground zero.
        rollSpring.Velocity += r * 8.5f * s;
        pitchSpring.Velocity += f * 5.5f * s;
    }

    public void AddSustainedRumble(float targetFloor, float unscaledDt)
    {
        if (!IsFinite(targetFloor) || !IsFinite(unscaledDt) || targetFloor <= 0f || unscaledDt <= 0f) return;
        float floor = Clamp(targetFloor, 0f, 0.48f);
        if (trauma < floor)
            trauma = Lerp(trauma, floor, AvEase.DampFactor(3.5f, System.Math.Min(unscaledDt, 0.05f)));
    }

    public void Step(float unscaledDt, float strength, bool comfortMode, out float pitchDeg, out float yawDeg, out float rollDeg)
    {
        pitchDeg = yawDeg = rollDeg = 0f;
        if (!IsFinite(unscaledDt) || unscaledDt <= 0f) return;
        float dt = System.Math.Min(unscaledDt, 0.05f);

        if (trauma > 0f)
        {
            trauma = System.Math.Max(0f, trauma - BaseDecayPerSec * dt);
            if (trauma < 0.0005f) trauma = 0f;
        }

        float pSpring = pitchSpring.Step(0f, dt, omega: 9.2f, zeta: 0.58f);
        float rSpring = rollSpring.Step(0f, dt, omega: 8.4f, zeta: 0.55f);
        float ySpring = yawSpring.Step(0f, dt, omega: 10.0f, zeta: 0.65f);

        if (!IsActive)
        {
            clock = 0f;
            return;
        }

        clock += dt;
        float shake = trauma * trauma;
        // Incommensurate frequencies starting at 0 phase so impact onset never jumps discontinuously
        // and the directional shock spring leads the initial shove cleanly.
        float pNoise = 0.62f * (float)System.Math.Sin(clock * 11.3f)
                     + 0.26f * (float)System.Math.Sin(clock * 23.7f)
                     - 0.12f * (float)System.Math.Sin(clock * 41.9f);
        float yNoise = 0.58f * (float)System.Math.Sin(clock * 8.9f)
                     - 0.30f * (float)System.Math.Sin(clock * 19.3f)
                     + 0.12f * (float)System.Math.Sin(clock * 37.1f);
        float rNoise = 0.65f * (float)System.Math.Sin(clock * 7.3f)
                     - 0.25f * (float)System.Math.Sin(clock * 17.9f)
                     + 0.10f * (float)System.Math.Sin(clock * 33.7f);

        float userScale = IsFinite(strength) ? Clamp(strength, 0f, 2f) : 1f;
        if (userScale <= 0f) return;

        float comfortScale = comfortMode ? 0.25f : 1f;
        float rollComfort = comfortMode ? 0.35f : 1f;

        float rawPitch = (pNoise * 2.1f * shake + pSpring) * userScale * comfortScale;
        float rawYaw = (yNoise * 1.4f * shake + ySpring) * userScale * comfortScale;
        float rawRoll = (rNoise * 1.9f * shake + rSpring) * userScale * comfortScale * rollComfort;

        float capScale = System.Math.Min(userScale, 1.5f) * comfortScale;
        pitchDeg = Clamp(rawPitch, -MaxPitchDeg * capScale, MaxPitchDeg * capScale);
        yawDeg = Clamp(rawYaw, -MaxYawDeg * capScale, MaxYawDeg * capScale);
        rollDeg = Clamp(rawRoll, -MaxRollDeg * capScale * rollComfort, MaxRollDeg * capScale * rollComfort);
    }

    public void Reset()
    {
        trauma = 0f;
        clock = 0f;
        pitchSpring.Snap(0f);
        rollSpring.Snap(0f);
        yawSpring.Snap(0f);
    }
}

/// <summary>
/// Pure math for retinal thermal glare, complementary cone-bleach afterimage, and WCAG 2.3.1 reduced-flash fallback.
/// </summary>
internal static class Sa74RetinalAfterimageMath
{
    public const float ReducedFlashMaxAlpha = 0.15f;
    public const float MaxAfterimageAlpha = 0.16f;

    /// <summary>
    /// Masks cockpit optical flare and retinal afterimage off the opaque metal glare shield and MFD bezel
    /// (viewport.y below 0.34), blooming naturally only across the canopy glass and sky above.
    /// </summary>
    public static float CockpitCanopyMask(float viewportY, bool cockpit)
    {
        if (!IsFinite(viewportY)) return 0f;
        return cockpit ? SmoothStep(0.34f, 0.46f, viewportY) : 1f;
    }

    public static Sa74RetinalSample Evaluate(
        float ageSeconds,
        float yieldKt,
        float distanceM,
        float facingDot,
        float fireballTempK,
        bool reducedFlashes)
    {
        if (!IsFinite(ageSeconds) || ageSeconds < 0f || !IsFinite(distanceM) || !IsFinite(facingDot))
            return default;

        float w = IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : Sa74BlastShape.DefaultYieldKt;
        float d = System.Math.Max(0f, distanceM);
        float yScale = Sa74BlastShape.YieldScale(w);
        float distNorm = d / (68000f * Clamp(yScale, 0.45f, 1.4f));
        float range = 1f / (1f + distNorm * distNorm);
        float facing = Sa74Flash.Facing(facingDot);
        float directFacing = SmoothStep(0.12f, 0.72f, facingDot);

        float promptDazzle = Sa74Flash.Dazzle(ageSeconds);
        float thermalPeak = Sa74Flash.ThermalPeakSeconds(w);
        float thermal = Clamp01(Sa74Flash.ThermalPulse(ageSeconds, w) / 0.88f);
        float flashLevel = System.Math.Max(promptDazzle, thermal * 0.62f);

        if (reducedFlashes)
        {
            // Calm, non-strobing warm-amber tint capped at <= 0.15 alpha; zero negative retinal burn-in.
            float calm = Clamp01(flashLevel * range * facing) * ReducedFlashMaxAlpha;
            return new Sa74RetinalSample(calm, 0.92f, 0.68f, 0.36f, 0f, 0f, 0f, 0f, 0f);
        }

        // Glare veil: prompt actinic white-blue flash, then subtle warm thermal sheen without washing out the sky.
        float glareAlpha = Clamp01((promptDazzle * 0.56f + thermal * 0.11f) * range * facing);
        float actinic = Sa74Flash.IonHalo(ageSeconds);
        float glareR = Lerp(1.00f, 0.86f, actinic);
        float glareG = Lerp(0.93f, 0.94f, actinic);
        float glareB = Lerp(0.80f, 1.00f, actinic);

        // Delicate complementary cone-bleach afterimage (<= 0.16 alpha): transitions quickly from brief flash into
        // subtle cool-violet / cyan-blue dark-adapted fovea ghost rather than an opaque yellow spotlight blob.
        float build = SmoothStep(0.12f, 1.15f, ageSeconds);
        float holdEnd = System.Math.Max(2.2f, thermalPeak * 0.95f);
        float decay = ageSeconds <= holdEnd ? 1f : (float)System.Math.Exp(-(ageSeconds - holdEnd) / 6.2f);
        float afterAlpha = Clamp01(build * decay * range * directFacing * MaxAfterimageAlpha);
        if (afterAlpha < 0.004f) afterAlpha = 0f;

        float shift = SmoothStep(0.35f, 3.2f, ageSeconds);
        float tempBias = IsFinite(fireballTempK) ? InverseLerp(2500f, 8500f, fireballTempK) : 0.5f;
        float warmR = Lerp(0.92f, 0.78f, tempBias), warmG = 0.68f, warmB = Lerp(0.45f, 0.76f, tempBias);
        float coolR = 0.24f, coolG = 0.44f, coolB = 0.78f;
        float ar = Lerp(warmR, coolR, shift);
        float ag = Lerp(warmG, coolG, shift);
        float ab = Lerp(warmB, coolB, shift);

        float fbRadius = Sa74BlastShape.FireballRadiusM(w);
        float angular = fbRadius / System.Math.Max(d, 3500f);
        float scale = Clamp(0.08f + angular * 0.52f, 0.08f, 0.28f);

        return new Sa74RetinalSample(glareAlpha, glareR, glareG, glareB, afterAlpha, ar, ag, ab, scale);
    }

    private static float InverseLerp(float a, float b, float v) => AvEase.InverseLerp(a, b, v);
}

/// <summary>
/// Local/mid-altitude cockpit EMP avionics upset and deterministic power-sag flicker curves for SA-74N bursts.
/// </summary>
internal static class Sa74EmpUpsetMath
{
    public static Sa74EmpSample Evaluate(float distanceM, float yieldKt)
    {
        if (!IsFinite(distanceM) || distanceM < 0f) return default;
        float yScale = Clamp(Sa74BlastShape.YieldScale(yieldKt), 0.45f, 1.45f);
        float maxReach = 92000f * yScale;
        if (distanceM >= maxReach) return default;

        float inner = 1f - SmoothStep(4000f * yScale, 36000f * yScale, distanceM);
        float outer = 1f - SmoothStep(32000f * yScale, maxReach, distanceM);
        float severity = Clamp01(0.45f * outer + 0.55f * inner);
        if (severity <= 0.03f) return default;

        float duration = Lerp(1.2f, 4.2f, severity);
        float jam = Lerp(0.75f, 3.4f, severity);
        float flicker = Lerp(1.8f, 5.4f, severity);
        return new Sa74EmpSample(severity, duration, jam, flicker);
    }

    /// <summary>
    /// Deterministic EMP brownout multiplier (0..1) for cockpit flood lighting:
    /// initial blackout drop -> sputtering electrical arcs -> smooth relay recovery.
    /// </summary>
    public static float FlickerMultiplier(float elapsedSeconds, float durationSeconds, uint seed)
    {
        if (!IsFinite(elapsedSeconds) || !IsFinite(durationSeconds) || durationSeconds <= 0.05f) return 1f;
        if (elapsedSeconds < 0f || elapsedSeconds >= durationSeconds) return 1f;

        float u = elapsedSeconds / durationSeconds;
        // Immediate hard brownout dip for the first 18% of upset.
        if (u < 0.18f) return 0.06f;

        // Sputtering arc buckets at 24 Hz (deterministic, frame-rate independent).
        uint bucket = (uint)(elapsedSeconds * 24f);
        float h = (Deterministic.Avalanche(unchecked(seed * 2654435761u + bucket * 7919u)) & 0xFFFFu) / 65535f;
        float recovery = SmoothStep(0.68f, 1.0f, u);
        float sputter = h < Lerp(0.48f, 0.14f, recovery) ? 0.12f : h > 0.86f ? 1.0f : Lerp(0.42f, 0.92f, recovery);
        return Clamp01(Lerp(sputter, 1f, recovery * recovery));
    }
}

/// <summary>
/// Pure mixing math for post-detonation Poisson Geiger radiation audio, directional firestorm roar,
/// altitude/airspeed-shaped nuclear-winter wind, and ionospheric dead-air radio static.
/// </summary>
internal static class Sa74AftermathAudioMath
{
    public static Sa74GeigerMix EvaluateGeiger(float radiation01, float localFallout01, float altitudeAglM, bool cockpit)
    {
        float rad = IsFinite(radiation01) ? Clamp01(radiation01) : 0f;
        float fall = IsFinite(localFallout01) ? Clamp01(localFallout01) : 0f;
        float alt = IsFinite(altitudeAglM) ? System.Math.Max(0f, altitudeAglM) : 0f;

        // High altitude attenuates ground shine, while staying inside the downwind plume still registers.
        float altFactor = 1f - 0.72f * SmoothStep(2200f, 11500f, alt);
        float effective = Clamp01(System.Math.Max(rad * (0.45f + 0.55f * altFactor), fall * 0.88f));
        if (effective < 0.015f) return default;

        // Exponential CPS curve: sparse eerie ticks (0.6..4 cps) at fringe -> frantic chatter (20..65 cps) in hot zone.
        float cps = 0.6f + 64f * (float)System.Math.Pow(effective, 1.85);
        float canopy = cockpit ? 0.72f : 1.0f;
        float clickGain = Clamp01((0.12f + 0.34f * (float)System.Math.Sqrt(effective)) * canopy);

        // Continuous saturation bed fades in smoothly only when click rate exceeds ~24 cps (effective > 0.42).
        float sat = SmoothStep(0.42f, 0.95f, effective);
        float satGain = Clamp01(sat * 0.24f * canopy);
        float satPitch = 0.96f + 0.36f * sat;
        return new Sa74GeigerMix(cps, clickGain, satGain, satPitch);
    }

    public static int NextGeigerTake(int lastTake, int count, uint seed)
    {
        if (count <= 1) return 0;
        int step = 1 + (int)(Deterministic.Avalanche(seed) % (uint)(count - 1));
        int baseIdx = lastTake < 0 ? 0 : lastTake % count;
        return (baseIdx + step) % count;
    }

    public static void NextGeigerJitter(uint seed, out float pitchMul, out float gainMul)
    {
        uint a = Deterministic.Avalanche(seed ^ 0x9E3779B9u);
        uint b = Deterministic.Avalanche(seed ^ 0x85EBCA6Bu);
        float u = (a & 0xFFFFu) / 65535f; // 0..1
        float v = (b & 0xFFFFu) / 65535f; // 0..1
        // +-6% pitch (~1 semitone) and +-2 dB gain (~0.794..1.259) per audio-design variation rules.
        pitchMul = 0.94f + 0.12f * u;
        gainMul = 0.794f + 0.465f * v;
    }

    public static Sa74AmbienceMix EvaluateAmbience(
        float firestorm01,
        float winter01,
        float fallout01,
        float localFallout01,
        float distanceToGzM,
        float altitudeAglM,
        float rightDotToGz,
        bool cockpit,
        float airspeedMps)
    {
        float fire = IsFinite(firestorm01) ? Clamp01(firestorm01) : 0f;
        float winter = IsFinite(winter01) ? Clamp01(winter01) : 0f;
        float fallout = IsFinite(fallout01) ? Clamp01(fallout01) : 0f;
        float localFall = IsFinite(localFallout01) ? Clamp01(localFallout01) : 0f;
        float dist = IsFinite(distanceToGzM) ? System.Math.Max(0f, distanceToGzM) : 100000f;
        float alt = IsFinite(altitudeAglM) ? System.Math.Max(0f, altitudeAglM) : 0f;
        float rDot = IsFinite(rightDotToGz) ? Clamp(rightDotToGz, -1f, 1f) : 0f;
        float speed = IsFinite(airspeedMps) ? System.Math.Max(0f, airspeedMps) : 0f;

        // 1. Directional distant firestorm roar: strong near ground zero during T+30s..12m, fades with altitude & distance.
        float fireDist = 1f / (1f + (dist / 24000f) * (dist / 24000f));
        float fireAlt = 1f - SmoothStep(1400f, 9200f, alt);
        float cockpitSlipDuck = cockpit ? 1f - 0.55f * SmoothStep(85f, 240f, speed) : 1f;
        float fireGain = Clamp01(fire * fireDist * fireAlt * (cockpit ? 0.24f : 0.42f) * cockpitSlipDuck);
        float fireCutoff = System.Math.Min(cockpit ? 1350f : 6400f,
            System.Math.Max(340f, 6400f / (1f + dist / 14000f)));
        float firePan = rDot * 0.62f;

        // 2. Desolate nuclear-winter ash wind: builds with winter/fallout, attenuates at stratosphere & high cockpit speed.
        float windDrive = Clamp01(System.Math.Max(winter, System.Math.Max(0.52f * fallout, 0.70f * localFall)));
        float windAlt = 1f - 0.78f * SmoothStep(6000f, 16500f, alt);
        float windSlipDuck = cockpit ? 1f - 0.65f * SmoothStep(75f, 210f, speed) : 1f;
        float windGain = Clamp01(windDrive * windAlt * (cockpit ? 0.18f : 0.34f) * windSlipDuck);
        float windCutoff = cockpit ? Lerp(1150f, 1650f, localFall) : Lerp(3200f, 5400f, localFall);
        float windPitch = 0.90f + 0.16f * localFall + 0.08f * winter;

        return new Sa74AmbienceMix(fireGain, fireCutoff, firePan, windGain, windCutoff, windPitch);
    }

    /// <summary>
    /// Organic multi-harmonic ionospheric static fade during nuclear radio dead air (0.20..0.78).
    /// </summary>
    public static float DeadAirStaticModulation(float elapsedSeconds)
    {
        if (!IsFinite(elapsedSeconds) || elapsedSeconds < 0f) return 0.40f;
        float slow = 0.5f + 0.5f * (float)System.Math.Sin(elapsedSeconds * 0.13f + 0.4f);
        float mid = 0.5f + 0.5f * (float)System.Math.Sin(elapsedSeconds * 0.37f + 1.9f);
        float shimmer = 0.5f + 0.5f * (float)System.Math.Sin(elapsedSeconds * 1.11f + 0.7f);
        return Clamp(0.20f + 0.34f * slow + 0.16f * mid + 0.08f * shimmer, 0.20f, 0.78f);
    }
}
