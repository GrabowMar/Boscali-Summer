using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>Handling preset bundling dual-regime cone widths, rate limits, and precision shaping.</summary>
public enum MouseAimPreset { Fighter = 0, Balanced = 1, Smooth = 2 }

/// <summary>Horizon auto-level policy when the aircraft nose is near the aim director.</summary>
public enum MouseAimAutoLevel { Off = 0, Gentle = 1, Horizon = 2 }

/// <summary>Policy for synchronizing the world aim director during manual keyboard flight overrides.</summary>
public enum MouseAimOverrideSync { Smart = 0, FollowNose = 1, HoldAim = 2 }

/// <summary>Visual density level for the diegetic mouse-aim HUD reticle.</summary>
public enum MouseAimReticleStyle { Tactical = 0, Minimal = 1, Off = 2 }

/// <summary>Active lifecycle and flight-regime state of the mouse-aim flight director.</summary>
public enum MouseAimState { Disabled = 0, SuspendedUi = 1, SuspendedGround = 2, ActiveFixedWing = 3, ActiveVtolBlend = 4, ActiveHelicopter = 5 }

/// <summary>Bitflags identifying which flight axes currently have active pilot keyboard/stick override.</summary>
[Flags]
public enum MouseAimOverrideAxes { None = 0, Pitch = 1, Roll = 2, Yaw = 4 }

/// <summary>Bitflags indicating active smart-instructor envelope protection or turn-plane gating.</summary>
[Flags]
public enum MouseAimEnvelopeFlags { None = 0, AoaLimit = 1, GLimit = 2, StallAssist = 4, BankGated = 8 }

/// <summary>Zero-allocation callback reading the latest mouse-aim HUD snapshot.</summary>
internal delegate void MouseAimSnapshotReader(out MouseAimHudSnapshot snapshot);

/// <summary>Live user configuration for the mouse-aim flight director and HUD reticle.</summary>
public struct MouseAimConfig
{
    public bool Enabled;
    public MouseAimPreset Preset;
    public float Sensitivity;       // 0.25..2.50, default 1.00
    public bool InvertY;            // false = mouse UP aims UP (natural cursor)
    public MouseAimAutoLevel AutoLevel;
    public MouseAimOverrideSync OverrideSync;
    public bool EnvelopeLimit;
    public MouseAimReticleStyle ReticleStyle;
    public float ReticleOpacity;    // 0.20..1.00, default 0.85

    public static MouseAimConfig Default => new MouseAimConfig
    {
        Enabled = false,
        Preset = MouseAimPreset.Balanced,
        Sensitivity = 1f,
        InvertY = false,
        AutoLevel = MouseAimAutoLevel.Gentle,
        OverrideSync = MouseAimOverrideSync.Smart,
        EnvelopeLimit = true,
        ReticleStyle = MouseAimReticleStyle.Tactical,
        ReticleOpacity = 0.85f,
    };
}

/// <summary>Pure aircraft physics and airframe telemetry sampled each fixed step in Unity LH world space.</summary>
internal struct MouseAimTelemetry
{
    public Vec3 Forward, Right, Up;       // unit world vectors of cockpit (Unity LH: +X right, +Y up, +Z fwd)
    public Vec3 VelocityWorld;            // world velocity m/s
    public float IasMps;                  // indicated/equivalent airspeed m/s
    public float RefSpeedMps;             // reference corner/cruise speed m/s (e.g. 140..180)
    public float StallSpeedMps;           // stall speed m/s
    public float TakeoffSpeedMps;         // liftoff speed m/s
    public float RadarAltM;               // radar altitude above ground m
    public float AoaDeg;                  // angle of attack deg (+nose above airflow)
    public float AoaCritDeg;              // critical AoA deg (e.g. 22..28)
    public float SideslipDeg;             // sideslip beta deg (+wind from right)
    public float LoadFactorG;             // current normal G load (+1 level)
    public float MaxG;                    // airframe positive G limit (e.g. 9f)
    public float RollRateP;               // rad/s, + = roll right (right wing down)
    public float PitchRateQ;              // rad/s, + = pitch up (nose up)
    public float YawRateR;                // rad/s, + = yaw right (nose right)
    public float MaxRollRateRad;          // from FBW (e.g. 3.5 rad/s), <=0 uses preset default
    public bool FbwActive;                // true when game FlyByWire / HeloFlyByWire is active
    public bool IsHelicopter;             // HeloControlsFilter / PilotType.Helo
    public bool IsVtol;                   // Tiltwing / VTOL
    public float NozzleAngleDeg;          // 0 = forward cruise, 90 = vertical hover
    public bool AutoHoverActive;          // aircraft.IsAutoHoverEnabled()
    public bool GearDeployed;
    public bool WeightOnWheels;
    public bool UiSuspended;              // pause/map/menu/cursor/G-LOC/autopilot/unit-control
}

/// <summary>Pilot keyboard/HOTAS override axes and free-look state in aviation sign conventions.</summary>
public struct MouseAimManualInput
{
    public float PitchUp;   // [-1, 1], +1 = pilot pulling nose UP
    public float RollRight; // [-1, 1], +1 = pilot rolling RIGHT
    public float YawRight;  // [-1, 1], +1 = pilot yawing RIGHT
    public bool FreeLook;
}

/// <summary>Fixed-step flight-director control commands and live instructor diagnostics.</summary>
public struct MouseAimOutput
{
    public bool Active;                 // true if Runtime should apply PitchUp/RollRight/YawRight to ControlInputs
    public MouseAimState State;
    public float PitchUp;               // [-1, 1], +1 = nose UP (Runtime negates into controlInputs.pitch)
    public float RollRight;             // [-1, 1], +1 = roll RIGHT
    public float YawRight;              // [-1, 1], +1 = yaw RIGHT
    public float ErrorDeg;
    public float Saturation01;          // 0..1 envelope saturation (0 below 75%, 1 at 100%)
    public MouseAimEnvelopeFlags EnvelopeFlags;
    public MouseAimOverrideAxes OverrideAxes;
    public float VisibilityAlpha;       // 0..1 smooth liftoff/suspend HUD fade
}

/// <summary>Read-only frame snapshot consumed by the HUD presentation layer.</summary>
internal struct MouseAimHudSnapshot
{
    public bool Visible;
    public float VisibilityAlpha;
    public MouseAimState State;
    public MouseAimReticleStyle ReticleStyle;
    public float Opacity;
    public Vec3 AimDirWorld;
    public Vec3 NoseDirWorld;
    public float ErrorDeg;
    public float Saturation01;
    public MouseAimEnvelopeFlags EnvelopeFlags;
    public MouseAimOverrideAxes OverrideAxes;
    public bool FreeLookActive;
    public bool Zoomed;
    public bool IsFirstPerson;
    public bool SuppressBoresightPipper;
    public bool IsVtolOrHeli;
    public float RollRad;
}

/// <summary>Mutable value-type state for the mouse-aim director, override ramps, trim integrators, and camera up transport.</summary>
internal struct MouseAimControllerState
{
    public Vec3 AimDir;
    public Vec3 AimUp;
    public float LastRollSign;
    public float RollHoldTimer;
    public float PitchRelBlend;
    public float RollRelBlend;
    public float YawRelBlend;
    public float LiftoffFade;
    public float UiSuspendElapsed;
    public float PitchTrim;
    public float RollTrim;
    public float YawTrim;
    public float PrevP;
    public float PrevQ;
    public float PrevR;
    public float FilteredDP;
    public float FilteredDQ;
    public float FilteredDR;
    public float FreeLookBlend;
    public Vec3 CamUpWorld;
    public Vec3 PrevCamLookDir;
    public bool CamUpInitialized;
    public bool RatesPrimed;
    public bool WasGroundSuspended;
    public bool WasSyncingAim;
    public bool Initialized;
}

