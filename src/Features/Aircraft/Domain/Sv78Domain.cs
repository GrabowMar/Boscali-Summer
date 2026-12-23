using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Sv78FlightRequestMode : byte
{
    Auto = 0,
    Hover = 1,
    Tilt = 2,
    JetCruise = 3,
}

internal enum Sv78StopFoldPhase : byte
{
    VtolHover = 0,
    TiltTransition = 1,
    FeatherAndIndexStop = 2,
    StopFoldJetCruise = 3,
}

internal enum Sv78EmconMode : byte
{
    PassiveLo = 0,
    DrfmCancel = 1,
    DrfmGhost = 2,
}

internal enum Sv78LiveryKind : byte
{
    Columbian = 0,
    Bdf = 1,
    Pala = 2,
    Halyard = 3,
}

internal enum Sv78LzSurfaceKind : byte
{
    None = 0,
    Land = 1,
    Rooftop = 2,
    Water = 3,
}

internal readonly struct Sv78Vec3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public Sv78Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Sv78Vec3 operator +(Sv78Vec3 a, Sv78Vec3 b) => new Sv78Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Sv78Vec3 operator -(Sv78Vec3 a, Sv78Vec3 b) => new Sv78Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Sv78Vec3 operator *(Sv78Vec3 v, float s) => new Sv78Vec3(v.X * s, v.Y * s, v.Z * s);

    public float SqrMagnitude => X * X + Y * Y + Z * Z;
    public float Magnitude => (float)Math.Sqrt(SqrMagnitude);

    public Sv78Vec3 Normalized
    {
        get
        {
            float m = Magnitude;
            return m > 1e-6f ? new Sv78Vec3(X / m, Y / m, Z / m) : new Sv78Vec3(0f, 0f, 0f);
        }
    }

    public static Sv78Vec3 Cross(Sv78Vec3 a, Sv78Vec3 b) =>
        new Sv78Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static float Distance(Sv78Vec3 a, Sv78Vec3 b) => (a - b).Magnitude;
}

/// <summary>
/// Pure-C# 4-blade stop-fold-stow state machine for SV-78 «Shearwater» (locked at 45° + 90°k diagonal nacelle facets).
/// Synchronizes the 76° stow roll ahead of final fold closure so folded blades glide flat onto the octagonal facets
/// with zero geometric clash against the wing, nacelle, or S-duct scoops.
/// </summary>
internal sealed class Sv78StopFoldState
{
    public const int BladeCount = 4;
    public const float BladeIndexOffsetDeg = 45f;
    public const float BladeIndexStepDeg = 90f;
    public const float HoverTiltDeg = 90f;
    public const float MaxBrakeTiltDeg = 97.5f;
    public const float StowRollMaxDeg = 76f;
    public const float AirplaneRpmRatio = 0.80f;
    public const float QuietHoverRpmRatio = 0.84f;
    public const float CruiseDragMultiplier = 0.44f;

    // Game timing (~8 s convert to jet, ~10 s unfold back to hover; tilt ~15-24 deg/s in game)
    public const float TiltSlewDegPerSec = 24f;
    public const float FeatherSlewDegPerSec = 48f;
    public const float FoldSlewDegPerSec = 32f;
    public const float StowSlewDegPerSec = 52f;
    public const float RpmSpoolPerSec = 0.55f;
    public const float RpmBrakePerSec = 0.45f;
    public const float NominalSpinDegPerSec = 960f;

    public Sv78StopFoldPhase Phase { get; private set; } = Sv78StopFoldPhase.VtolHover;
    public float TiltDeg { get; private set; } = HoverTiltDeg;
    public float FeatherDeg { get; private set; }
    public float FoldDeg { get; private set; }
    public float StowDeg { get; private set; }
    public float RotorRpmRatio { get; private set; } = 1f;
    public float RotorPhaseDeg { get; private set; } = BladeIndexOffsetDeg;
    public float FanShare { get; private set; }
    public float DragMultiplier { get; private set; } = 1f;

    public bool IsStowedAndStopped =>
        Phase == Sv78StopFoldPhase.StopFoldJetCruise &&
        RotorRpmRatio <= 1e-4f &&
        FoldDeg >= 89.5f &&
        StowDeg >= StowRollMaxDeg - 0.5f;

