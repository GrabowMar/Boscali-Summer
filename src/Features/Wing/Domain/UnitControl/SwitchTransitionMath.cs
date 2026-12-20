using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

internal enum SwitchTransitionMode : byte
{
    None = 0,
    /// <summary>Direct 3-beat stepped descent from tactical map overview altitude into target unit.</summary>
    MapDropIn = 1,
    /// <summary>2-3 stepped ascent beats -> high-altitude battlefield glide -> 3 stepped descent beats.</summary>
    UnitToUnitSwoop = 2,
    /// <summary>Fast ~0.45s 1-beat hop when target is within 150m.</summary>
    ShortHop = 3,
}

internal enum SwitchTransitionPhase : byte
{
    Inactive = 0,
    Ascent = 1,
    Glide = 2,
    Descent = 3,
    Complete = 4,
}

/// <summary>
/// Floating-origin-safe state for the GTA VI-inspired aerial unit-switch camera transition.
/// Stores only scalar timings, phase/beat indices, and metadata — never world coordinates that could
/// desync on a Nuclear Option <c>Datum</c> origin rebase!
/// </summary>
internal struct SwitchTransitionState
{
    public SwitchTransitionMode Mode;
    public SwitchTransitionPhase Phase;
    public float ElapsedSeconds;
    public float TotalDurationSeconds;
    public float AscentDurationSeconds;
    public float GlideDurationSeconds;
    public float DescentDurationSeconds;
    public float ApexAltitudeMeters;
    public float HorizontalDistanceMeters;
    public int AscentBeats;
    public int DescentBeats;
    public int LastEmittedBeatIndex;
    public bool Active;

    public readonly bool IsRunning => Active && Phase != SwitchTransitionPhase.Inactive && Phase != SwitchTransitionPhase.Complete;
    public readonly int TotalBeats => AscentBeats + DescentBeats;

    public void Reset()
    {
        this = default;
        LastEmittedBeatIndex = -1;
    }
}

/// <summary>
/// Per-frame evaluated camera pose, beat cue, and HUD/overlay blend values for a unit-switch transition.
/// </summary>
internal readonly struct SwitchTransitionSample
{
    public readonly SwitchTransitionMode Mode;
    public readonly SwitchTransitionPhase Phase;
    public readonly float NormalizedProgress;
    /// <summary>Live world camera position computed strictly from current floating-origin anchors.</summary>
    public readonly Vec3 CameraPosition;
    /// <summary>Floating-origin-invariant offset relative to <c>currentTargetAnchor</c>.</summary>
    public readonly Vec3 OffsetFromTarget;
    public readonly float YawDeg;
    public readonly float PitchDeg;
    public readonly float FovDeg;
    /// <summary>True on the exact frame a stepped zoom beat begins (for camera punch &amp; crisp UI/audio cue).</summary>
    public readonly bool StepBeatTriggered;
    /// <summary>Sequential 0-based beat index across ascent and descent snaps (-1 during glide or inactive).</summary>
    public readonly int BeatIndex;
    public readonly int TotalBeats;
    /// <summary>Sharp 1 -&gt; 0 impulse decaying over the snap portion of each beat.</summary>
    public readonly float BeatPunch01;
    /// <summary>Smooth 0 -&gt; 1 reveal alpha for the destination unit HUD near touchdown.</summary>
    public readonly float HudRevealAlpha;
    /// <summary>Smooth 0 -&gt; 1 -&gt; 0 alpha for the minimal vanilla callsign/grid/distance transit header.</summary>
    public readonly float TransitOverlayAlpha;
    public readonly float RemainingDistanceMeters;
    public readonly bool Completed;

    public SwitchTransitionSample(
        SwitchTransitionMode mode,
        SwitchTransitionPhase phase,
        float normalizedProgress,
        Vec3 cameraPosition,
        Vec3 offsetFromTarget,
        float yawDeg,
        float pitchDeg,
        float fovDeg,
        bool stepBeatTriggered,
        int beatIndex,
        int totalBeats,
        float beatPunch01,
        float hudRevealAlpha,
        float transitOverlayAlpha,
        float remainingDistanceMeters,
        bool completed)
    {
        Mode = mode;
        Phase = phase;
        NormalizedProgress = normalizedProgress;
        CameraPosition = cameraPosition;
        OffsetFromTarget = offsetFromTarget;
        YawDeg = yawDeg;
        PitchDeg = pitchDeg;
        FovDeg = fovDeg;
        StepBeatTriggered = stepBeatTriggered;
        BeatIndex = beatIndex;
        TotalBeats = totalBeats;
        BeatPunch01 = beatPunch01;
        HudRevealAlpha = hudRevealAlpha;
        TransitOverlayAlpha = transitOverlayAlpha;
        RemainingDistanceMeters = remainingDistanceMeters;
        Completed = completed;
    }
}

