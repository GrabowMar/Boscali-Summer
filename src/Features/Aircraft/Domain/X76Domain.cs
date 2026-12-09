using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum X76FlightRequestMode : byte
{
    Auto = 0,
    Hover = 1,
    Tilt = 2,
    JetCruise = 3,
}

internal enum X76StopFoldPhase : byte
{
    VtolHover = 0,
    TiltTransition = 1,
    FeatherAndIndexStop = 2,
    StopFoldJetCruise = 3,
}

internal enum X76LiveryKind : byte
{
    Darpa = 0,
    Bdf = 1,
    Pala = 2,
    Sof = 3,
}

internal readonly struct X76Vec3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public X76Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static X76Vec3 operator +(X76Vec3 a, X76Vec3 b) => new X76Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static X76Vec3 operator -(X76Vec3 a, X76Vec3 b) => new X76Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static X76Vec3 operator *(X76Vec3 v, float s) => new X76Vec3(v.X * s, v.Y * s, v.Z * s);

    public float SqrMagnitude => X * X + Y * Y + Z * Z;
    public float Magnitude => (float)Math.Sqrt(SqrMagnitude);

    public X76Vec3 Normalized
    {
        get
        {
            float m = Magnitude;
            return m > 1e-6f ? new X76Vec3(X / m, Y / m, Z / m) : new X76Vec3(0f, 0f, 0f);
        }
    }

    public static float Dot(X76Vec3 a, X76Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static X76Vec3 Cross(X76Vec3 a, X76Vec3 b) =>
        new X76Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static float Distance(X76Vec3 a, X76Vec3 b) => (a - b).Magnitude;
}

internal sealed class X76StopFoldState
{
    public const float BladeIndexStepDeg = 72f;
    public const float HoverTiltDeg = 90f;
    public const float MaxBrakeTiltDeg = 105f;
    public const float CruiseDragMultiplier = 0.52f;

    public const float TiltSlewDegPerSec = 45f;
    public const float FeatherSlewDegPerSec = 90f;
    public const float FoldSlewDegPerSec = 60f;
    public const float PetalRatePerSec = 1.6f;
    public const float RpmSpoolPerSec = 0.9f;
    public const float RpmBrakePerSec = 0.85f;
    public const float NominalSpinDegPerSec = 900f;

    public X76StopFoldPhase Phase { get; private set; } = X76StopFoldPhase.VtolHover;
    public float TiltDeg { get; private set; } = HoverTiltDeg;
    public float FeatherDeg { get; private set; }
    public float FoldDeg { get; private set; }
    public float PetalsClosed { get; private set; }
    public float RotorRpmRatio { get; private set; } = 1f;
    public float RotorPhaseDeg { get; private set; }
    public float JetShare { get; private set; }
    public float DragMultiplier { get; private set; } = 1f;

    public bool IsStowedAndStopped =>
        Phase == X76StopFoldPhase.StopFoldJetCruise &&
        RotorRpmRatio <= 1e-4f &&
        FoldDeg >= 89.5f &&
        PetalsClosed >= 0.99f;

    public bool IsIndexed => IsPhaseIndexed(RotorPhaseDeg);

    public void Reset(X76StopFoldPhase initialPhase, float tiltDeg = HoverTiltDeg)
    {
        Phase = initialPhase;
        switch (initialPhase)
        {
            case X76StopFoldPhase.VtolHover:
                TiltDeg = Clamp(tiltDeg, 0f, MaxBrakeTiltDeg);
                FeatherDeg = 0f;
                FoldDeg = 0f;
                PetalsClosed = 0f;
                RotorRpmRatio = 1f;
                JetShare = 0f;
                DragMultiplier = 1f;
                break;
            case X76StopFoldPhase.TiltTransition:
                TiltDeg = Clamp(tiltDeg, 0f, HoverTiltDeg);
                FeatherDeg = 0f;
                FoldDeg = 0f;
                PetalsClosed = 0f;
                RotorRpmRatio = 1f;
                JetShare = (1f - Clamp01(TiltDeg / HoverTiltDeg)) * 0.25f;
                DragMultiplier = 1f;
                break;
            case X76StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                FoldDeg = 0f;
                PetalsClosed = 0f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                JetShare = 0.85f;
                DragMultiplier = 0.90f;
                break;
            case X76StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                FoldDeg = 90f;
                PetalsClosed = 1f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                JetShare = 1f;
                DragMultiplier = CruiseDragMultiplier;
                break;
        }
    }