    public bool IsIndexed => IsPhaseIndexed(RotorPhaseDeg);

    public void Reset(Sv78StopFoldPhase initialPhase, float tiltDeg = HoverTiltDeg)
    {
        Phase = initialPhase;
        switch (initialPhase)
        {
            case Sv78StopFoldPhase.VtolHover:
                TiltDeg = Clamp(tiltDeg, 0f, MaxBrakeTiltDeg);
                FeatherDeg = 0f;
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = 1f;
                FanShare = 0f;
                DragMultiplier = 1f;
                break;
            case Sv78StopFoldPhase.TiltTransition:
                TiltDeg = Clamp(tiltDeg, 0f, HoverTiltDeg);
                FeatherDeg = 0f;
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = Lerp(AirplaneRpmRatio, 1f, Clamp01(TiltDeg / HoverTiltDeg));
                FanShare = (1f - Clamp01(TiltDeg / HoverTiltDeg)) * 0.25f;
                DragMultiplier = 1f;
                break;
            case Sv78StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                FanShare = 0.90f;
                DragMultiplier = 0.86f;
                break;
            case Sv78StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                FoldDeg = 90f;
                StowDeg = StowRollMaxDeg;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                FanShare = 1f;
                DragMultiplier = CruiseDragMultiplier;
                break;
        }
    }

    public void Step(
        Sv78StopFoldPhase targetPhase,
        float dt,
        float hoverTiltTargetDeg = HoverTiltDeg,
        float minForwardTiltDeg = 0f,
        bool quietHover = false)
    {
        if (dt <= 0f) return;

        float forwardTiltFloor = Clamp(minForwardTiltDeg, 0f, HoverTiltDeg);
        float hoverTargetRpm = quietHover ? QuietHoverRpmRatio : 1f;

        if (targetPhase > Phase)
            StepForward(targetPhase, dt, forwardTiltFloor, hoverTargetRpm);
        else if (targetPhase < Phase)
            StepReverse(targetPhase, dt, hoverTiltTargetDeg, hoverTargetRpm);
        else
            SettleCurrentPhase(dt, hoverTiltTargetDeg, forwardTiltFloor, hoverTargetRpm);

        UpdateDerivedValues();
    }