/// <summary>
/// Pure-C# GTA VI-inspired seamless aerial unit-switch camera state machine and stepped-beat curve evaluator.
/// Floating-origin safe by construction: every position is evaluated from live <c>(sourceAnchor, targetAnchor)</c>
/// vectors so a mid-swoop <c>Datum</c> origin rebase causes zero jitter.
/// </summary>
internal static class SwitchTransitionMath
{
    public const float ShortHopMaxDistanceMeters = 150f;
    public const float ThreeBeatAscentDistanceMeters = 1200f;
    public const float MinApexAltitudeMeters = 180f;
    public const float MaxApexAltitudeMeters = 3200f;
    public const float MapDropMinAltitudeMeters = 450f;
    public const float OverheadPitchDeg = -82f;
    public const float ShortHopPitchDeg = -36f;
    public const float MinSpeedMultiplier = 0.5f;
    public const float MaxSpeedMultiplier = 2.5f;

    /// <summary>Fraction of each stepped beat spent in the rapid ease-out snap (remainder is micro-drift hang).</summary>
    private const float BeatSnapFraction = 0.58f;
    /// <summary>Fraction of each beat's altitude step covered during the snap burst (remainder glides gently).</summary>
    private const float BeatSnapCoverage = 0.92f;

    public static SwitchTransitionMode SelectMode(bool fromTacticalMap, float horizontalDistanceMeters)
    {
        if (fromTacticalMap)
            return SwitchTransitionMode.MapDropIn;

        if (horizontalDistanceMeters < ShortHopMaxDistanceMeters)
            return SwitchTransitionMode.ShortHop;

        return SwitchTransitionMode.UnitToUnitSwoop;
    }

    public static float ComputeApexAltitude(
        SwitchTransitionMode mode,
        float horizontalDistanceMeters,
        float mapOverviewAltitudeMeters = 0f)
    {
        float dist = MathF.Max(horizontalDistanceMeters, 0f);
        return mode switch
        {
            SwitchTransitionMode.ShortHop => Scalar.Clamp(dist * 0.35f, 24f, 85f),
            SwitchTransitionMode.MapDropIn => Scalar.Clamp(
                mapOverviewAltitudeMeters > 0f ? mapOverviewAltitudeMeters : MathF.Max(dist * 0.45f, 900f),
                MapDropMinAltitudeMeters,
                MaxApexAltitudeMeters),
            SwitchTransitionMode.UnitToUnitSwoop => Scalar.Clamp(dist * 0.45f, MinApexAltitudeMeters, MaxApexAltitudeMeters),
            _ => 0f,
        };
    }

