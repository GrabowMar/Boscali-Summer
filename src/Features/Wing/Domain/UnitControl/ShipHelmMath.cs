using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

internal struct ShipHelmConfig
{
    /// <summary>When true, W/S steps sticky nautical telegraph notches with a 0% All-Stop detent.</summary>
    public bool StickyTelegraph;
    /// <summary>Require releasing throttle input at All Stop before crossing between Ahead and Astern.</summary>
    public bool RequireReleaseAtZeroDetent;
    /// <summary>Hold-repeat interval (seconds) when holding W or S in sticky telegraph mode.</summary>
    public float TelegraphRepeatIntervalSeconds;
    /// <summary>Enable automatic PD heading-hold when rudder input returns to neutral.</summary>
    public bool HeadingHoldEnabled;
    /// <summary>Yaw rate threshold (deg/s) below which heading-hold latches after manual steering ends.</summary>
    public float HeadingHoldLatchYawRateDeg;
    /// <summary>Maximum settle wait (seconds) before heading-hold latches after manual steering ends.</summary>
    public float HeadingHoldSettleSeconds;
    /// <summary>Proportional heading gain (rudder per degree of heading error).</summary>
    public float HeadingKp;
    /// <summary>Derivative yaw damping gain (rudder per deg/s of yaw rate).</summary>
    public float HeadingKd;
    /// <summary>Rudder slew rate in units/sec.</summary>
    public float RudderSlewRate;
    /// <summary>Direct-mode throttle slew rate in units/sec.</summary>
    public float DirectThrottleSlewRate;
    /// <summary>Speed (m/s) below which W+S Emergency All-Stop releases counter-thrust to 0.</summary>
    public float AutoStopThresholdMps;
    /// <summary>Counter-throttle proportional gain during Emergency All-Stop.</summary>
    public float AutoStopCounterGain;
    /// <summary>Axis deadzone.</summary>
    public float InputDeadzone;

    public static ShipHelmConfig Default() => new ShipHelmConfig
    {
        StickyTelegraph = true,
        RequireReleaseAtZeroDetent = true,
        TelegraphRepeatIntervalSeconds = 0.28f,
        HeadingHoldEnabled = true,
        HeadingHoldLatchYawRateDeg = 3.0f,
        HeadingHoldSettleSeconds = 0.85f,
        HeadingKp = 0.045f,
        HeadingKd = 0.14f,
        RudderSlewRate = 1.6f,
        DirectThrottleSlewRate = 1.2f,
        AutoStopThresholdMps = 0.15f,
        AutoStopCounterGain = 0.45f,
        InputDeadzone = 0.08f,
    };
}

internal struct ShipHelmState
{
    public TelegraphOrder Telegraph;
    public float DirectThrottle;
    public float SmoothedRudder;
    public bool DetentLocked;
    public int LastThrottleDir;
    public float HoldRepeatTimer;
    public bool AutoStopActive;
    public bool HeadingHoldActive;
    public float TargetHeadingDeg;
    public float HeadingSettleTimer;
    public bool Initialized;

    public void Reset(float initialHeadingDeg = 0f, TelegraphOrder initialTelegraph = TelegraphOrder.AllStop)
    {
        Telegraph = initialTelegraph;
        DirectThrottle = ShipHelmMath.TelegraphThrottle(initialTelegraph);
        SmoothedRudder = 0f;
        DetentLocked = false;
        LastThrottleDir = 0;
        HoldRepeatTimer = 0f;
        AutoStopActive = false;
        HeadingHoldActive = false;
        TargetHeadingDeg = Scalar.Wrap360(initialHeadingDeg);
        HeadingSettleTimer = 0f;
        Initialized = true;
    }
}