    private void StepForward(Sv78StopFoldPhase targetPhase, float dt, float forwardTiltFloor, float hoverTargetRpm)
    {
        switch (Phase)
        {
            case Sv78StopFoldPhase.VtolHover:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, hoverTargetRpm, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, HoverTiltDeg, TiltSlewDegPerSec * dt);
                if (TiltDeg <= HoverTiltDeg + 0.5f)
                    Phase = Sv78StopFoldPhase.TiltTransition;
                break;

            case Sv78StopFoldPhase.TiltTransition:
                FoldDeg = 0f;
                StowDeg = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                float goalRpm = Lerp(AirplaneRpmRatio, hoverTargetRpm, Clamp01(TiltDeg / HoverTiltDeg));
                RotorRpmRatio = MoveTowards(RotorRpmRatio, goalRpm, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
                if (TiltDeg <= 0.1f && forwardTiltFloor <= 0.1f && targetPhase >= Sv78StopFoldPhase.FeatherAndIndexStop)
                {
                    TiltDeg = 0f;
                    Phase = Sv78StopFoldPhase.FeatherAndIndexStop;
                }
                break;

            case Sv78StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = 0f;
                StowDeg = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 90f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 0f, RpmBrakePerSec * dt);
                AdvanceTowardBladeIndex(dt);
                if (FeatherDeg >= 89.5f && RotorRpmRatio <= 1e-4f && IsIndexed && targetPhase >= Sv78StopFoldPhase.StopFoldJetCruise)
                {
                    FeatherDeg = 90f;
                    RotorRpmRatio = 0f;
                    RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                    Phase = Sv78StopFoldPhase.StopFoldJetCruise;
                }
                break;

            case Sv78StopFoldPhase.StopFoldJetCruise:
                SettleCurrentPhase(dt, HoverTiltDeg, forwardTiltFloor, hoverTargetRpm);
                break;
        }
    }

    private void StepReverse(Sv78StopFoldPhase targetPhase, float dt, float hoverTiltTargetDeg, float hoverTargetRpm)
    {
        switch (Phase)
        {
            case Sv78StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                // Reverse clash-safe order: swing folded blades OUT away from nacelle first, THEN unroll stow in clear air!
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                if (FoldDeg <= 50f)
                    StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
                if (FoldDeg <= 0.1f && StowDeg <= 0.1f)
                {
                    FoldDeg = 0f;
                    StowDeg = 0f;
                    Phase = Sv78StopFoldPhase.FeatherAndIndexStop;
                }
                break;

            case Sv78StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = 0f;
                StowDeg = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, AirplaneRpmRatio, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                if (FeatherDeg <= 0.1f && RotorRpmRatio >= AirplaneRpmRatio - 0.04f)
                {
                    FeatherDeg = 0f;
                    Phase = Sv78StopFoldPhase.TiltTransition;
                }
                break;

            case Sv78StopFoldPhase.TiltTransition:
                FoldDeg = 0f;
                StowDeg = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                float goalRpm = Lerp(AirplaneRpmRatio, hoverTargetRpm, Clamp01(TiltDeg / HoverTiltDeg));
                RotorRpmRatio = MoveTowards(RotorRpmRatio, goalRpm, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                float goalTilt = targetPhase == Sv78StopFoldPhase.VtolHover
                    ? Clamp(hoverTiltTargetDeg, HoverTiltDeg, MaxBrakeTiltDeg)
                    : HoverTiltDeg;
                TiltDeg = MoveTowards(TiltDeg, goalTilt, TiltSlewDegPerSec * dt);
                if (TiltDeg >= HoverTiltDeg - 0.5f && targetPhase == Sv78StopFoldPhase.VtolHover)
                    Phase = Sv78StopFoldPhase.VtolHover;
                break;

            case Sv78StopFoldPhase.VtolHover:
                SettleCurrentPhase(dt, hoverTiltTargetDeg, 0f, hoverTargetRpm);
                break;
        }
    }

    private void SettleCurrentPhase(float dt, float hoverTiltTargetDeg, float forwardTiltFloor, float hoverTargetRpm)
    {
        switch (Phase)
        {
            case Sv78StopFoldPhase.VtolHover:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, hoverTargetRpm, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, Clamp(hoverTiltTargetDeg, 45f, MaxBrakeTiltDeg), TiltSlewDegPerSec * dt);
                break;

            case Sv78StopFoldPhase.TiltTransition:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                float goalRpm = Lerp(AirplaneRpmRatio, hoverTargetRpm, Clamp01(TiltDeg / HoverTiltDeg));
                RotorRpmRatio = MoveTowards(RotorRpmRatio, goalRpm, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
                break;

            case Sv78StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 90f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 0f, RpmBrakePerSec * dt);
                AdvanceTowardBladeIndex(dt);
                break;

            case Sv78StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                // Clash-safe synchronized fold+stow: stow rolls flat ahead of fold closing past 50 deg!
                StowDeg = MoveTowards(StowDeg, StowRollMaxDeg, StowSlewDegPerSec * dt);
                float foldCap = StowDeg >= StowRollMaxDeg - 4f ? 90f : 50f;
                FoldDeg = MoveTowards(FoldDeg, foldCap, FoldSlewDegPerSec * dt);
                break;
        }
    }

    private void AdvanceTowardBladeIndex(float dt)
    {
        if (RotorRpmRatio > 0.10f)
        {
            RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
            return;
        }

        // Low-RPM 4-blade diagonal indexing clutch: coast forward to next 45 + 90*k slot (45, 135, 225, 315)
        float norm = NormalizeAngle(RotorPhaseDeg);
        float shifted = NormalizeAngle(norm - BladeIndexOffsetDeg);
        float remainder = shifted % BladeIndexStepDeg;
        float deltaToSlot = remainder < 0.01f ? 0f : BladeIndexStepDeg - remainder;
        float step = Math.Max(120f, RotorRpmRatio * NominalSpinDegPerSec) * dt;
        RotorPhaseDeg = deltaToSlot <= step
            ? NormalizeAngle(norm + deltaToSlot)
            : NormalizeAngle(norm + step);
    }

    private void UpdateDerivedValues()
    {
        float foldNorm = Clamp01(FoldDeg / 90f);
        float stowNorm = Clamp01(StowDeg / StowRollMaxDeg);
        float featherNorm = Clamp01(FeatherDeg / 90f);
        float tiltNorm = Clamp01(TiltDeg / HoverTiltDeg);

        switch (Phase)
        {
            case Sv78StopFoldPhase.VtolHover:
                FanShare = 0f;
                DragMultiplier = 1f;
                break;
            case Sv78StopFoldPhase.TiltTransition:
                FanShare = (1f - tiltNorm) * 0.28f;
                DragMultiplier = 1f;
                break;
            case Sv78StopFoldPhase.FeatherAndIndexStop:
                FanShare = 0.28f + 0.62f * Clamp01(Math.Max(featherNorm, 1f - RotorRpmRatio));
                DragMultiplier = Lerp(1f, 0.86f, featherNorm);
                break;
            case Sv78StopFoldPhase.StopFoldJetCruise:
                float stowFactor = 0.65f * foldNorm + 0.35f * stowNorm;
                FanShare = 0.90f + 0.10f * stowFactor;
                DragMultiplier = Lerp(0.86f, CruiseDragMultiplier, stowFactor);
                break;
        }
    }

    public static float NormalizeAngle(float deg)
    {
        float m = deg % 360f;
        return m < 0f ? m + 360f : m;
    }

    /// <summary>Snaps any azimuth angle to the nearest 4-blade diagonal slot (45°, 135°, 225°, 315°).</summary>
    public static float NearestIndexDeg(float deg)
    {
        float shifted = NormalizeAngle(deg - BladeIndexOffsetDeg);
        int slot = ((int)Math.Round(shifted / BladeIndexStepDeg)) % BladeCount;
        return NormalizeAngle(BladeIndexOffsetDeg + slot * BladeIndexStepDeg);
    }

    public static bool IsPhaseIndexed(float deg, float toleranceDeg = 0.25f)
    {
        float norm = NormalizeAngle(deg);
        float nearest = NearestIndexDeg(norm);
        float diff = Math.Abs(norm - nearest);
        if (diff > 180f) diff = 360f - diff;
        return diff <= toleranceDeg;
    }

    private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    private static float Clamp01(float v) => Clamp(v, 0f, 1f);
    private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + Math.Sign(target - current) * maxDelta;
    }
}