/// <summary>Minimal pure unit quaternion supporting singularity-free axis-angle and vector-to-vector rotations.</summary>
internal readonly struct Quat4
{
    public readonly float X, Y, Z, W;

    public Quat4(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    public static Quat4 Identity => new Quat4(0f, 0f, 0f, 1f);

    /// <summary>Builds a unit quaternion rotating by angleRad around unit axis using algebraic (Vec3.Cross) handedness.</summary>
    public static Quat4 FromAxisAngle(Vec3 axis, float angleRad)
    {
        float lenSq = axis.SqrLength;
        if (lenSq < 1e-12f || !Scalar.IsFinite(angleRad) || MathF.Abs(angleRad) < 1e-8f)
            return Identity;
        float invLen = 1f / MathF.Sqrt(lenSq);
        float half = angleRad * 0.5f;
        float s = MathF.Sin(half) * invLen;
        float c = MathF.Cos(half);
        return new Quat4(axis.X * s, axis.Y * s, axis.Z * s, c);
    }

    /// <summary>Builds the shortest-arc rotation from unit vector fromDir to unit vector toDir.</summary>
    public static Quat4 FromToRotation(Vec3 fromDir, Vec3 toDir, Vec3 fallbackAxis)
    {
        float dot = Scalar.Clamp(Vec3.Dot(fromDir, toDir), -1f, 1f);
        if (dot > 0.999999f) return Identity;
        if (dot < -0.999999f)
        {
            Vec3 axis = fallbackAxis.SqrLength > 1e-6f ? fallbackAxis.Normalized : AnyPerp(fromDir);
            return new Quat4(axis.X, axis.Y, axis.Z, 0f);
        }
        Vec3 cross = Vec3.Cross(fromDir, toDir);
        float w = 1f + dot;
        float inv = 1f / MathF.Sqrt(cross.SqrLength + w * w);
        return new Quat4(cross.X * inv, cross.Y * inv, cross.Z * inv, w * inv);
    }

    /// <summary>Rotates vector v by this unit quaternion.</summary>
    public Vec3 Rotate(Vec3 v)
    {
        Vec3 qv = new Vec3(X, Y, Z);
        Vec3 t = Vec3.Cross(qv, v) * 2f;
        return v + t * W + Vec3.Cross(qv, t);
    }

    internal static Vec3 AnyPerp(Vec3 n)
    {
        Vec3 seed = MathF.Abs(n.Y) < 0.9f ? Vec3.Up : Vec3.Right;
        Vec3 p = Vec3.Cross(seed, n);
        return p.SqrLength > 1e-8f ? p.Normalized : Vec3.Forward;
    }
}

/// <summary>
/// Pure C# clean-room Mouse Aim ("Smart Instructor") flight control solver and parallel-transport camera frame math.
/// </summary>
internal static class MouseAimSolver
{
    public const float OverrideThreshold = 0.08f;
    public const float ReleaseBlendSeconds = 0.18f;
    public const float LiftoffFadeSeconds = 0.35f;
    public const float UiResyncSeconds = 0.40f;
    public const float GentleRollHoldSeconds = 0.75f;
    public const float HorizonRollHoldSeconds = 1.20f;
    public const float MaxFineAimYaw = 0.28f;
    private const float BaseDegPerMouseUnit = 1.0f;

    private readonly struct PresetTuning
    {
        public readonly float FineConeRad;
        public readonly float BankConeRad;
        public readonly float PushMaxRad;
        public readonly float TurnAccelGain;
        public readonly float MaxRollRate;
        public readonly float MaxPitchRate;
        public readonly float MaxYawRate;
        public readonly float RollAccel;
        public readonly float PitchAccel;
        public readonly float YawAccel;
        public readonly float RollKp;
        public readonly float PitchKp;
        public readonly float YawKp;
        public readonly float MicroMinGain;

        public PresetTuning(
            float fineDeg, float bankDeg, float pushDeg, float turnGain,
            float maxRollDegS, float maxPitchDegS, float maxYawDegS,
            float rollAccel, float pitchAccel, float yawAccel,
            float rollKp, float pitchKp, float yawKp, float microMin)
        {
            FineConeRad = fineDeg * Scalar.Deg2Rad;
            BankConeRad = bankDeg * Scalar.Deg2Rad;
            PushMaxRad = pushDeg * Scalar.Deg2Rad;
            TurnAccelGain = turnGain;
            MaxRollRate = maxRollDegS * Scalar.Deg2Rad;
            MaxPitchRate = maxPitchDegS * Scalar.Deg2Rad;
            MaxYawRate = maxYawDegS * Scalar.Deg2Rad;
            RollAccel = rollAccel;
            PitchAccel = pitchAccel;
            YawAccel = yawAccel;
            RollKp = rollKp;
            PitchKp = pitchKp;
            YawKp = yawKp;
            MicroMinGain = microMin;
        }
    }

    private static PresetTuning TuningOf(MouseAimPreset preset)
    {
        switch (preset)
        {
            case MouseAimPreset.Fighter:
                return new PresetTuning(4f, 14f, 16f, 2.4f, 220f, 95f, 45f, 14.0f, 8.5f, 5.5f, 5.5f, 4.5f, 3.2f, 0.75f);
            case MouseAimPreset.Smooth:
                return new PresetTuning(7f, 24f, 26f, 1.3f, 125f, 55f, 30f, 7.0f, 4.5f, 3.0f, 3.6f, 2.8f, 2.1f, 0.55f);
            default:
                return new PresetTuning(5f, 18f, 20f, 1.8f, 170f, 75f, 38f, 10.0f, 6.2f, 4.0f, 4.5f, 3.6f, 2.6f, 0.65f);
        }
    }

    /// <summary>Anchors the aim director frame cleanly onto the supplied aircraft forward and dorsal up vectors.</summary>
    public static void Anchor(ref MouseAimControllerState st, Vec3 forward, Vec3 up)
    {
        Vec3 fwd = SafeNormalize(forward, Vec3.Forward);
        Vec3 perpUp = ProjectPerp(up, fwd);
        if (perpUp.SqrLength < 1e-4f)
            perpUp = ProjectPerp(Vec3.Up, fwd);
        if (perpUp.SqrLength < 1e-4f)
            perpUp = Quat4.AnyPerp(fwd);
        st.AimDir = fwd;
        st.AimUp = perpUp.Normalized;
        st.LastRollSign = st.LastRollSign < 0f ? -1f : 1f;
        st.PitchRelBlend = 1f;
        st.RollRelBlend = 1f;
        st.YawRelBlend = 1f;
        st.PitchTrim = 0f;
        st.RollTrim = 0f;
        st.YawTrim = 0f;
        st.FilteredDP = 0f;
        st.FilteredDQ = 0f;
        st.FilteredDR = 0f;
        st.RatesPrimed = false;
        st.WasSyncingAim = false;
        st.Initialized = true;
    }

    /// <summary>
    /// Integrates 2D mouse delta into the world-space aim director using perspective FOV scaling, a velocity-weighted
    /// precision curve, and singularity-free axis-angle rotation in the active screen basis. The delta is raw mouse
    /// movement this frame; <paramref name="dt"/> only measures hand speed for the curve.
    /// </summary>
    public static void ApplyMouseDelta(
        ref MouseAimControllerState st,
        in MouseAimConfig cfg,
        float mouseDx,
        float mouseDy,
        float dt,
        float currentFovDeg,
        float refFovDeg,
        Vec3 camRight,
        Vec3 camUp)
    {
        if (!st.Initialized)
            Anchor(ref st, Vec3.Forward, Vec3.Up);
        if (!Scalar.IsFinite(mouseDx) || !Scalar.IsFinite(mouseDy))
            return;
        if (MathF.Abs(mouseDx) < 1e-7f && MathF.Abs(mouseDy) < 1e-7f)
            return;

        float safeDt = Scalar.IsFinite(dt) && dt > 1e-4f ? Scalar.Clamp(dt, 1e-4f, 0.25f) : (1f / 60f);
        float sens = Scalar.IsFinite(cfg.Sensitivity) ? Scalar.Clamp(cfg.Sensitivity, 0.25f, 2.50f) : 1f;

        float curFov = Scalar.IsFinite(currentFovDeg) ? Scalar.Clamp(currentFovDeg, 2f, 140f) : 60f;
        float refFov = Scalar.IsFinite(refFovDeg) ? Scalar.Clamp(refFovDeg, 10f, 140f) : 60f;
        float fovScale = MathF.Tan(curFov * 0.5f * Scalar.Deg2Rad) / MathF.Tan(refFov * 0.5f * Scalar.Deg2Rad);

        float dySigned = cfg.InvertY ? -mouseDy : mouseDy;
        // Measure hand speed before FOV scaling so screen-pixel travel per cm of mouse motion is FOV-invariant.
        float handDeg = MathF.Sqrt(mouseDx * mouseDx + dySigned * dySigned) * BaseDegPerMouseUnit * sens;
        PresetTuning tuning = TuningOf(cfg.Preset);
        float speedDegS = handDeg / safeDt;
        float curveGain = Scalar.Lerp(tuning.MicroMinGain, 1f, Scalar.SmoothStep(8f, 45f, speedDegS));

        float scaleRad = BaseDegPerMouseUnit * sens * fovScale * curveGain * Scalar.Deg2Rad;
        float dxRad = mouseDx * scaleRad;
        float dyRad = dySigned * scaleRad;
        float stepMag = MathF.Sqrt(dxRad * dxRad + dyRad * dyRad);
        if (stepMag < 1e-8f) return;

        // Clamp extreme single-frame spikes (e.g. alt-tab cursor jump) to a safe maximum turn.
        const float MaxStepRad = 1.2f;
        if (stepMag > MaxStepRad)
        {
            float scale = MaxStepRad / stepMag;
            dxRad *= scale;
            dyRad *= scale;
            stepMag = MaxStepRad;
        }

        Vec3 aim = SafeNormalize(st.AimDir, Vec3.Forward);

        // Build orthonormal screen tangent basis (rS = right, uS = up) orthogonal to aim.
        // In Unity LH with algebraic Vec3.Cross: Cross(Up, Forward) = Right, Cross(Forward, Right) = Up.
        Vec3 uS = ProjectPerp(camUp, aim);
        Vec3 rS;
        if (uS.SqrLength > 1e-4f)
        {
            uS = uS.Normalized;
            rS = Vec3.Cross(uS, aim).Normalized;
        }
        else
        {
            rS = ProjectPerp(camRight, aim);
            if (rS.SqrLength < 1e-4f)
                rS = ProjectPerp(st.AimUp, aim);
            if (rS.SqrLength < 1e-4f)
                rS = Quat4.AnyPerp(aim);
            rS = rS.Normalized;
            uS = Vec3.Cross(aim, rS).Normalized;
        }

        // Cross(+uS, aim) = +rS (mouseDx > 0 rotates aim right); Cross(-rS, aim) = +uS (mouseDy > 0 rotates aim up).
        Vec3 omega = uS * dxRad - rS * dyRad;
        float angle = omega.Length;
        if (angle < 1e-8f) return;

        Quat4 dq = Quat4.FromAxisAngle(omega / angle, angle);
        Vec3 nextAim = SafeNormalize(dq.Rotate(aim), aim);
        Vec3 nextUp = ProjectPerp(dq.Rotate(st.AimUp), nextAim);
        if (nextUp.SqrLength < 1e-4f)
            nextUp = ProjectPerp(uS, nextAim);
        if (nextUp.SqrLength < 1e-4f)
            nextUp = Quat4.AnyPerp(nextAim);

        st.AimDir = nextAim;
        st.AimUp = nextUp.Normalized;
    }

    /// <summary>
    /// Executes one fixed-step iteration of the clean-room Mouse Aim instructor across fixed-wing, VTOL, and helicopter
    /// regimes with dynamic-pressure scheduling, envelope protection, and seamless keyboard overrides.
    /// </summary>
    public static MouseAimOutput Step(
        ref MouseAimControllerState st,
        in MouseAimConfig cfg,
        in MouseAimTelemetry tel,
        in MouseAimManualInput manual,
        float dt)
    {
        Vec3 fwd = SafeNormalize(tel.Forward, Vec3.Forward);
        Vec3 up = ProjectPerp(tel.Up, fwd);
        if (up.SqrLength < 1e-4f) up = Quat4.AnyPerp(fwd);
        up = up.Normalized;
        Vec3 right = ProjectPerp(tel.Right, fwd);
        if (right.SqrLength < 1e-4f) right = Vec3.Cross(up, fwd);
        right = right.Normalized;

        if (!st.Initialized)
            Anchor(ref st, fwd, up);

        float safeDt = Scalar.IsFinite(dt) && dt > 1e-5f ? Scalar.Clamp(dt, 1e-5f, 0.1f) : (1f / 60f);

        if (!cfg.Enabled)
        {
            Anchor(ref st, fwd, up);
            st.LiftoffFade = 0f;
            st.UiSuspendElapsed = 0f;
            st.WasGroundSuspended = false;
            return new MouseAimOutput { Active = false, State = MouseAimState.Disabled, VisibilityAlpha = 0f };
        }

        if (tel.UiSuspended)
        {
            st.UiSuspendElapsed += safeDt;
            st.PitchTrim = 0f;
            st.RollTrim = 0f;
            st.YawTrim = 0f;
            st.RatesPrimed = false;
            if (st.UiSuspendElapsed >= UiResyncSeconds)
                Anchor(ref st, fwd, up);
            return new MouseAimOutput { Active = false, State = MouseAimState.SuspendedUi, VisibilityAlpha = 0f };
        }
        st.UiSuspendElapsed = 0f;

        if (IsGroundOrFlareSuspended(in tel, in manual))
        {
            Anchor(ref st, fwd, up);
            st.LiftoffFade = 0f;
            st.WasGroundSuspended = true;
            return new MouseAimOutput { Active = false, State = MouseAimState.SuspendedGround, VisibilityAlpha = 0f };
        }

        // Smooth 0.35 s liftoff ramp when transitioning off the runway; immediate full authority on air-spawns.
        if (st.WasGroundSuspended)
        {
            st.LiftoffFade = Scalar.Clamp01(st.LiftoffFade + safeDt / LiftoffFadeSeconds);
            if (st.LiftoffFade >= 1f) st.WasGroundSuspended = false;
        }
        else if (st.LiftoffFade <= 0f)
        {
            st.LiftoffFade = 1f;
        }
        float liftoffAuthority = AvEase.EaseOutCubic(st.LiftoffFade);

        // Track filtered body angular accelerations (derivative-on-measurement, zero cursor-snap kick).
        float pMeas = FiniteOrZero(tel.RollRateP);
        float qMeas = FiniteOrZero(tel.PitchRateQ);
        float rMeas = FiniteOrZero(tel.YawRateR);
        UpdateFilteredRateDerivatives(ref st, pMeas, qMeas, rMeas, safeDt);

        // Keyboard / stick override detection & release blends.
        float manPitch = Scalar.Clamp(FiniteOrZero(manual.PitchUp), -1f, 1f);
        float manRoll = Scalar.Clamp(FiniteOrZero(manual.RollRight), -1f, 1f);
        float manYaw = Scalar.Clamp(FiniteOrZero(manual.YawRight), -1f, 1f);

        bool ovrPitch = MathF.Abs(manPitch) > OverrideThreshold;
        bool ovrRoll = MathF.Abs(manRoll) > OverrideThreshold;
        bool ovrYaw = MathF.Abs(manYaw) > OverrideThreshold;

        MouseAimOverrideAxes ovrAxes = MouseAimOverrideAxes.None;
        if (ovrPitch) ovrAxes |= MouseAimOverrideAxes.Pitch;
        if (ovrRoll) ovrAxes |= MouseAimOverrideAxes.Roll;
        if (ovrYaw) ovrAxes |= MouseAimOverrideAxes.Yaw;

        if (ovrRoll)
            st.RollHoldTimer = cfg.AutoLevel == MouseAimAutoLevel.Horizon ? HorizonRollHoldSeconds : GentleRollHoldSeconds;
        else
            st.RollHoldTimer = MathF.Max(0f, st.RollHoldTimer - safeDt);

        st.PitchRelBlend = ovrPitch ? 0f : Scalar.Clamp01(st.PitchRelBlend + safeDt / ReleaseBlendSeconds);
        st.RollRelBlend = ovrRoll ? 0f : Scalar.Clamp01(st.RollRelBlend + safeDt / ReleaseBlendSeconds);
        st.YawRelBlend = ovrYaw ? 0f : Scalar.Clamp01(st.YawRelBlend + safeDt / ReleaseBlendSeconds);

        float wPitchRel = AvEase.EaseOutCubic(st.PitchRelBlend);
        float wRollRel = AvEase.EaseOutCubic(st.RollRelBlend);
        float wYawRel = AvEase.EaseOutCubic(st.YawRelBlend);

        st.FreeLookBlend = Scalar.Lerp(st.FreeLookBlend, manual.FreeLook ? 1f : 0f, AvEase.DampFactor(12f, safeDt));

        // Smart cursor synchronization during keyboard overrides (eliminates violent snap-back on key release).
        bool syncAim = !manual.FreeLook && (
            (cfg.OverrideSync == MouseAimOverrideSync.Smart && (ovrPitch || ovrYaw)) ||
            (cfg.OverrideSync == MouseAimOverrideSync.FollowNose && (ovrPitch || ovrRoll || ovrYaw)));

        if (syncAim)
        {
            float alpha = AvEase.DampFactor(18f, safeDt);
            st.AimDir = SafeNormalize(Vec3.Lerp(st.AimDir, fwd, alpha), fwd);
            Vec3 syncedUp = ProjectPerp(Vec3.Lerp(st.AimUp, up, alpha), st.AimDir);
            st.AimUp = syncedUp.SqrLength > 1e-4f ? syncedUp.Normalized : Quat4.AnyPerp(st.AimDir);
            st.WasSyncingAim = true;
        }
        else if (st.WasSyncingAim)
        {
            // Snap cleanly onto live nose at override release so zero residual snap-back torque occurs.
            st.AimDir = fwd;
            st.AimUp = up;
            st.WasSyncingAim = false;
        }

        Vec3 aimDir = SafeNormalize(st.AimDir, fwd);
        float dF = Vec3.Dot(aimDir, fwd);
        float dR = Vec3.Dot(aimDir, right);
        float dU = Vec3.Dot(aimDir, up);
        float rho = MathF.Sqrt(dR * dR + dU * dU);
        float thetaErr = MathF.Atan2(rho, dF);
        float errorDeg = thetaErr * Scalar.Rad2Deg;

        // Current horizon bank angle: + = right wing down (Dot(right, WorldUp) < 0, Dot(up, WorldUp) > 0).
        float phiCur = MathF.Atan2(-right.Y, up.Y);
        float absPitchSin = MathF.Abs(fwd.Y);
        float ias = MathF.Max(0f, FiniteOrZero(tel.IasMps));
        float refSpeed = tel.RefSpeedMps > 20f ? tel.RefSpeedMps : 150f;
        float stallSpeed = tel.StallSpeedMps > 5f ? tel.StallSpeedMps : 45f;

        // Dynamic-pressure gain schedule: full inversion for raw aero, moderated when native FBW is active.
        float qScale = tel.FbwActive
            ? Scalar.Clamp(MathF.Pow(refSpeed / MathF.Max(ias, stallSpeed * 0.7f), 0.35f), 0.75f, 1.30f)
            : Scalar.Clamp(MathF.Pow(refSpeed / MathF.Max(ias, stallSpeed * 0.6f), 1.35f), 0.25f, 2.20f);

        PresetTuning tuning = TuningOf(cfg.Preset);
        float wMaxRoll = tel.MaxRollRateRad > 0.25f ? MathF.Min(tuning.MaxRollRate, tel.MaxRollRateRad) : tuning.MaxRollRate;

        // Compute live AoA / G saturation telemetry (0 below 75%, 1 at 100%).
        float aoaCrit = tel.AoaCritDeg > 4f ? tel.AoaCritDeg : 22f;
        float maxG = tel.MaxG > 1.5f ? tel.MaxG : 9f;
        float signedAoa = FiniteOrZero(tel.AoaDeg);
        float absAoa = MathF.Abs(signedAoa);
        float posG = MathF.Max(0f, FiniteOrZero(tel.LoadFactorG));
        float aoaRatio = absAoa / aoaCrit;
        float gRatio = posG / maxG;
        float saturation01 = Scalar.SmoothStep(0.75f, 1.00f, MathF.Max(aoaRatio, gRatio));

        MouseAimState activeState;
        MouseAimEnvelopeFlags envFlags = MouseAimEnvelopeFlags.None;
        float cmdPitch, cmdRoll, cmdYaw;

        if (tel.IsHelicopter)
        {
            activeState = MouseAimState.ActiveHelicopter;
            StepHelicopter(
                in tel, in tuning, fwd, right, up, aimDir, phiCur, ias,
                pMeas, qMeas, rMeas, wMaxRoll, qScale,
                out cmdPitch, out cmdRoll, out cmdYaw);
        }
        else
        {
            float muFwd = 1f;
            if (tel.IsVtol)
            {
                float vHover = stallSpeed * 0.45f;
                float vCruise = stallSpeed * 1.25f;
                float muSpeed = Scalar.SmoothStep(vHover, vCruise, ias);
                float muNozzle = 1f - Scalar.SmoothStep(30f, 70f, MathF.Max(0f, FiniteOrZero(tel.NozzleAngleDeg)));
                muFwd = tel.AutoHoverActive ? 0f : (muSpeed * muNozzle);
            }

            StepFixedWing(
                ref st, in cfg, in tel, in tuning,
                fwd, right, up, aimDir, dF, dR, dU, rho, thetaErr,
                phiCur, absPitchSin, ias, refSpeed, stallSpeed,
                pMeas, qMeas, rMeas, wMaxRoll, qScale,
                aoaRatio, gRatio, signedAoa, absAoa, aoaCrit, ovrPitch, ovrRoll, ovrYaw, safeDt,
                out float fwPitch, out float fwRoll, out float fwYaw, out envFlags);

            if (tel.IsVtol && muFwd < 0.98f)
            {
                activeState = MouseAimState.ActiveVtolBlend;
                StepVtolHover(
                    in tel, fwd, right, up, aimDir, phiCur,
                    pMeas, qMeas, rMeas,
                    out float hvPitch, out float hvRoll, out float hvYaw);

                cmdPitch = Scalar.Lerp(hvPitch, fwPitch, muFwd);
                cmdRoll = Scalar.Lerp(hvRoll, fwRoll, muFwd);
                cmdYaw = Scalar.Lerp(hvYaw, fwYaw, muFwd);
                if (muFwd < 0.25f) envFlags &= ~MouseAimEnvelopeFlags.BankGated;
            }
            else
            {
                activeState = MouseAimState.ActiveFixedWing;
                cmdPitch = fwPitch;
                cmdRoll = fwRoll;
                cmdYaw = fwYaw;
            }
        }

        // Apply liftoff authority fade and per-axis manual override handoff (100% immediate pilot authority on override).
        float finalPitch = ovrPitch ? manPitch : Scalar.Clamp(cmdPitch * wPitchRel * liftoffAuthority, -1f, 1f);
        float finalRoll = ovrRoll ? manRoll : Scalar.Clamp(cmdRoll * wRollRel * liftoffAuthority, -1f, 1f);
        float finalYaw = ovrYaw ? manYaw : Scalar.Clamp(cmdYaw * wYawRel * liftoffAuthority, -1f, 1f);

        return new MouseAimOutput
        {
            Active = true,
            State = activeState,
            PitchUp = finalPitch,
            RollRight = finalRoll,
            YawRight = finalYaw,
            ErrorDeg = errorDeg,
            Saturation01 = saturation01,
            EnvelopeFlags = envFlags,
            OverrideAxes = ovrAxes,
            VisibilityAlpha = liftoffAuthority,
        };
    }

    private static bool IsGroundOrFlareSuspended(in MouseAimTelemetry tel, in MouseAimManualInput manual)
    {
        if (tel.WeightOnWheels) return true;

        float radarAlt = FiniteOrZero(tel.RadarAltM);
        float ias = MathF.Max(0f, FiniteOrZero(tel.IasMps));
        bool hoverCapable = tel.IsHelicopter || (tel.IsVtol && FiniteOrZero(tel.NozzleAngleDeg) > 40f);
        if (hoverCapable)
            return tel.GearDeployed && radarAlt < 2.0f && ias < 8f;

        if (!tel.GearDeployed) return false;
        if (radarAlt < 2.5f) return true;

        float vTakeoff = tel.TakeoffSpeedMps > 5f
            ? tel.TakeoffSpeedMps
            : (tel.StallSpeedMps > 5f ? tel.StallSpeedMps * 1.15f : 45f);

        if (ias < 0.85f * vTakeoff && radarAlt < 15f)
            return true;

        // Landing flare: low AGL on approach with sinking velocity or flare pitch input.
        if (radarAlt < 25f && ias < 1.25f * vTakeoff && (tel.VelocityWorld.Y < -0.5f || manual.PitchUp > 0.1f))
            return true;

        return false;
    }

    private static void UpdateFilteredRateDerivatives(ref MouseAimControllerState st, float p, float q, float r, float dt)
    {
        if (!st.RatesPrimed)
        {
            st.PrevP = p;
            st.PrevQ = q;
            st.PrevR = r;
            st.FilteredDP = 0f;
            st.FilteredDQ = 0f;
            st.FilteredDR = 0f;
            st.RatesPrimed = true;
            return;
        }
        float alpha = AvEase.DampFactor(25f, dt); // ~40 ms low-pass for derivative-on-measurement
        st.FilteredDP += ((p - st.PrevP) / dt - st.FilteredDP) * alpha;
        st.FilteredDQ += ((q - st.PrevQ) / dt - st.FilteredDQ) * alpha;
        st.FilteredDR += ((r - st.PrevR) / dt - st.FilteredDR) * alpha;
        st.PrevP = p;
        st.PrevQ = q;
        st.PrevR = r;
    }

    private static void StepFixedWing(
        ref MouseAimControllerState st,
        in MouseAimConfig cfg,
        in MouseAimTelemetry tel,
        in PresetTuning tuning,
        Vec3 fwd, Vec3 right, Vec3 up, Vec3 aimDir,
        float dF, float dR, float dU, float rho, float thetaErr,
        float phiCur, float absPitchSin, float ias, float refSpeed, float stallSpeed,
        float pMeas, float qMeas, float rMeas, float wMaxRoll, float qScale,
        float aoaRatio, float gRatio, float signedAoa, float absAoa, float aoaCrit,
        bool ovrPitch, bool ovrRoll, bool ovrYaw, float dt,
        out float outPitch, out float outRoll, out float outYaw, out MouseAimEnvelopeFlags envFlags)
    {
        envFlags = MouseAimEnvelopeFlags.None;

        // Dual-regime weighting: 0 inside fine gunnery cone (no roll hunting), smoothly ramping to 1 in turn cone.
        float wTurn = Scalar.SmoothStep(tuning.FineConeRad, tuning.BankConeRad, thetaErr);
        float wFine = 1f - wTurn;

        float denomF = MathF.Max(dF, 0.2f);
        float ePitchFine = MathF.Atan2(dU, denomF);
        float eYawFine = MathF.Atan2(dR, denomF);

        // Horizon pitch fade: smoothly removes horizon tug as nose approaches ±90° vertical.
        float wPitchHoriz = 1f - Scalar.SmoothStep(0.75f, 0.94f, absPitchSin);
        float absPhiDeg = MathF.Abs(phiCur) * Scalar.Rad2Deg;

        // Smart push-vs-Split-S gate: small downward aims push gentle negative-G instead of flipping inverted.
        float wInvert = dU < 0f
            ? Scalar.SmoothStep(tuning.PushMaxRad, tuning.PushMaxRad + 14f * Scalar.Deg2Rad, thetaErr)
            : 1f;

        // Compute desired roll error (rad, + = roll right).
        float eRoll = 0f;
        float rollRateCap = wMaxRoll;

        // Upright preservation factor: prevents gravity compensation from fighting inverted or steep banked turns.
        float uprightFactor = cfg.AutoLevel == MouseAimAutoLevel.Horizon
            ? 1f
            : (1f - Scalar.SmoothStep(75f, 115f, absPhiDeg));

        if (wTurn > 1e-4f)
        {
            // Gravity-compensated centripetal lift vector perpendicular to nose.
            Vec3 aimPerp = aimDir - fwd * dF;
            float turnSpeed = MathF.Max(ias, refSpeed * 0.5f);
            float scaleLat = rho > 1e-5f ? (tuning.TurnAccelGain * turnSpeed * (thetaErr / rho)) : 0f;
            Vec3 aLat = aimPerp * scaleLat;

            // When target is slightly below nose within push allowance, suppress inverted roll demand in aLat.
            if (dU < 0f && wInvert < 1f)
            {
                float latUp = Vec3.Dot(aLat, up);
                if (latUp < 0f)
                    aLat -= up * (latUp * (1f - wInvert));
            }

            float wG = wPitchHoriz * uprightFactor;
            Vec3 aLift = aLat * wTurn + Vec3.Up * (Scalar.G * wG);
            float liftR = Vec3.Dot(aLift, right);
            float liftU = Vec3.Dot(aLift, up);
            float liftMag = MathF.Sqrt(liftR * liftR + liftU * liftU);

            if (liftMag > 0.05f * Scalar.G)
            {
                float rawRollErr = MathF.Atan2(liftR, liftU);
                eRoll = ApplySplitSHysteresis(ref st, rawRollErr, pMeas) * wTurn;
            }
        }

        // Auto-level policy when aligned inside fine cone (respects inverted flight & steep banks in Off/Gentle).
        if (wFine > 0.05f && cfg.AutoLevel != MouseAimAutoLevel.Off && st.RollHoldTimer <= 0f && wPitchHoriz > 0.1f)
        {
            bool allowLevel = cfg.AutoLevel == MouseAimAutoLevel.Horizon
                || (absPhiDeg < 55f && absPitchSin < 0.643f); // |pitch| < 40 deg, |bank| < 55 deg

            if (allowLevel)
            {
                float levelErr = ApplySplitSHysteresis(ref st, -phiCur, pMeas);
                // Blend level-off smoothly with fine-cone weight and cap roll speed so it never feels forceful.
                float gentleWeight = wFine * wPitchHoriz;
                eRoll += levelErr * gentleWeight;
                if (wTurn < 0.2f)
                    rollRateCap = MathF.Min(rollRateCap, 25f * Scalar.Deg2Rad);
            }
        }

        // Bank-gated pitch command: prevents off-plane corkscrew pulling while rolling into a hard turn.
        float absRollErrDeg = MathF.Abs(eRoll) * Scalar.Rad2Deg;
        float ePitchTurn;
        if (dU < 0f && wInvert < 0.99f)
        {
            // Push-over regime: blend negative-G push with positive-G Split-S pull once rolled past threshold.
            float pushPitch = MathF.Atan2(dU, denomF);
            float alignPull = Scalar.SmoothStep(75f, 20f, absRollErrDeg);
            float pullPitch = thetaErr * alignPull;
            ePitchTurn = Scalar.Lerp(pushPitch, pullPitch, wInvert);
            if (wInvert > 0.2f && absRollErrDeg > 55f)
                envFlags |= MouseAimEnvelopeFlags.BankGated;
        }
        else
        {
            float alignFactor = Scalar.SmoothStep(75f, 20f, absRollErrDeg);
            if (wTurn > 0.25f && absRollErrDeg > 55f)
                envFlags |= MouseAimEnvelopeFlags.BankGated;
            ePitchTurn = thetaErr * alignFactor;
        }

        float ePitch = Scalar.Lerp(ePitchFine, ePitchTurn, wTurn);

        // Outer loop: time-optimal square-root braking curve for fast crisp capture with zero overshoot.
        float pCmd = TimeOptimalRate(eRoll, tuning.RollKp, tuning.RollAccel, rollRateCap);
        float qCmd = TimeOptimalRate(ePitch, tuning.PitchKp, tuning.PitchAccel, tuning.MaxPitchRate);
        float rCmdFine = TimeOptimalRate(eYawFine, tuning.YawKp, tuning.YawAccel, tuning.MaxYawRate);

        // Inner rate loop (FBW-aware to avoid double-integrator PIO against native FlyByWire).
        float uRoll, uPitch;
        if (tel.FbwActive)
        {
            float rollRef = MathF.Max(wMaxRoll, 0.8f);
            float pitchRef = MathF.Max(tuning.MaxPitchRate, 0.5f);
            uRoll = qScale * (pCmd / rollRef + 0.35f * (pCmd - pMeas) / rollRef);
            uPitch = qScale * (qCmd / pitchRef + 0.45f * (qCmd - qMeas) / pitchRef);
            st.PitchTrim = 0f;
            st.RollTrim = 0f;
            st.YawTrim = 0f;
        }
        else
        {
            float rollErrRate = pCmd - pMeas;
            float pitchErrRate = qCmd - qMeas;
            float rollRaw = qScale * (0.45f * rollErrRate - 0.035f * st.FilteredDP + st.RollTrim);
            float pitchRaw = qScale * (0.85f * pitchErrRate - 0.055f * st.FilteredDQ + st.PitchTrim);

            bool rollUnsat = MathF.Abs(rollRaw) < 0.98f && !ovrRoll;
            bool pitchUnsat = MathF.Abs(pitchRaw) < 0.98f && !ovrPitch && aoaRatio < 0.75f && gRatio < 0.78f;

            if (rollUnsat)
                st.RollTrim = Scalar.Clamp(st.RollTrim + 0.08f * rollErrRate * dt, -0.20f, 0.20f);
            if (pitchUnsat)
                st.PitchTrim = Scalar.Clamp(st.PitchTrim + 0.14f * pitchErrRate * dt, -0.25f, 0.25f);

            uRoll = rollRaw;
            uPitch = pitchRaw;
        }

        // Anti-wobble yaw law:
        // SideslipDeg > 0 = wind from right (nose left of velocity); positive YawRight swings nose right -> damps beta -> 0!
        float betaRad = FiniteOrZero(tel.SideslipDeg) * Scalar.Deg2Rad;
        float kBeta = tel.FbwActive ? 1.15f : (1.50f * Scalar.Clamp(qScale, 0.4f, 1.5f));
        float kYawDamp = tel.FbwActive ? 0.40f : (0.65f * Scalar.Clamp(qScale, 0.4f, 1.5f));
        float uYawStab = kBeta * betaRad - kYawDamp * rMeas;

        // Fine-gunnery aim-yaw strictly gated inside fine cone, speed-tapered, and hard-capped at <= 0.28.
        float highSpeedTaper = 1f - 0.55f * Scalar.SmoothStep(refSpeed * 1.1f, refSpeed * 2.2f, ias);
        float yawAimRaw = tel.FbwActive
            ? (rCmdFine / MathF.Max(tuning.MaxYawRate, 0.4f)) * 0.65f * highSpeedTaper
            : (0.70f * qScale * (rCmdFine - rMeas) - 0.03f * st.FilteredDR) * highSpeedTaper;
        float uYawAim = wFine * Scalar.Clamp(yawAimRaw, -MaxFineAimYaw, MaxFineAimYaw);

        float uYaw = Scalar.Clamp(uYawStab + uYawAim, -1f, 1f);
        uRoll = Scalar.Clamp(uRoll, -1f, 1f);
        uPitch = Scalar.Clamp(uPitch, -1f, 1f);

        // Smart Instructor progressive envelope protection (bypassed immediately on keyboard pitch override).
        // Split positive vs negative AoA limiting so recovery toward zero AoA is never choked.
        if (cfg.EnvelopeLimit && !ovrPitch)
        {
            float posAoaRatio = MathF.Max(0f, signedAoa) / aoaCrit;
            float negAoaRatio = MathF.Max(0f, -signedAoa) / aoaCrit;
            float etaPosAoa = 1f - Scalar.SmoothStep(0.72f, 0.95f, posAoaRatio);
            float etaNegAoa = 1f - Scalar.SmoothStep(0.72f, 0.95f, negAoaRatio);
            float etaG = 1f - Scalar.SmoothStep(0.78f, 0.96f, gRatio);
            if (etaPosAoa < 0.99f || etaNegAoa < 0.99f) envFlags |= MouseAimEnvelopeFlags.AoaLimit;
            if (etaG < 0.99f) envFlags |= MouseAimEnvelopeFlags.GLimit;

            if (uPitch > 0f)
                uPitch *= MathF.Min(etaPosAoa, etaG);
            else if (uPitch < 0f)
                uPitch *= etaNegAoa;

            // Low-speed stall recovery assist: unload toward zero AoA + anti-spin roll damping.
            if (absAoa > aoaCrit && ias < 1.15f * stallSpeed)
            {
                float stallSev = Scalar.SmoothStep(aoaCrit, aoaCrit + 8f, absAoa);
                uPitch = signedAoa >= 0f
                    ? MathF.Min(uPitch, -0.35f * stallSev)
                    : MathF.Max(uPitch, +0.35f * stallSev);
                uRoll = Scalar.Clamp(-0.6f * pMeas, -0.5f, 0.5f);
                envFlags |= MouseAimEnvelopeFlags.StallAssist;
            }
        }

        outPitch = uPitch;
        outRoll = uRoll;
        outYaw = uYaw;
    }

    private static void StepVtolHover(
        in MouseAimTelemetry tel,
        Vec3 fwd, Vec3 right, Vec3 up, Vec3 aimDir, float phiCur,
        float pMeas, float qMeas, float rMeas,
        out float outPitch, out float outRoll, out float outYaw)
    {
        // Azimuth heading lock via hover yaw thrusters.
        Vec3 fwdH = fwd.Horizontal;
        Vec3 aimH = aimDir.Horizontal;
        float eHdg = 0f;
        if (fwdH.SqrLength > 1e-4f && aimH.SqrLength > 1e-4f)
        {
            fwdH = fwdH.Normalized;
            aimH = aimH.Normalized;
            Vec3 rightH = new Vec3(fwdH.Z, 0f, -fwdH.X); // Unity LH right in XZ plane
            eHdg = MathF.Atan2(Vec3.Dot(aimH, rightH), Vec3.Dot(aimH, fwdH));
        }
        float rCmd = TimeOptimalRate(eHdg, 2.2f, 3.0f, 1.15f);
        outYaw = Scalar.Clamp(rCmd / 1.15f + 0.35f * (rCmd - rMeas), -1f, 1f);

        // Bounded hover pitch attitude (±18 deg) so nose follows aim elevation smoothly without flipping.
        float curPitch = MathF.Asin(Scalar.Clamp(fwd.Y, -1f, 1f));
        float desPitch = Scalar.Clamp(MathF.Asin(Scalar.Clamp(aimDir.Y, -1f, 1f)), -18f * Scalar.Deg2Rad, 18f * Scalar.Deg2Rad);
        float qCmd = TimeOptimalRate(desPitch - curPitch, 2.4f, 3.2f, 0.85f);
        outPitch = Scalar.Clamp(qCmd / 0.85f + 0.35f * (qCmd - qMeas), -1f, 1f);

        // Level roll stabilization + gentle lateral drift damping.
        float vRight = Vec3.Dot(tel.VelocityWorld, right);
        float bankTarget = Scalar.Clamp(-vRight * 0.012f, -10f * Scalar.Deg2Rad, 10f * Scalar.Deg2Rad);
        float eRoll = Scalar.Wrap180((bankTarget - phiCur) * Scalar.Rad2Deg) * Scalar.Deg2Rad;
        float pCmd = TimeOptimalRate(eRoll, 2.8f, 4.0f, 1.1f);
        outRoll = Scalar.Clamp(pCmd / 1.1f + 0.35f * (pCmd - pMeas), -1f, 1f);
    }

    private static void StepHelicopter(
        in MouseAimTelemetry tel,
        in PresetTuning tuning,
        Vec3 fwd, Vec3 right, Vec3 up, Vec3 aimDir, float phiCur, float ias,
        float pMeas, float qMeas, float rMeas, float wMaxRoll, float qScale,
        out float outPitch, out float outRoll, out float outYaw)
    {
        // Smooth C1 transition from hover yaw-aim (<25 m/s) to forward coordinated cyclic bank-to-turn (>38 m/s).
        float muCruise = tel.AutoHoverActive ? 0f : Scalar.SmoothStep(25f, 38f, ias);

        // Cyclic pitch tracks elevation of aim director clamped to safe rotor envelope [-28, +22] deg.
        float curPitch = MathF.Asin(Scalar.Clamp(fwd.Y, -1f, 1f));
        float aimPitch = MathF.Asin(Scalar.Clamp(aimDir.Y, -1f, 1f));
        float desPitch = Scalar.Clamp(aimPitch, -28f * Scalar.Deg2Rad, 22f * Scalar.Deg2Rad);
        float qCmd = TimeOptimalRate(desPitch - curPitch, tuning.PitchKp * 0.75f, tuning.PitchAccel * 0.65f, MathF.Min(tuning.MaxPitchRate, 1.15f));
        outPitch = Scalar.Clamp(qScale * (qCmd / 1.15f + 0.40f * (qCmd - qMeas)), -1f, 1f);

        // Horizontal azimuth error.
        Vec3 fwdH = fwd.Horizontal;
        Vec3 aimH = aimDir.Horizontal;
        float eHdg = 0f;
        if (fwdH.SqrLength > 1e-4f && aimH.SqrLength > 1e-4f)
        {
            fwdH = fwdH.Normalized;
            aimH = aimH.Normalized;
            Vec3 rightH = new Vec3(fwdH.Z, 0f, -fwdH.X);
            eHdg = MathF.Atan2(Vec3.Dot(aimH, rightH), Vec3.Dot(aimH, fwdH));
        }

        // Hover regime: tail rotor points nose, cyclic roll holds level + mild lateral drift damping.
        float rCmdHover = TimeOptimalRate(eHdg, 2.5f, 3.5f, 1.35f);
        float hvYaw = Scalar.Clamp(rCmdHover / 1.35f + 0.35f * (rCmdHover - rMeas), -1f, 1f);

        float vRight = Vec3.Dot(tel.VelocityWorld, right);
        float hoverBankDes = Scalar.Clamp(-vRight * 0.015f, -12f * Scalar.Deg2Rad, 12f * Scalar.Deg2Rad);
        float hvRollErr = Scalar.Wrap180((hoverBankDes - phiCur) * Scalar.Rad2Deg) * Scalar.Deg2Rad;
        float hvRollCmd = TimeOptimalRate(hvRollErr, 2.8f, 4.0f, 1.2f);
        float hvRoll = Scalar.Clamp(hvRollCmd / 1.2f + 0.35f * (hvRollCmd - pMeas), -1f, 1f);

        // Cruise regime: coordinated cyclic bank-to-turn (±50 deg) + sideslip-damped tail rotor.
        float cruiseBankDes = Scalar.Clamp(eHdg * 1.6f, -50f * Scalar.Deg2Rad, 50f * Scalar.Deg2Rad);
        float crRollErr = Scalar.Wrap180((cruiseBankDes - phiCur) * Scalar.Rad2Deg) * Scalar.Deg2Rad;
        float rollCap = MathF.Min(wMaxRoll, 1.6f);
        float crRollCmd = TimeOptimalRate(crRollErr, tuning.RollKp * 0.7f, tuning.RollAccel * 0.6f, rollCap);
        float crRoll = Scalar.Clamp(qScale * (crRollCmd / rollCap + 0.35f * (crRollCmd - pMeas)), -1f, 1f);

        float betaRad = FiniteOrZero(tel.SideslipDeg) * Scalar.Deg2Rad;
        float wFine = 1f - Scalar.SmoothStep(tuning.FineConeRad, tuning.BankConeRad, MathF.Abs(eHdg));
        float crYaw = Scalar.Clamp(1.25f * betaRad - 0.45f * rMeas + wFine * Scalar.Clamp(eHdg * 1.4f, -MaxFineAimYaw, MaxFineAimYaw), -1f, 1f);

        outRoll = Scalar.Lerp(hvRoll, crRoll, muCruise);
        outYaw = Scalar.Lerp(hvYaw, crYaw, muCruise);
    }

    /// <summary>
    /// Computes singularity-free parallel-transport camera framing (70% aim / 30% flight path) with zero 180-degree
    /// pole flips through vertical loops and dives.
    /// </summary>
    public static void StepCameraFrame(
        ref MouseAimControllerState st,
        Vec3 aimDir,
        Vec3 noseDir,
        Vec3 velDir,
        float dt,
        bool reducedMotion,
        out Vec3 targetLookDir,
        out Vec3 camUpWorld)
    {
        Vec3 aim = SafeNormalize(aimDir, Vec3.Forward);
        Vec3 nose = SafeNormalize(noseDir, aim);
        Vec3 flight = velDir.SqrLength > 0.25f
            ? SafeNormalize(Vec3.Lerp(nose, velDir.Normalized, 0.5f), nose)
            : nose;

        // 70% Aim Director + 30% nose/velocity blend (slightly tighter in ReducedMotion).
        float aimWeight = reducedMotion ? 0.80f : 0.70f;
        Vec3 blended = aim * aimWeight + flight * (1f - aimWeight);
        targetLookDir = blended.SqrLength > 1e-4f ? blended.Normalized : aim;

        if (!st.CamUpInitialized)
        {
            Vec3 initUp = ProjectPerp(Vec3.Up, targetLookDir);
            if (initUp.SqrLength < 1e-4f)
                initUp = ProjectPerp(st.AimUp, targetLookDir);
            if (initUp.SqrLength < 1e-4f)
                initUp = Quat4.AnyPerp(targetLookDir);
            st.CamUpWorld = initUp.Normalized;
            st.PrevCamLookDir = targetLookDir;
            st.CamUpInitialized = true;
            camUpWorld = st.CamUpWorld;
            return;
        }

        // Parallel-transport the previous camera up-vector along the shortest arc from PrevCamLookDir to targetLookDir.
        Quat4 transport = Quat4.FromToRotation(st.PrevCamLookDir, targetLookDir, st.CamUpWorld);
        Vec3 up = ProjectPerp(transport.Rotate(st.CamUpWorld), targetLookDir);
        if (up.SqrLength < 1e-4f)
            up = Quat4.AnyPerp(targetLookDir);
        up = up.Normalized;

        // Gently relax toward world horizon ONLY away from vertical poles (cubic fade to 0 at ±90 deg pitch).
        float safeDt = Scalar.IsFinite(dt) && dt > 0f ? Scalar.Clamp(dt, 0f, 0.1f) : 0f;
        float absY = MathF.Abs(targetLookDir.Y);
        float horizWeight = 1f - absY * absY * absY;
        if (safeDt > 0f && horizWeight > 0.05f)
        {
            Vec3 worldUpProj = ProjectPerp(Vec3.Up, targetLookDir);
            if (worldUpProj.SqrLength > 1e-4f)
            {
                worldUpProj = worldUpProj.Normalized;
                float dot = Vec3.Dot(up, worldUpProj);
                // Relax gently toward world horizon only when near upright (>~75 deg); keep pure parallel transport inverted/looping.
                if (dot > 0.25f)
                {
                    float rate = 3.5f * horizWeight * Scalar.SmoothStep(0.25f, 0.55f, dot);
                    float k = AvEase.DampFactor(rate, safeDt);
                    Vec3 relaxed = ProjectPerp(Vec3.Lerp(up, worldUpProj, k), targetLookDir);
                    if (relaxed.SqrLength > 1e-4f)
                        up = relaxed.Normalized;
                }
            }
        }

        st.PrevCamLookDir = targetLookDir;
        st.CamUpWorld = up;
        camUpWorld = up;
    }

    private static float ApplySplitSHysteresis(ref MouseAimControllerState st, float rawRollRad, float pMeas)
    {
        const float HysteresisBoundary = 165f * Scalar.Deg2Rad; // ±15 deg band around ±180 deg
        float absRoll = MathF.Abs(rawRollRad);
        if (absRoll < HysteresisBoundary)
        {
            if (absRoll > 15f * Scalar.Deg2Rad)
                st.LastRollSign = rawRollRad >= 0f ? 1f : -1f;
            return rawRollRad;
        }

        // Near ±180 deg: hold consistent roll direction (seeded by current roll rate if actively rolling).
        if (MathF.Abs(pMeas) > 10f * Scalar.Deg2Rad)
            st.LastRollSign = pMeas >= 0f ? 1f : -1f;
        else if (st.LastRollSign == 0f)
            st.LastRollSign = rawRollRad >= 0f ? 1f : -1f;

        return st.LastRollSign * absRoll;
    }

    private static float TimeOptimalRate(float errorRad, float kp, float maxAccel, float maxRate)
    {
        float absErr = MathF.Abs(errorRad);
        if (absErr < 1e-6f) return 0f;
        float linear = kp * absErr;
        float brake = MathF.Sqrt(2f * maxAccel * absErr);
        float mag = MathF.Min(maxRate, MathF.Min(linear, brake));
        return errorRad >= 0f ? mag : -mag;
    }

    private static Vec3 ProjectPerp(Vec3 v, Vec3 unitNormal) => v - unitNormal * Vec3.Dot(v, unitNormal);

    private static Vec3 SafeNormalize(Vec3 v, Vec3 fallback)
    {
        float sq = v.SqrLength;
        if (!Scalar.IsFinite(sq) || sq < 1e-10f) return fallback;
        return v / MathF.Sqrt(sq);
    }

    private static float FiniteOrZero(float v) => Scalar.IsFinite(v) ? v : 0f;
}

/// <summary>Animation state for the mouse-aim HUD reticle springs, opacity fade, and stall onset timer.</summary>
public struct MouseAimHudAnimState
{
    public SpringDamper RadiusSpring;
    public float AlphaFactor;
    public float StallElapsed;
    public bool Initialized;

    /// <summary>Resets all HUD reticle springs and timers to uninitialized defaults.</summary>
    public void Reset()
    {
        RadiusSpring = default;
        AlphaFactor = 0f;
        StallElapsed = 0f;
        Initialized = false;
    }
}

/// <summary>Precomputed screen-space geometry and telemetry state for rendering the mouse-aim HUD reticle.</summary>
public struct MouseAimHudLayout
{
    public bool Show;
    public bool IsMinimal;
    public float MasterAlpha;

    public float ReticleX;
    public float ReticleY;
    public float ReticleRadius;
    public float ReticleAlpha;
    public bool OffScreen;
    public float ChevronAngleDeg;
    public int OffBoreDeg;
    public bool DashedBrackets;
    public bool FreeLookLocked;
    public bool ZoomStadia;

    public bool ShowBoresight;
    public float BoresightX;
    public float BoresightY;
    public bool ShowVtolHorizonStubs;

    public bool ShowTether;
    public float TetherStartX;
    public float TetherStartY;
    public float TetherEndX;
    public float TetherEndY;
    public float TetherMidX;
    public float TetherMidY;
    public float TetherAngleDeg;
    public float TetherAlpha;

    public bool ShowEnvelopeArcs;
    public float EnvelopeArcRadius;
    public float EnvelopeArcSpanDeg;
    public int SaturationTier; // 0 = nominal/hidden, 1 = caution, 2 = warning
    public bool ShowStallCue;
    public float StallPulseAlpha;
    public bool ShowOverrideTag;
    public bool ShowFreeLookTag;
    public MouseAimOverrideAxes OverrideAxes;
}

/// <summary>Pure screen-space layout calculator for Boscali Summer's diegetic mouse-aim HMD reticle.</summary>
internal static class MouseAimHudMath
{
    public const float AlignedRadiusPx = 16f;
    public const float ManeuverRadiusPx = 22f;
    public const float OverrideRadiusBoostPx = 4f;
    public const float FreeLookRadiusPx = 20f;
    public const float EnvelopeArcOffsetPx = 5f;
    public const float EllipseMarginFraction = 0.84f;
    public const float TetherFadeStartPx = 18f;
    public const float TetherFadeEndPx = 34f;
    public const float TetherMaxAlpha = 0.48f;
    public const float StallFlashHz = 3f;
    public const float StallOnsetSeconds = 2f;

    /// <summary>Computes all reticle coordinates, springs, ellipse clamping, tether endpoints, and envelope cue tiers.</summary>
    public static MouseAimHudLayout ComputeLayout(
        in MouseAimHudSnapshot snap,
        float aimX, float aimY, bool aimInFront,
        float noseX, float noseY, bool noseInFront,
        float halfW, float halfH,
        float dt, bool reducedMotion,
        ref MouseAimHudAnimState anim,
        float viewOffBoreDeg = -1f)
    {
        float masterAlpha = Scalar.Clamp01(snap.VisibilityAlpha) * Scalar.Clamp01(snap.Opacity);
        if (!snap.Visible || snap.ReticleStyle == MouseAimReticleStyle.Off || masterAlpha <= 0.005f || halfW <= 1f || halfH <= 1f)
        {
            anim.StallElapsed = 0f;
            return default;
        }

        float safeDt = Scalar.IsFinite(dt) && dt > 0f ? Scalar.Clamp(dt, 0f, 0.1f) : 0f;
        bool isMinimal = snap.ReticleStyle == MouseAimReticleStyle.Minimal;
        bool isOverride = snap.OverrideAxes != MouseAimOverrideAxes.None;
        bool isFreeLook = snap.FreeLookActive;

        // Safe elliptical viewport clamp (84% half-axes) for off-screen Aim Director.
        float rx = MathF.Max(16f, halfW * EllipseMarginFraction);
        float ry = MathF.Max(16f, halfH * EllipseMarginFraction);
        float ax = Scalar.IsFinite(aimX) ? aimX : 0f;
        float ay = Scalar.IsFinite(aimY) ? aimY : 0f;

        float normSq = (ax / rx) * (ax / rx) + (ay / ry) * (ay / ry);
        bool offScreen = !aimInFront || normSq > 1f;
        float retX = ax;
        float retY = ay;
        float chevronDeg = 0f;

        if (offScreen)
        {
            float dx = aimInFront ? ax : -ax;
            float dy = aimInFront ? ay : -ay;
            if (dx * dx + dy * dy < 1e-4f)
            {
                dx = 0f;
                dy = -1f;
            }
            float denom = MathF.Sqrt((dx / rx) * (dx / rx) + (dy / ry) * (dy / ry));
            float inv = denom > 1e-6f ? (1f / denom) : 1f;
            retX = dx * inv;
            retY = dy * inv;
            chevronDeg = MathF.Atan2(dy, dx) * Scalar.Rad2Deg;
        }

        // Dynamic breathing radius (16 px aligned -> 22 px maneuvering; +4 px during keyboard override).
        float errDeg = Scalar.IsFinite(snap.ErrorDeg) ? Scalar.Clamp(snap.ErrorDeg, 0f, 180f) : 0f;
        float maneuverT = Scalar.SmoothStep(2f, 5f, errDeg);
        float targetRadius = Scalar.Lerp(AlignedRadiusPx, ManeuverRadiusPx, maneuverT);
        float targetAlpha = Scalar.Lerp(0.70f, 1.00f, maneuverT);

        if (isFreeLook)
        {
            targetRadius = FreeLookRadiusPx;
            targetAlpha = 0.85f;
        }
        else if (isOverride)
        {
            targetRadius += OverrideRadiusBoostPx;
            targetAlpha = 0.55f;
        }

        if (!anim.Initialized || reducedMotion || safeDt <= 0f)
        {
            anim.RadiusSpring.Snap(targetRadius);
            anim.AlphaFactor = targetAlpha;
            anim.Initialized = true;
        }
        else
        {
            anim.RadiusSpring.Step(targetRadius, safeDt, omega: 16f, zeta: 0.90f);
            anim.AlphaFactor = Scalar.Lerp(anim.AlphaFactor, targetAlpha, AvEase.DampFactor(14f, safeDt));
        }

        float retRadius = Scalar.Clamp(anim.RadiusSpring.Value, 12f, 34f);

        // Boresight pipper (suppressed in Minimal mode or when 1P vanilla gun boresight is already drawn).
        float nx = Scalar.IsFinite(noseX) ? noseX : 0f;
        float ny = Scalar.IsFinite(noseY) ? noseY : 0f;
        bool noseOnScreen = noseInFront && MathF.Abs(nx) <= halfW && MathF.Abs(ny) <= halfH;
        bool showBoresight = noseOnScreen && !snap.SuppressBoresightPipper && !isMinimal;

        // Zero-clutter director tether: invisible below 18 px separation, fades smoothly 18..34 px.
        bool showTether = false;
        float tetherStartX = 0f, tetherStartY = 0f, tetherEndX = 0f, tetherEndY = 0f;
        float tetherMidX = 0f, tetherMidY = 0f, tetherAngleDeg = 0f, tetherAlpha = 0f;

        if (!isMinimal && !isFreeLook && noseOnScreen)
        {
            float sepX = retX - nx;
            float sepY = retY - ny;
            float sep = MathF.Sqrt(sepX * sepX + sepY * sepY);
            if (sep >= TetherFadeStartPx)
            {
                float fade = Scalar.SmoothStep(TetherFadeStartPx, TetherFadeEndPx, sep);
                float ux = sepX / sep;
                float uy = sepY / sep;
                float trimStart = 8f;
                float trimEnd = offScreen ? 12f : MathF.Min(retRadius + 4f, MathF.Max(6f, sep - 14f));
                if (sep - trimStart - trimEnd >= 4f)
                {
                    showTether = true;
                    tetherStartX = nx + ux * trimStart;
                    tetherStartY = ny + uy * trimStart;
                    tetherEndX = retX - ux * trimEnd;
                    tetherEndY = retY - uy * trimEnd;
                    tetherMidX = (tetherStartX + tetherEndX) * 0.5f;
                    tetherMidY = (tetherStartY + tetherEndY) * 0.5f;
                    tetherAngleDeg = MathF.Atan2(uy, ux) * Scalar.Rad2Deg;
                    tetherAlpha = fade * TetherMaxAlpha * masterAlpha;
                }
            }
        }

        // Peripheral envelope micro-arcs & stall assist pulse (WCAG <= 3 Hz, steady in ReducedMotion).
        float sat = Scalar.Clamp01(Scalar.IsFinite(snap.Saturation01) ? snap.Saturation01 : 0f);
        bool stallCue = !isMinimal && (snap.EnvelopeFlags & MouseAimEnvelopeFlags.StallAssist) != 0;
        int satTier = stallCue || sat >= 0.80f ? 2 : sat > 0.01f ? 1 : 0;

        float stallPulseAlpha = 0f;
        if (stallCue)
        {
            anim.StallElapsed += safeDt;
            if (reducedMotion || anim.StallElapsed >= StallOnsetSeconds)
            {
                stallPulseAlpha = masterAlpha;
            }
            else
            {
                bool on = ((int)(anim.StallElapsed * StallFlashHz * 2f) & 1) == 0;
                stallPulseAlpha = (on ? 1f : 0.25f) * masterAlpha;
            }
        }
        else
        {
            anim.StallElapsed = 0f;
        }

        float displayOffBoreDeg = offScreen && Scalar.IsFinite(viewOffBoreDeg) && viewOffBoreDeg >= 0f
            ? Scalar.Clamp(viewOffBoreDeg, 0f, 180f)
            : errDeg;

        return new MouseAimHudLayout
        {
            Show = true,
            IsMinimal = isMinimal,
            MasterAlpha = masterAlpha,
            ReticleX = retX,
            ReticleY = retY,
            ReticleRadius = retRadius,
            ReticleAlpha = Scalar.Clamp01(anim.AlphaFactor) * masterAlpha,
            OffScreen = offScreen,
            ChevronAngleDeg = chevronDeg,
            OffBoreDeg = (int)MathF.Round(displayOffBoreDeg),
            DashedBrackets = isOverride && !isFreeLook,
            FreeLookLocked = isFreeLook,
            ZoomStadia = snap.Zoomed && !offScreen && !isMinimal,
            ShowBoresight = showBoresight,
            BoresightX = nx,
            BoresightY = ny,
            ShowVtolHorizonStubs = showBoresight && snap.IsVtolOrHeli,
            ShowTether = showTether,
            TetherStartX = tetherStartX,
            TetherStartY = tetherStartY,
            TetherEndX = tetherEndX,
            TetherEndY = tetherEndY,
            TetherMidX = tetherMidX,
            TetherMidY = tetherMidY,
            TetherAngleDeg = tetherAngleDeg,
            TetherAlpha = tetherAlpha,
            ShowEnvelopeArcs = !isMinimal && !offScreen && satTier > 0,
            EnvelopeArcRadius = retRadius + EnvelopeArcOffsetPx,
            EnvelopeArcSpanDeg = 60f * MathF.Max(sat, stallCue ? 1f : 0f),
            SaturationTier = satTier,
            ShowStallCue = stallCue,
            StallPulseAlpha = stallPulseAlpha,
            ShowOverrideTag = !isMinimal && isOverride && !isFreeLook,
            ShowFreeLookTag = !isMinimal && isFreeLook,
            OverrideAxes = snap.OverrideAxes,
        };
    }
}