    /// <summary>
    /// Initializes a new unit-switch transition. Call <see cref="Step"/> each render frame with live anchors.
    /// </summary>
    public static SwitchTransitionState Begin(
        bool fromTacticalMap,
        float horizontalDistanceMeters,
        float speedMultiplier = 1.0f,
        float mapOverviewAltitudeMeters = 0f)
    {
        float dist = MathF.Max(horizontalDistanceMeters, 0f);
        float speed = Scalar.Clamp(speedMultiplier, MinSpeedMultiplier, MaxSpeedMultiplier);
        SwitchTransitionMode mode = SelectMode(fromTacticalMap, dist);
        float apex = ComputeApexAltitude(mode, dist, mapOverviewAltitudeMeters);

        float ascentDur;
        float glideDur;
        float descentDur;
        int ascentBeats;
        int descentBeats;

        switch (mode)
        {
            case SwitchTransitionMode.MapDropIn:
                ascentBeats = 0;
                descentBeats = 3;
                ascentDur = 0f;
                glideDur = 0f;
                descentDur = 0.96f / speed;
                break;

            case SwitchTransitionMode.ShortHop:
                ascentBeats = 0;
                descentBeats = 1;
                ascentDur = 0f;
                glideDur = 0f;
                descentDur = 0.45f / speed;
                break;

            default:
                // UnitToUnitSwoop: 1.20s .. 1.90s scaled by distance & speedMultiplier
                float dist01 = Scalar.Clamp01((dist - ShortHopMaxDistanceMeters) / 14850f);
                float baseTotal = Scalar.Lerp(1.20f, 1.90f, dist01) / speed;
                ascentBeats = dist >= ThreeBeatAscentDistanceMeters ? 3 : 2;
                descentBeats = 3;

                // Split budget: crisp ascent beats + distance-scaled glide + crisp 3-beat drop-in
                float glideShare = Scalar.Lerp(0.20f, 0.34f, dist01);
                float remain = 1f - glideShare;
                float ascentShare = remain * (ascentBeats == 3 ? 0.47f : 0.42f);
                float descentShare = remain - ascentShare;

                ascentDur = baseTotal * ascentShare;
                glideDur = baseTotal * glideShare;
                descentDur = baseTotal * descentShare;
                break;
        }

        return new SwitchTransitionState
        {
            Mode = mode,
            Phase = ascentDur > 0f ? SwitchTransitionPhase.Ascent : SwitchTransitionPhase.Descent,
            ElapsedSeconds = 0f,
            TotalDurationSeconds = ascentDur + glideDur + descentDur,
            AscentDurationSeconds = ascentDur,
            GlideDurationSeconds = glideDur,
            DescentDurationSeconds = descentDur,
            ApexAltitudeMeters = apex,
            HorizontalDistanceMeters = dist,
            AscentBeats = ascentBeats,
            DescentBeats = descentBeats,
            LastEmittedBeatIndex = -1,
            Active = true,
        };
    }

    public static void SkipToEnd(ref SwitchTransitionState state)
    {
        state.ElapsedSeconds = state.TotalDurationSeconds;
        state.Phase = SwitchTransitionPhase.Complete;
        state.Active = false;
    }