internal static class Sv78AutoModeScheduler
{
    // Blueprint fold window: 155-175 KEAS (80-90 m/s), wing-borne >= 142 kt (73 m/s)
    public const float EnterTiltSpeedMs = 26f;
    public const float ExitTiltToHoverSpeedMs = 20f;
    public const float EnterJetCruiseSpeedMs = 80f;   // 155 kt
    public const float ExitJetCruiseSpeedMs = 68f;    // 132 kt hysteresis
    public const float GearHoverAltM = 15f;

    // AI pilots only know ducted nozzles, so the tiltrotors pick for them: taxi (throttle at most 0.5) rolls forward,
    // a full-throttle lift-off stays upright, and once airborne the rotors lean forward or it never leaves the hover.
    public static float AiHoverTiltDeg(bool onGround, float throttle) =>
        !onGround ? 65f : throttle > 0.6f ? 90f : 45f;

    public static float ResolveTransitionTiltFloorDeg(float speedMs)
    {
        if (speedMs <= 18f) return 60f;
        if (speedMs < 48f)
        {
            float t = (speedMs - 18f) / 30f;
            return 60f + (32f - 60f) * t;
        }
        if (speedMs < 74f)
        {
            float t = (speedMs - 48f) / 26f;
            return 32f * (1f - t);
        }
        return 0f;
    }