    public void Step(
        X76StopFoldPhase targetPhase,
        float dt,
        float hoverTiltTargetDeg = HoverTiltDeg,
        float minForwardTiltDeg = 0f)
    {
        if (dt <= 0f) return;

        float forwardTiltFloor = Clamp(minForwardTiltDeg, 0f, HoverTiltDeg);
        if (targetPhase > Phase)
        {
            StepForward(targetPhase, dt, forwardTiltFloor);
        }
        else if (targetPhase < Phase)
        {
            StepReverse(targetPhase, dt, hoverTiltTargetDeg);
        }
        else
        {
            SettleCurrentPhase(dt, hoverTiltTargetDeg, forwardTiltFloor);
        }

        UpdateDerivedValues();
    }

    private void StepForward(X76StopFoldPhase targetPhase, float dt, float forwardTiltFloor)
    {
        switch (Phase)
        {
            case X76StopFoldPhase.VtolHover:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                PetalsClosed = MoveTowards(PetalsClosed, 0f, PetalRatePerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, HoverTiltDeg, TiltSlewDegPerSec * dt);
                if (TiltDeg <= HoverTiltDeg + 0.5f)
                    Phase = X76StopFoldPhase.TiltTransition;
                break;

            case X76StopFoldPhase.TiltTransition:
                FoldDeg = 0f;
                PetalsClosed = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
                if (TiltDeg <= 0.1f && forwardTiltFloor <= 0.1f && targetPhase >= X76StopFoldPhase.FeatherAndIndexStop)
                {
                    TiltDeg = 0f;
                    Phase = X76StopFoldPhase.FeatherAndIndexStop;
                }
                break;

            case X76StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = 0f;
                PetalsClosed = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 90f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 0f, RpmBrakePerSec * dt);
                AdvanceTowardBladeIndex(dt);
                if (FeatherDeg >= 89.5f && RotorRpmRatio <= 1e-4f && IsIndexed && targetPhase >= X76StopFoldPhase.StopFoldJetCruise)
                {
                    FeatherDeg = 90f;
                    RotorRpmRatio = 0f;
                    RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                    Phase = X76StopFoldPhase.StopFoldJetCruise;
                }
                break;

            case X76StopFoldPhase.StopFoldJetCruise:
                SettleCurrentPhase(dt, HoverTiltDeg, forwardTiltFloor);
                break;
        }
    }

    private void StepReverse(X76StopFoldPhase targetPhase, float dt, float hoverTiltTargetDeg)
    {
        switch (Phase)
        {
            case X76StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                PetalsClosed = MoveTowards(PetalsClosed, 0f, PetalRatePerSec * dt);
                if (PetalsClosed <= 0.45f)
                    FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                if (PetalsClosed <= 1e-4f && FoldDeg <= 0.1f)
                {
                    PetalsClosed = 0f;
                    FoldDeg = 0f;
                    Phase = X76StopFoldPhase.FeatherAndIndexStop;
                }
                break;

            case X76StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = 0f;
                PetalsClosed = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                if (FeatherDeg <= 0.1f && RotorRpmRatio >= 0.85f)
                {
                    FeatherDeg = 0f;
                    Phase = X76StopFoldPhase.TiltTransition;
                }
                break;

            case X76StopFoldPhase.TiltTransition:
                FoldDeg = 0f;
                PetalsClosed = 0f;
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                float goalTilt = targetPhase == X76StopFoldPhase.VtolHover
                    ? Clamp(hoverTiltTargetDeg, HoverTiltDeg, MaxBrakeTiltDeg)
                    : HoverTiltDeg;
                TiltDeg = MoveTowards(TiltDeg, goalTilt, TiltSlewDegPerSec * dt);
                if (TiltDeg >= HoverTiltDeg - 0.5f && targetPhase == X76StopFoldPhase.VtolHover)
                    Phase = X76StopFoldPhase.VtolHover;
                break;

            case X76StopFoldPhase.VtolHover:
                SettleCurrentPhase(dt, hoverTiltTargetDeg, 0f);
                break;
        }
    }

    private void SettleCurrentPhase(float dt, float hoverTiltTargetDeg, float forwardTiltFloor)
    {
        switch (Phase)
        {
            case X76StopFoldPhase.VtolHover:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                PetalsClosed = MoveTowards(PetalsClosed, 0f, PetalRatePerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, Clamp(hoverTiltTargetDeg, 45f, MaxBrakeTiltDeg), TiltSlewDegPerSec * dt);
                break;

            case X76StopFoldPhase.TiltTransition:
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                PetalsClosed = MoveTowards(PetalsClosed, 0f, PetalRatePerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 0f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 1f, RpmSpoolPerSec * dt);
                RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
                TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
                break;

            case X76StopFoldPhase.FeatherAndIndexStop:
                TiltDeg = 0f;
                FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
                PetalsClosed = MoveTowards(PetalsClosed, 0f, PetalRatePerSec * dt);
                FeatherDeg = MoveTowards(FeatherDeg, 90f, FeatherSlewDegPerSec * dt);
                RotorRpmRatio = MoveTowards(RotorRpmRatio, 0f, RpmBrakePerSec * dt);
                AdvanceTowardBladeIndex(dt);
                break;

            case X76StopFoldPhase.StopFoldJetCruise:
                TiltDeg = 0f;
                FeatherDeg = 90f;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                FoldDeg = MoveTowards(FoldDeg, 90f, FoldSlewDegPerSec * dt);
                if (FoldDeg >= 45f)
                    PetalsClosed = MoveTowards(PetalsClosed, 1f, PetalRatePerSec * dt);
                break;
        }
    }

    private void AdvanceTowardBladeIndex(float dt)
    {
        if (RotorRpmRatio > 0.12f)
        {
            RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
            return;
        }

        // Low-RPM indexing clutch: coast forward to the next 72-deg slot and lock cleanly.
        float norm = NormalizeAngle(RotorPhaseDeg);
        float remainder = norm % BladeIndexStepDeg;
        float deltaToSlot = remainder < 0.01f ? 0f : BladeIndexStepDeg - remainder;
        float step = Math.Max(110f, RotorRpmRatio * NominalSpinDegPerSec) * dt;
        if (deltaToSlot <= step)
            RotorPhaseDeg = NormalizeAngle(norm + deltaToSlot);
        else
            RotorPhaseDeg = NormalizeAngle(norm + step);
    }

    private void UpdateDerivedValues()
    {
        float foldNorm = Clamp01(FoldDeg / 90f);
        float featherNorm = Clamp01(FeatherDeg / 90f);
        float tiltNorm = Clamp01(TiltDeg / HoverTiltDeg);

        switch (Phase)
        {
            case X76StopFoldPhase.VtolHover:
                JetShare = 0f;
                DragMultiplier = 1f;
                break;
            case X76StopFoldPhase.TiltTransition:
                JetShare = (1f - tiltNorm) * 0.25f;
                DragMultiplier = 1f;
                break;
            case X76StopFoldPhase.FeatherAndIndexStop:
                JetShare = 0.25f + 0.60f * Clamp01(Math.Max(featherNorm, 1f - RotorRpmRatio));
                DragMultiplier = Lerp(1f, 0.88f, featherNorm);
                break;
            case X76StopFoldPhase.StopFoldJetCruise:
                float stowFactor = 0.70f * foldNorm + 0.30f * PetalsClosed;
                JetShare = 0.85f + 0.15f * stowFactor;
                DragMultiplier = Lerp(0.88f, CruiseDragMultiplier, stowFactor);
                break;
        }
    }

    public static float NormalizeAngle(float deg)
    {
        float m = deg % 360f;
        return m < 0f ? m + 360f : m;
    }

    public static float NearestIndexDeg(float deg)
    {
        float norm = NormalizeAngle(deg);
        int slot = (int)Math.Round(norm / BladeIndexStepDeg) % 5;
        return slot * BladeIndexStepDeg;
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

internal static class X76AutoModeScheduler
{
    public const float EnterTiltSpeedMs = 34f;
    public const float ExitTiltToHoverSpeedMs = 26f;
    public const float EnterJetCruiseSpeedMs = 92f;
    public const float ExitJetCruiseSpeedMs = 76f;
    public const float GearHoverAltM = 15f;

    public static float ResolveTransitionTiltFloorDeg(float speedMs)
    {
        if (speedMs <= 20f) return 62f;
        if (speedMs < 55f)
        {
            float t = (speedMs - 20f) / 35f;
            return 62f + (36f - 62f) * t;
        }
        if (speedMs < 88f)
        {
            float t = (speedMs - 55f) / 33f;
            return 36f * (1f - t);
        }
        return 0f;
    }

    public static X76StopFoldPhase ResolveTarget(
        X76FlightRequestMode request,
        X76StopFoldPhase currentPhase,
        float speedMs,
        float radarAltM,
        bool gearDown)
    {
        switch (request)
        {
            case X76FlightRequestMode.Hover:
                return X76StopFoldPhase.VtolHover;
            case X76FlightRequestMode.Tilt:
                return X76StopFoldPhase.TiltTransition;
            case X76FlightRequestMode.JetCruise:
                return X76StopFoldPhase.StopFoldJetCruise;
            default:
                break;
        }

        if (gearDown && radarAltM < GearHoverAltM && speedMs < EnterTiltSpeedMs)
            return X76StopFoldPhase.VtolHover;

        if (currentPhase == X76StopFoldPhase.StopFoldJetCruise)
        {
            if (speedMs < ExitTiltToHoverSpeedMs) return X76StopFoldPhase.VtolHover;
            return speedMs < ExitJetCruiseSpeedMs ? X76StopFoldPhase.TiltTransition : X76StopFoldPhase.StopFoldJetCruise;
        }

        if (speedMs >= EnterJetCruiseSpeedMs && (!gearDown || radarAltM > GearHoverAltM))
            return X76StopFoldPhase.StopFoldJetCruise;

        if (currentPhase == X76StopFoldPhase.VtolHover)
            return speedMs >= EnterTiltSpeedMs ? X76StopFoldPhase.TiltTransition : X76StopFoldPhase.VtolHover;

        return speedMs <= ExitTiltToHoverSpeedMs ? X76StopFoldPhase.VtolHover : X76StopFoldPhase.TiltTransition;
    }
}

internal static class X76OpsSafety
{
    public const float MaxHoistDeploySpeedMs = 45f;
    public const float AutoStowHoistSpeedMs = 50f;
    public const float MaxCargoRampSpeedMs = 95f;
    public const float AutoCloseRampSpeedMs = 102f;

    public static bool CanDeployHoist(float speedMs, bool centerPartIntact) =>
        centerPartIntact && speedMs <= MaxHoistDeploySpeedMs;

    public static bool ShouldAutoStowHoist(float speedMs, bool centerPartIntact) =>
        !centerPartIntact || speedMs > AutoStowHoistSpeedMs;

    public static bool CanOpenCargoRamp(float speedMs, bool tailPartIntact) =>
        tailPartIntact && speedMs <= MaxCargoRampSpeedMs;

    public static bool ShouldAutoCloseCargoRamp(float speedMs, bool tailPartIntact) =>
        !tailPartIntact || speedMs > AutoCloseRampSpeedMs;
}

internal static class X76LinkageMath
{
    public const float MinRampAngleDeg = 0f;
    public const float MaxRampAngleDeg = 32f;

    /// <summary>
    /// Solves the knee/elbow world position for an equal-arm 2-bar scissor linkage.
    /// </summary>
    public static X76Vec3 SolveScissorElbow(X76Vec3 upperPivot, X76Vec3 lowerPivot, X76Vec3 aftDirection, float armLength)
    {
        X76Vec3 span = lowerPivot - upperPivot;
        float dist = span.Magnitude;
        if (dist < 1e-4f || armLength < 1e-4f) return (upperPivot + lowerPivot) * 0.5f;

        float cosHalf = Math.Max(0.15f, Math.Min(0.995f, dist / (2f * armLength)));
        float sinHalf = (float)Math.Sqrt(Math.Max(0f, 1f - cosHalf * cosHalf));

        X76Vec3 dir = span * (1f / dist);
        // Project aftDirection orthogonal to span so elbow always bends cleanly aft.
        X76Vec3 ortho = (aftDirection - dir * X76Vec3.Dot(aftDirection, dir)).Normalized;
        if (ortho.SqrMagnitude < 1e-5f) ortho = new X76Vec3(0f, 0f, -1f);

        return upperPivot + dir * (armLength * cosHalf) + ortho * (armLength * sinHalf);
    }

    /// <summary>
    /// Computes hydraulic ramp cylinder distance and normalized stroke across [0, 32] deg ramp opening.
    /// </summary>
    public static float EvaluateRampCylinderStroke(
        X76Vec3 barrelAnchor,
        X76Vec3 rampHinge,
        X76Vec3 closedRodAnchor,
        float rampAngleDeg,
        out float cylinderLength)
    {
        float clamped = Math.Max(MinRampAngleDeg, Math.Min(MaxRampAngleDeg, rampAngleDeg));
        float rad = clamped * (float)(Math.PI / 180.0);
        // Ramp rotates downward around local X (-X right-hand: +angle swings aft tip down in -Z/+Y? Wait:
        // hinge at Y=-2.40, Z=-0.45, aft tip at Y=-5.20 -> rotating aft tip down (-Z) around +X is positive angle).
        X76Vec3 rel = closedRodAnchor - rampHinge;
        float c = (float)Math.Cos(rad);
        float s = (float)Math.Sin(rad);
        X76Vec3 rotated = new X76Vec3(rel.X, rel.Y * c - rel.Z * s, rel.Y * s + rel.Z * c);
        X76Vec3 openRodAnchor = rampHinge + rotated;

        cylinderLength = X76Vec3.Distance(barrelAnchor, openRodAnchor);
        return clamped / MaxRampAngleDeg;
    }

    public static X76LiveryKind ResolveLivery(string factionName, string liveryKeyName)
    {
        if (!string.IsNullOrEmpty(liveryKeyName))
        {
            if (liveryKeyName.IndexOf("SOF", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Sof;
            if (liveryKeyName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Pala;
            if (liveryKeyName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("BOSCALI", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Bdf;
            if (liveryKeyName.IndexOf("DARPA", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Darpa;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Pala;
            if (factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return X76LiveryKind.Bdf;
        }
        return X76LiveryKind.Darpa;
    }
}