    /// <summary>
    /// Advances the transition by <paramref name="dt"/> and evaluates the floating-origin-safe camera sample
    /// from the current frame's live source and target anchors.
    /// </summary>
    public static SwitchTransitionSample Step(
        ref SwitchTransitionState state,
        float dt,
        Vec3 currentSourceAnchor,
        Vec3 currentTargetAnchor,
        Vec3 sourceCameraOffset,
        Vec3 targetCameraOffset,
        float sourceYawDeg,
        float sourcePitchDeg,
        float targetYawDeg,
        float targetPitchDeg,
        float sourceFovDeg = 60f,
        float targetFovDeg = 60f)
    {
        Vec3 targetCamPos = currentTargetAnchor + targetCameraOffset;

        if (!state.Active || state.Mode == SwitchTransitionMode.None || state.TotalDurationSeconds <= 1e-4f)
        {
            state.Phase = SwitchTransitionPhase.Complete;
            state.Active = false;
            return new SwitchTransitionSample(
                state.Mode,
                SwitchTransitionPhase.Complete,
                1f,
                targetCamPos,
                targetCameraOffset,
                Scalar.Wrap360(targetYawDeg),
                targetPitchDeg,
                targetFovDeg,
                false,
                -1,
                state.TotalBeats,
                0f,
                1f,
                0f,
                0f,
                true);
        }

        float safeDt = dt > 0f ? MathF.Min(dt, 0.25f) : 0f;
        state.ElapsedSeconds = MathF.Min(state.ElapsedSeconds + safeDt, state.TotalDurationSeconds);
        float progress = Scalar.Clamp01(state.ElapsedSeconds / state.TotalDurationSeconds);
        bool completed = state.ElapsedSeconds >= state.TotalDurationSeconds - 1e-5f;

        Vec3 sourceCamPos = currentSourceAnchor + sourceCameraOffset;
        Vec3 samplePos;
        float yawDeg;
        float pitchDeg;
        float fovDeg;
        int currentBeatIndex = -1;
        float beatPunch01 = 0f;
        float hudRevealAlpha;
        float transitOverlayAlpha;
        SwitchTransitionPhase phase;

        float yawDelta = Scalar.Wrap180(targetYawDeg - sourceYawDeg);

        if (state.Mode == SwitchTransitionMode.MapDropIn)
        {
            phase = completed ? SwitchTransitionPhase.Complete : SwitchTransitionPhase.Descent;
            float u = progress;
            EvaluateSteppedCurve(u, state.DescentBeats, out float stepped, out int localBeat, out float punch);
            currentBeatIndex = completed ? state.DescentBeats - 1 : localBeat;
            beatPunch01 = completed ? 0f : punch;

            // Start overhead directly above target at ApexAltitudeMeters and snap down onto targetCamPos
            float heightAboveTarget = state.ApexAltitudeMeters * (1f - stepped);
            Vec3 overheadOffset = new Vec3(0f, state.ApexAltitudeMeters, 0f);
            Vec3 blendedOffset = Vec3.Lerp(overheadOffset, targetCameraOffset, stepped);
            // Keep clean vertical drop profile without dipping below target camera height
            float blendedY = MathF.Max(blendedOffset.Y, targetCameraOffset.Y + heightAboveTarget * 0.25f);
            samplePos = currentTargetAnchor + new Vec3(blendedOffset.X, blendedY, blendedOffset.Z);
            if (completed) samplePos = targetCamPos;

            float pitchBlend = EaseInOutCubic(stepped);
            pitchDeg = Scalar.Lerp(OverheadPitchDeg, targetPitchDeg, pitchBlend);
            yawDeg = Scalar.Wrap360(sourceYawDeg + yawDelta * EaseOutCubic(u));

            float fovPulse = MathF.Sin(u * MathF.PI) * 5.5f + beatPunch01 * 2.2f;
            fovDeg = Scalar.Lerp(sourceFovDeg, targetFovDeg, u) + (completed ? 0f : fovPulse);

            hudRevealAlpha = completed ? 1f : Scalar.SmoothStep(0.78f, 0.98f, u);
            transitOverlayAlpha = completed
                ? 0f
                : Scalar.SmoothStep(0.0f, 0.12f, u) * (1f - Scalar.SmoothStep(0.72f, 0.90f, u));
        }
        else if (state.Mode == SwitchTransitionMode.ShortHop)
        {
            phase = completed ? SwitchTransitionPhase.Complete : SwitchTransitionPhase.Descent;
            float u = progress;
            EvaluateSteppedCurve(u, 1, out float stepped, out _, out float punch);
            currentBeatIndex = 0;
            beatPunch01 = completed ? 0f : punch;

            float horizT = Scalar.Lerp(EaseInOutCubic(u), stepped, 0.35f);
            float hopArc = MathF.Sin(u * MathF.PI) * state.ApexAltitudeMeters;
            Vec3 basePos = Vec3.Lerp(sourceCamPos, targetCamPos, horizT);
            samplePos = completed ? targetCamPos : basePos + Vec3.Up * hopArc;

            float lookDownBell = MathF.Sin(u * MathF.PI);
            float linearPitch = Scalar.Lerp(sourcePitchDeg, targetPitchDeg, horizT);
            pitchDeg = Scalar.Lerp(linearPitch, ShortHopPitchDeg, lookDownBell * 0.65f);
            yawDeg = Scalar.Wrap360(sourceYawDeg + yawDelta * horizT);

            float fovPulse = lookDownBell * 4.0f + beatPunch01 * 1.8f;
            fovDeg = Scalar.Lerp(sourceFovDeg, targetFovDeg, horizT) + (completed ? 0f : fovPulse);

            hudRevealAlpha = completed ? 1f : Scalar.SmoothStep(0.72f, 0.97f, u);
            transitOverlayAlpha = completed
                ? 0f
                : Scalar.SmoothStep(0.05f, 0.20f, u) * (1f - Scalar.SmoothStep(0.68f, 0.88f, u));
        }
        else
        {
            // UnitToUnitSwoop: Stepped Ascent -> High-Altitude Battlefield Glide -> Stepped Descent
            float tAscentEnd = state.AscentDurationSeconds;
            float tGlideEnd = tAscentEnd + state.GlideDurationSeconds;

            Vec3 sourceApexPos = currentSourceAnchor + new Vec3(0f, state.ApexAltitudeMeters, 0f);
            Vec3 targetApexPos = currentTargetAnchor + new Vec3(0f, state.ApexAltitudeMeters, 0f);

            if (completed)
            {
                phase = SwitchTransitionPhase.Complete;
                samplePos = targetCamPos;
                yawDeg = Scalar.Wrap360(targetYawDeg);
                pitchDeg = targetPitchDeg;
                fovDeg = targetFovDeg;
                currentBeatIndex = state.TotalBeats - 1;
                beatPunch01 = 0f;
            }
            else if (state.ElapsedSeconds < tAscentEnd && tAscentEnd > 1e-4f)
            {
                phase = SwitchTransitionPhase.Ascent;
                float u = Scalar.Clamp01(state.ElapsedSeconds / tAscentEnd);
                EvaluateSteppedCurve(u, state.AscentBeats, out float stepped, out int localBeat, out float punch);
                currentBeatIndex = localBeat;
                beatPunch01 = punch;

                samplePos = Vec3.Lerp(sourceCamPos, sourceApexPos, stepped);
                pitchDeg = Scalar.Lerp(sourcePitchDeg, OverheadPitchDeg, EaseInOutCubic(stepped));
                yawDeg = Scalar.Wrap360(sourceYawDeg + yawDelta * (0.15f * stepped));

                float baseFov = Scalar.Lerp(sourceFovDeg, sourceFovDeg + 6f, stepped);
                fovDeg = baseFov + beatPunch01 * 2.5f;
            }
            else if (state.ElapsedSeconds < tGlideEnd && state.GlideDurationSeconds > 1e-4f)
            {
                phase = SwitchTransitionPhase.Glide;
                float u = Scalar.Clamp01((state.ElapsedSeconds - tAscentEnd) / state.GlideDurationSeconds);
                float glideT = EaseInOutCubic(u);
                // Slight altitude arch at mid-glide for sweeping battlefield feel
                float crestBoost = MathF.Sin(u * MathF.PI) * MathF.Min(state.ApexAltitudeMeters * 0.08f, 180f);
                samplePos = Vec3.Lerp(sourceApexPos, targetApexPos, glideT) + Vec3.Up * crestBoost;

                pitchDeg = OverheadPitchDeg;
                yawDeg = Scalar.Wrap360(sourceYawDeg + yawDelta * Scalar.Lerp(0.15f, 0.78f, glideT));
                float midFov = Scalar.Lerp(sourceFovDeg, targetFovDeg, glideT);
                fovDeg = midFov + 6f + MathF.Sin(u * MathF.PI) * 4.0f;
            }
            else
            {
                phase = SwitchTransitionPhase.Descent;
                float u = state.DescentDurationSeconds > 1e-4f
                    ? Scalar.Clamp01((state.ElapsedSeconds - tGlideEnd) / state.DescentDurationSeconds)
                    : 1f;
                EvaluateSteppedCurve(u, state.DescentBeats, out float stepped, out int localBeat, out float punch);
                currentBeatIndex = state.AscentBeats + localBeat;
                beatPunch01 = punch;

                samplePos = Vec3.Lerp(targetApexPos, targetCamPos, stepped);
                pitchDeg = Scalar.Lerp(OverheadPitchDeg, targetPitchDeg, EaseInOutCubic(stepped));
                yawDeg = Scalar.Wrap360(sourceYawDeg + yawDelta * Scalar.Lerp(0.78f, 1.0f, stepped));

                float baseFov = Scalar.Lerp(targetFovDeg + 6f, targetFovDeg, stepped);
                fovDeg = baseFov + beatPunch01 * 2.4f;
            }

            hudRevealAlpha = completed ? 1f : Scalar.SmoothStep(0.82f, 0.99f, progress);
            transitOverlayAlpha = completed
                ? 0f
                : Scalar.SmoothStep(0.04f, 0.16f, progress) * (1f - Scalar.SmoothStep(0.76f, 0.90f, progress));
        }

        // One-shot beat trigger detection (never fires twice for the same beat index)
        bool beatTriggered = false;
        if (!completed && currentBeatIndex >= 0 && currentBeatIndex > state.LastEmittedBeatIndex)
        {
            beatTriggered = true;
            state.LastEmittedBeatIndex = currentBeatIndex;
        }

        state.Phase = phase;
        if (completed)
            state.Active = false;

        Vec3 offsetFromTarget = samplePos - currentTargetAnchor;
        float remainingDist = (targetCamPos - samplePos).Length;

        return new SwitchTransitionSample(
            state.Mode,
            phase,
            progress,
            samplePos,
            offsetFromTarget,
            yawDeg,
            pitchDeg,
            fovDeg,
            beatTriggered,
            currentBeatIndex,
            state.TotalBeats,
            beatPunch01,
            hudRevealAlpha,
            transitOverlayAlpha,
            remainingDist,
            completed);
    }