    public static Sv78StopFoldPhase ResolveTarget(
        Sv78FlightRequestMode request,
        Sv78StopFoldPhase currentPhase,
        float speedMs,
        float radarAltM,
        bool gearDown)
    {
        switch (request)
        {
            case Sv78FlightRequestMode.Hover: return Sv78StopFoldPhase.VtolHover;
            case Sv78FlightRequestMode.Tilt: return Sv78StopFoldPhase.TiltTransition;
            case Sv78FlightRequestMode.JetCruise: return Sv78StopFoldPhase.StopFoldJetCruise;
            default: break;
        }

        if (gearDown && radarAltM < GearHoverAltM && speedMs < EnterTiltSpeedMs)
            return Sv78StopFoldPhase.VtolHover;

        if (currentPhase == Sv78StopFoldPhase.StopFoldJetCruise)
        {
            if (speedMs < ExitTiltToHoverSpeedMs) return Sv78StopFoldPhase.VtolHover;
            return speedMs < ExitJetCruiseSpeedMs ? Sv78StopFoldPhase.TiltTransition : Sv78StopFoldPhase.StopFoldJetCruise;
        }

        if (speedMs >= EnterJetCruiseSpeedMs && (!gearDown || radarAltM > GearHoverAltM))
            return Sv78StopFoldPhase.StopFoldJetCruise;

        if (currentPhase == Sv78StopFoldPhase.VtolHover)
            return speedMs >= EnterTiltSpeedMs ? Sv78StopFoldPhase.TiltTransition : Sv78StopFoldPhase.VtolHover;

        return speedMs <= ExitTiltToHoverSpeedMs ? Sv78StopFoldPhase.VtolHover : Sv78StopFoldPhase.TiltTransition;
    }
}

/// <summary>
/// Pure-C# stealth survivability & near-future systems state:
/// - DAIRCM: Dual-head Quantum Cascade Laser IR-missile dazzler with capacitor thermal management
/// - DRFM-ACS: Active phase cancellation stealth (dynamic RCS reduction) & coherent ghost jamming
/// - Q-Rotor: Active trailing-edge acoustic cancellation quiet-hover mode
/// - DVEPS / TFR: 94 GHz mmWave + LiDAR LZ slope evaluation & 35 m Nap-of-Earth terrain following
/// </summary>
internal sealed class Sv78StealthSuiteState
{
    // Windowless FSS-RAM airframe passive & DRFM active-cancellation radar signatures
    public const float RcsStowedPassive = 0.008f;
    public const float RcsStowedDrfmCancel = 0.003f;
    public const float RcsRotorsPassive = 0.085f;
    public const float RcsRotorsDrfmCancel = 0.032f;
    public const float RcsDoorsOpenPenalty = 0.020f;
    public const float RcsGearDownPenalty = 0.015f;

    // DAIRCM QCL thermal capacitor parameters
    public const float DaircmRangeM = 3800f;
    public const float DaircmLaseBreakSeconds = 0.90f;
    public const float DaircmDrainPerSec = 0.20f;
    public const float DaircmRechargePerSec = 0.14f;
    public const float DaircmRecoverThreshold = 0.28f;

    // DRFM-ACS capacitor parameters (~25 s active cancellation, ~14 s ghost jam)
    public const float DrfmCancelDrainPerSec = 0.040f;
    public const float DrfmGhostDrainPerSec = 0.072f;
    public const float DrfmRechargePerSec = 0.085f;
    public const float DrfmRecoverThreshold = 0.25f;

    // DVEPS / TFR thresholds
    public const float TfrTargetAglM = 35f;
    public const float TfrMinSpeedMs = 65f;
    public const float LzMaxSafeSlopeDeg = 8f;
    public const float LzMaxMarginalSlopeDeg = 16f;

    public Sv78EmconMode RequestedEmcon { get; private set; } = Sv78EmconMode.DrfmCancel;
    public Sv78EmconMode EffectiveEmcon { get; private set; } = Sv78EmconMode.DrfmCancel;
    public bool QuietRotorEnabled { get; private set; }
    public bool TfrNoeEnabled { get; private set; }

    public float DaircmCharge { get; private set; } = 1f;
    public bool DaircmOverheated { get; private set; }
    public bool DaircmLasing { get; private set; }

    public float DrfmCharge { get; private set; } = 1f;
    public bool DrfmOverheated { get; private set; }

    public float CurrentRcs { get; private set; } = RcsRotorsDrfmCancel;
    public float CurrentIrScale { get; private set; } = 0.55f;
    public float CurrentAudioScale { get; private set; } = 1f;

    public void SetEmcon(Sv78EmconMode mode) => RequestedEmcon = mode;
    public void SetQuietRotor(bool on) => QuietRotorEnabled = on;
    public void SetTfrNoe(bool on) => TfrNoeEnabled = on;