/// <summary>
/// Output for Nuclear Option 0.35's <c>Ship.GetInputs()</c> plus player-convention HUD telemetry.
/// </summary>
internal readonly struct ShipHelmOutput
{
    /// <summary>Written directly to <c>Ship.GetInputs().throttle</c> in [-1, 1] (negative = astern).</summary>
    public readonly float ShipInputsThrottle;

    /// <summary>
    /// Written directly to <c>Ship.GetInputs().steering</c> in <c>[-allowedSteerRate, +allowedSteerRate]</c>.
    /// <para>
    /// <b>CRITICAL 0.35 INVERTED STERN-THRUST SIGN:</b> <c>ShipPropulsion</c> applies lateral force at the stern,
    /// so <b>NEGATIVE</b> values turn the bow <b>RIGHT (starboard)</b> and <b>POSITIVE</b> values turn the bow
    /// <b>LEFT (port)</b> (verified against <c>ShipAI.cs:454</c>).
    /// </para>
    /// </summary>
    public readonly float ShipInputsSteering;

    /// <summary>Player/HUD rudder convention in [-1, 1]: +1 = starboard/right, -1 = port/left.</summary>
    public readonly float VisualRudderNormalized;

    public readonly TelegraphOrder Telegraph;
    public readonly bool HeadingHoldActive;
    public readonly float HeadingHoldTargetDeg;
    public readonly bool AutoStopActive;
    public readonly bool DetentLocked;
    public readonly bool RudderLimitedByFlightOps;

    public ShipHelmOutput(
        float shipInputsThrottle,
        float shipInputsSteering,
        float visualRudderNormalized,
        TelegraphOrder telegraph,
        bool headingHoldActive,
        float headingHoldTargetDeg,
        bool autoStopActive,
        bool detentLocked,
        bool rudderLimitedByFlightOps)
    {
        ShipInputsThrottle = shipInputsThrottle;
        ShipInputsSteering = shipInputsSteering;
        VisualRudderNormalized = visualRudderNormalized;
        Telegraph = telegraph;
        HeadingHoldActive = headingHoldActive;
        HeadingHoldTargetDeg = headingHoldTargetDeg;
        AutoStopActive = autoStopActive;
        DetentLocked = detentLocked;
        RudderLimitedByFlightOps = rudderLimitedByFlightOps;
    }
}

/// <summary>
/// Pure-C# naval helm controller calibrated to Nuclear Option 0.35's <c>Ship</c>, <c>ShipInputs</c>,
/// <c>ShipAI.cs:454</c> (inverted stern-thrust sign), and <c>ShipPropulsion</c> (<c>AllowedSteerRate</c>).
/// </summary>
internal static class ShipHelmMath
{
    public const int TelegraphCount = 8;

    public static float TelegraphThrottle(TelegraphOrder order) => order switch
    {
        TelegraphOrder.FullAstern => -1.00f,
        TelegraphOrder.HalfAstern => -0.50f,
        TelegraphOrder.AllStop => 0.00f,
        TelegraphOrder.DeadSlow => 0.15f,
        TelegraphOrder.Slow => 0.33f,
        TelegraphOrder.Half => 0.55f,
        TelegraphOrder.Full => 0.80f,
        TelegraphOrder.Flank => 1.00f,
        _ => 0.00f,
    };

    public static string TelegraphLabel(TelegraphOrder order) => order switch
    {
        TelegraphOrder.FullAstern => "FULL ASTERN",
        TelegraphOrder.HalfAstern => "HALF ASTERN",
        TelegraphOrder.AllStop => "ALL STOP",
        TelegraphOrder.DeadSlow => "DEAD SLOW",
        TelegraphOrder.Slow => "SLOW AHEAD",
        TelegraphOrder.Half => "HALF AHEAD",
        TelegraphOrder.Full => "FULL AHEAD",
        TelegraphOrder.Flank => "FLANK",
        _ => "ALL STOP",
    };

    public static TelegraphOrder NearestTelegraph(float throttle)
    {
        TelegraphOrder best = TelegraphOrder.AllStop;
        float bestErr = float.MaxValue;
        for (int i = 0; i < TelegraphCount; i++)
        {
            TelegraphOrder candidate = (TelegraphOrder)i;
            float err = MathF.Abs(TelegraphThrottle(candidate) - throttle);
            if (err < bestErr)
            {
                bestErr = err;
                best = candidate;
            }
        }
        return best;
    }