    /// <summary>
    /// Evaluates a monotonic <paramref name="beatCount"/>-stepped ease-out curve in [0, 1] where each beat
    /// performs a snappy ease-out burst followed by a brief micro-drift hang ("GTA camera beat").
    /// </summary>
    public static void EvaluateSteppedCurve(
        float u,
        int beatCount,
        out float value,
        out int beatIndex,
        out float punch01)
    {
        float clamped = Scalar.Clamp01(u);
        int beats = Math.Max(beatCount, 1);

        if (clamped >= 1f)
        {
            value = 1f;
            beatIndex = beats - 1;
            punch01 = 0f;
            return;
        }

        float scaled = clamped * beats;
        beatIndex = Math.Min((int)MathF.Floor(scaled), beats - 1);
        float localU = scaled - beatIndex;

        float localProgress;
        if (localU <= BeatSnapFraction)
        {
            float snapT = localU / BeatSnapFraction;
            localProgress = EaseOutQuint(snapT) * BeatSnapCoverage;
            punch01 = (1f - snapT) * (1f - snapT);
        }
        else
        {
            float hangT = (localU - BeatSnapFraction) / (1f - BeatSnapFraction);
            localProgress = BeatSnapCoverage + hangT * (1f - BeatSnapCoverage);
            punch01 = 0f;
        }

        value = Scalar.Clamp01((beatIndex + localProgress) / beats);
    }

    private static float EaseOutQuint(float t)
    {
        float inv = 1f - Scalar.Clamp01(t);
        float inv2 = inv * inv;
        return 1f - inv2 * inv2 * inv;
    }

    private static float EaseOutCubic(float t)
    {
        float inv = 1f - Scalar.Clamp01(t);
        return 1f - inv * inv * inv;
    }

    private static float EaseInOutCubic(float t)
    {
        float x = Scalar.Clamp01(t);
        return x < 0.5f
            ? 4f * x * x * x
            : 1f - MathF.Pow(-2f * x + 2f, 3f) * 0.5f;
    }
}