    public void Step(float dt, bool stowedAndStopped, bool doorsOpen, bool gearDown, bool daircmTargetPresent, bool powered)
    {
        if (dt <= 0f) return;

        if (!powered)
        {
            DaircmLasing = false;
            EffectiveEmcon = Sv78EmconMode.PassiveLo;
            CurrentRcs = ComputeRcs(stowedAndStopped, Sv78EmconMode.PassiveLo, doorsOpen, gearDown);
            CurrentIrScale = 0.35f;
            CurrentAudioScale = 0.4f;
            return;
        }

        // 1) DAIRCM Quantum Cascade Laser capacitor
        if (DaircmOverheated)
        {
            DaircmLasing = false;
            DaircmCharge = Math.Min(1f, DaircmCharge + DaircmRechargePerSec * dt);
            if (DaircmCharge >= DaircmRecoverThreshold) DaircmOverheated = false;
        }
        else if (daircmTargetPresent && DaircmCharge > 0.01f)
        {
            DaircmLasing = true;
            DaircmCharge = Math.Max(0f, DaircmCharge - DaircmDrainPerSec * dt);
            if (DaircmCharge <= 0.001f)
            {
                DaircmOverheated = true;
                DaircmLasing = false;
            }
        }
        else
        {
            DaircmLasing = false;
            DaircmCharge = Math.Min(1f, DaircmCharge + DaircmRechargePerSec * dt);
        }

        // 2) DRFM-ACS Active Radar Cancellation / Ghost Jam capacitor
        if (RequestedEmcon == Sv78EmconMode.PassiveLo)
        {
            EffectiveEmcon = Sv78EmconMode.PassiveLo;
            DrfmCharge = Math.Min(1f, DrfmCharge + DrfmRechargePerSec * dt);
            if (DrfmCharge >= DrfmRecoverThreshold) DrfmOverheated = false;
        }
        else if (DrfmOverheated)
        {
            EffectiveEmcon = Sv78EmconMode.PassiveLo;
            DrfmCharge = Math.Min(1f, DrfmCharge + DrfmRechargePerSec * dt);
            if (DrfmCharge >= DrfmRecoverThreshold) DrfmOverheated = false;
        }
        else
        {
            EffectiveEmcon = RequestedEmcon;
            float drain = RequestedEmcon == Sv78EmconMode.DrfmGhost ? DrfmGhostDrainPerSec : DrfmCancelDrainPerSec;
            DrfmCharge = Math.Max(0f, DrfmCharge - drain * dt);
            if (DrfmCharge <= 0.001f)
            {
                DrfmOverheated = true;
                EffectiveEmcon = Sv78EmconMode.PassiveLo;
            }
        }

        // 3) Derived RCS, IR & acoustic signatures
        CurrentRcs = ComputeRcs(stowedAndStopped, EffectiveEmcon, doorsOpen, gearDown);
        CurrentIrScale = stowedAndStopped ? 0.48f : (QuietRotorEnabled ? 0.42f : 0.68f);
        CurrentAudioScale = stowedAndStopped ? 0.65f : (QuietRotorEnabled ? 0.42f : 1.0f);
    }

    public static float ComputeRcs(bool stowedAndStopped, Sv78EmconMode effectiveEmcon, bool doorsOpen, bool gearDown)
    {
        float baseRcs;
        if (effectiveEmcon == Sv78EmconMode.DrfmCancel)
            baseRcs = stowedAndStopped ? RcsStowedDrfmCancel : RcsRotorsDrfmCancel;
        else
            baseRcs = stowedAndStopped ? RcsStowedPassive : RcsRotorsPassive;

        if (doorsOpen) baseRcs += RcsDoorsOpenPenalty;
        if (gearDown) baseRcs += RcsGearDownPenalty;
        return baseRcs;
    }

    public static string ClassifyLz(Sv78LzSurfaceKind surface, float clearanceM, float slopeDeg)
    {
        if (surface == Sv78LzSurfaceKind.None) return "NO RETURN";
        if (surface == Sv78LzSurfaceKind.Water) return "WATER - NO ROPE";
        if (clearanceM > 90f) return "HIGH AGL";
        if (clearanceM >= 45f) return "RAPPEL OK";
        if (clearanceM >= 12f) return slopeDeg <= LzMaxSafeSlopeDeg ? "FAST-ROPE / LAND" : "FAST-ROPE OK";
        if (slopeDeg <= LzMaxSafeSlopeDeg) return "LZ CLEAR";
        if (slopeDeg <= LzMaxMarginalSlopeDeg) return "SLOPE CAUTION";
        return "UNSAFE SLOPE";
    }