    /// <summary>
    /// Converts player-convention rudder (+1 = right/starboard, -1 = left/port) to Nuclear Option 0.35's
    /// inverted stern-thrust <c>ShipInputs.steering</c> (-1 = starboard, +1 = port), clamped to
    /// <c>[-allowedSteerRate, +allowedSteerRate]</c>.
    /// </summary>
    public static float ToShipInputsSteering(float playerRightRudder, float allowedSteerRate = 1f)
    {
        float limit = Scalar.Clamp01(allowedSteerRate);
        float clampedPlayerRudder = Scalar.Clamp(playerRightRudder, -limit, limit);
        return -clampedPlayerRudder;
    }

    /// <summary>
    /// Advances the ship helm state by <paramref name="dt"/> seconds.
    /// <paramref name="steerInput"/> uses player convention: +1 = right/starboard (D), -1 = left/port (A).
    /// <paramref name="yawRateDegPerSec"/> is positive when turning right/clockwise (starboard).
    /// </summary>
    public static ShipHelmOutput Step(
        ref ShipHelmState state,
        in ShipHelmConfig cfg,
        float throttleInput,
        bool bothThrottleKeysHeld,
        float steerInput,
        float forwardSpeedMps,
        float currentHeadingDeg,
        float yawRateDegPerSec,
        float allowedSteerRate,
        float dt)
    {
        if (!state.Initialized)
            state.Reset(currentHeadingDeg, TelegraphOrder.AllStop);

        float safeDt = dt > 0f ? MathF.Min(dt, 0.25f) : 0f;
        float dz = MathF.Max(cfg.InputDeadzone, 0f);
        float normHeading = Scalar.Wrap360(currentHeadingDeg);
        float steerLimit = Scalar.Clamp01(allowedSteerRate);

        // 1. Engine telegraph / throttle & W+S Emergency All-Stop
        float outputThrottle;
        if (bothThrottleKeysHeld)
        {
            state.Telegraph = TelegraphOrder.AllStop;
            state.DirectThrottle = 0f;
            state.AutoStopActive = true;
            state.DetentLocked = true;
            state.LastThrottleDir = 0;
            state.HoldRepeatTimer = 0f;
        }

        int throttleDir = bothThrottleKeysHeld
            ? 0
            : (throttleInput > dz ? 1 : (throttleInput < -dz ? -1 : 0));

        if (!bothThrottleKeysHeld && throttleDir != 0 && state.AutoStopActive)
        {
            // Player resumed commanding thrust after releasing W+S
            state.AutoStopActive = false;
        }

        if (state.AutoStopActive)
        {
            if (MathF.Abs(forwardSpeedMps) <= cfg.AutoStopThresholdMps)
            {
                state.AutoStopActive = false;
                outputThrottle = 0f;
            }
            else
            {
                outputThrottle = Scalar.Clamp(-forwardSpeedMps * MathF.Max(cfg.AutoStopCounterGain, 0.1f), -1f, 1f);
            }
        }
        else if (cfg.StickyTelegraph)
        {
            if (throttleDir == 0)
            {
                state.DetentLocked = false;
                state.LastThrottleDir = 0;
                state.HoldRepeatTimer = 0f;
            }
            else
            {
                bool freshPress = throttleDir != state.LastThrottleDir;
                if (freshPress)
                {
                    state.DetentLocked = false;
                    state.HoldRepeatTimer = MathF.Max(cfg.TelegraphRepeatIntervalSeconds, 0.05f);
                    StepTelegraphNotch(ref state, cfg, throttleDir);
                }
                else if (!state.DetentLocked)
                {
                    state.HoldRepeatTimer -= safeDt;
                    if (state.HoldRepeatTimer <= 0f)
                    {
                        state.HoldRepeatTimer += MathF.Max(cfg.TelegraphRepeatIntervalSeconds, 0.05f);
                        StepTelegraphNotch(ref state, cfg, throttleDir);
                    }
                }
                state.LastThrottleDir = throttleDir;
            }

            outputThrottle = TelegraphThrottle(state.Telegraph);
            state.DirectThrottle = outputThrottle;
        }
        else
        {
            float targetDirect = throttleDir != 0 ? Scalar.Clamp(throttleInput, -1f, 1f) : 0f;
            float slew = MathF.Max(cfg.DirectThrottleSlewRate, 0.1f);
            state.DirectThrottle = MoveToward(state.DirectThrottle, targetDirect, slew * safeDt);
            state.Telegraph = NearestTelegraph(state.DirectThrottle);
            outputThrottle = Scalar.Clamp(state.DirectThrottle, -1f, 1f);
        }

        // 2. Rudder & PD Heading-Hold (pure PD -> zero integral windup when carrier AllowedSteerRate == 0.1)
        float rawSteer = MathF.Abs(steerInput) > dz ? Scalar.Clamp(steerInput, -1f, 1f) : 0f;
        float targetPlayerRudder;

        if (rawSteer != 0f)
        {
            state.HeadingHoldActive = false;
            state.HeadingSettleTimer = 0f;
            state.TargetHeadingDeg = normHeading;
            targetPlayerRudder = rawSteer * steerLimit;
        }
        else if (cfg.HeadingHoldEnabled)
        {
            if (!state.HeadingHoldActive)
            {
                state.HeadingSettleTimer += safeDt;
                if (MathF.Abs(yawRateDegPerSec) <= cfg.HeadingHoldLatchYawRateDeg ||
                    state.HeadingSettleTimer >= cfg.HeadingHoldSettleSeconds)
                {
                    state.HeadingHoldActive = true;
                    state.TargetHeadingDeg = normHeading;
                }
            }

            if (state.HeadingHoldActive)
            {
                // Positive errDeg = target is to starboard (right) -> need positive player rudder -> negative ShipInputs.steering
                float errDeg = Scalar.Wrap180(state.TargetHeadingDeg - normHeading);
                if (MathF.Abs(errDeg) < 0.35f && MathF.Abs(yawRateDegPerSec) < 0.15f)
                {
                    targetPlayerRudder = 0f;
                }
                else
                {
                    float pd = errDeg * cfg.HeadingKp - yawRateDegPerSec * cfg.HeadingKd;
                    targetPlayerRudder = Scalar.Clamp(pd, -steerLimit, steerLimit);
                }
            }
            else
            {
                // Actively damp residual turn while waiting for heading-hold to settle
                float damp = -yawRateDegPerSec * cfg.HeadingKd;
                targetPlayerRudder = Scalar.Clamp(damp, -steerLimit, steerLimit);
            }
        }
        else
        {
            state.HeadingHoldActive = false;
            targetPlayerRudder = 0f;
        }

        // Clamp SmoothedRudder immediately to [-steerLimit, +steerLimit] so restoring carrier AllowedSteerRate never snaps!
        state.SmoothedRudder = Scalar.Clamp(state.SmoothedRudder, -steerLimit, steerLimit);
        float rudderSlew = MathF.Max(cfg.RudderSlewRate, 0.1f);
        state.SmoothedRudder = MoveToward(state.SmoothedRudder, targetPlayerRudder, rudderSlew * safeDt);
        state.SmoothedRudder = Scalar.Clamp(state.SmoothedRudder, -steerLimit, steerLimit);

        // CRITICAL 0.35 SIGN INVERSION: starboard (+player) => negative ShipInputs.steering
        float shipInputsSteering = ToShipInputsSteering(state.SmoothedRudder, steerLimit);

        return new ShipHelmOutput(
            Scalar.Clamp(outputThrottle, -1f, 1f),
            shipInputsSteering,
            state.SmoothedRudder,
            state.Telegraph,
            state.HeadingHoldActive,
            state.TargetHeadingDeg,
            state.AutoStopActive,
            state.DetentLocked,
            steerLimit < 0.5f);
    }

    private static void StepTelegraphNotch(ref ShipHelmState state, in ShipHelmConfig cfg, int dir)
    {
        int current = (int)state.Telegraph;
        int next = Math.Clamp(current + dir, 0, TelegraphCount - 1);
        if (next == current) return;

        bool enteringStopFromMoving =
            next == (int)TelegraphOrder.AllStop && current != (int)TelegraphOrder.AllStop;

        state.Telegraph = (TelegraphOrder)next;
        if (enteringStopFromMoving && cfg.RequireReleaseAtZeroDetent)
            state.DetentLocked = true;
    }

    private static float MoveToward(float current, float target, float maxDelta)
    {
        if (maxDelta <= 0f) return current;
        float diff = target - current;
        if (MathF.Abs(diff) <= maxDelta) return target;
        return current + MathF.Sign(diff) * maxDelta;
    }
}