    /// <summary>Computes normalized pitch command [-1, +1] for 35 m AGL Nap-of-Earth Terrain Following.</summary>
    public static float ComputeTfrPitchCommand(float currentAglM, float aheadClearanceM, float verticalVelMs, float targetAglM = TfrTargetAglM)
    {
        float effectiveAgl = Math.Min(currentAglM, aheadClearanceM);
        float altError = targetAglM - effectiveAgl;
        float desiredVy = Math.Max(-6f, Math.Min(26f, altError * 0.55f)); // a steeper dive cannot be pulled out of in time
        float vyError = desiredVy - verticalVelMs;
        return Math.Max(-0.55f, Math.Min(0.85f, vyError * 0.055f));
    }
}

internal static class Sv78OpsSafety
{
    public const float MaxSideDoorSpeedMs = 61.73f;    // 120 kt (blueprint spec)
    public const float AutoCloseDoorSpeedMs = 65.85f;  // 128 kt hysteresis
    public const float MaxHoistDeploySpeedMs = 45f;    // 87 kt
    public const float AutoStowHoistSpeedMs = 50f;     // 97 kt hysteresis

    public static bool CanOpenSideDoors(float speedMs, bool centerPartIntact) =>
        centerPartIntact && speedMs <= MaxSideDoorSpeedMs;

    public static bool ShouldAutoCloseSideDoors(float speedMs, bool centerPartIntact) =>
        !centerPartIntact || speedMs > AutoCloseDoorSpeedMs;

    public static bool CanDeployHoist(float speedMs, bool centerPartIntact) =>
        centerPartIntact && speedMs <= MaxHoistDeploySpeedMs;

    public static bool ShouldAutoStowHoist(float speedMs, bool centerPartIntact) =>
        !centerPartIntact || speedMs > AutoStowHoistSpeedMs;
}

internal static class Sv78LinkageMath
{
    public const float DoorSlideAftM = 1.568f;
    public const float DoorPopOutM = 0.068f;

    public static Sv78Vec3 SolveScissorElbow(Sv78Vec3 upperPivot, Sv78Vec3 lowerPivot, Sv78Vec3 hingeAxis,
        float upperLength, float lowerLength)
    {
        Sv78Vec3 span = lowerPivot - upperPivot;
        float dist = span.Magnitude;
        if (dist < 1e-4f || upperLength < 1e-4f || lowerLength < 1e-4f) return (upperPivot + lowerPivot) * 0.5f;

        float reach = (dist * dist + upperLength * upperLength - lowerLength * lowerLength) / (2f * dist);
        reach = Math.Max(-upperLength, Math.Min(upperLength, reach));
        float height = (float)Math.Sqrt(Math.Max(0f, upperLength * upperLength - reach * reach));

        Sv78Vec3 dir = span * (1f / dist);
        // The pivots can pass each other vertically on a hard landing. A fixed pin axis
        // keeps the elbow on the same side of the linkage through that crossing.
        Sv78Vec3 ortho = Sv78Vec3.Cross(hingeAxis, dir).Normalized;
        if (ortho.SqrMagnitude < 1e-5f)
            ortho = Sv78Vec3.Cross(Math.Abs(dir.Y) > 0.9f
                ? new Sv78Vec3(1f, 0f, 0f) : new Sv78Vec3(0f, 1f, 0f), dir).Normalized;
        return upperPivot + dir * reach + ortho * height;
    }

    public static Sv78LiveryKind ResolveLivery(string factionName, string liveryKeyName)
    {
        if (!string.IsNullOrEmpty(liveryKeyName))
        {
            if (liveryKeyName.IndexOf("HALYARD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("SAND", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Halyard;
            if (liveryKeyName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("BLACK", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Pala;
            if (liveryKeyName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("HEX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("BOSCALI", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Bdf;
            if (liveryKeyName.IndexOf("COLUMB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("CHARCOAL", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Columbian;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Pala;
            if (factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Bdf;
            if (factionName.IndexOf("Halyard", StringComparison.OrdinalIgnoreCase) >= 0) return Sv78LiveryKind.Halyard;
        }
        return Sv78LiveryKind.Columbian;
    }
}
