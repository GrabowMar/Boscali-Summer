using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>
/// Per-vehicle driving profile tuned for Nuclear Option 0.35's <c>GroundVehicleJob_Math1</c>/<c>Math2</c> Burst pipeline.
/// </summary>
internal struct GroundDriveConfig
{
    /// <summary>Top road speed in km/h (matching <c>GroundVehicle.topSpeedOnroad</c>).</summary>
    public float TopSpeedOnRoadKmh;
    /// <summary>Top off-road speed in km/h (matching <c>GroundVehicle.topSpeedOffroad</c>).</summary>
    public float TopSpeedOffRoadKmh;
    /// <summary>Maximum reverse speed fraction of forward top speed (0..1).</summary>
    public float ReverseSpeedFactor;
    /// <summary>True for tracked hulls (neutral pivot turn at zero speed); false for wheeled vehicles.</summary>
    public bool IsTracked;
    /// <summary>Invert steer direction while rolling backwards (standard for wheeled vehicles).</summary>
    public bool InvertSteeringInReverse;
    /// <summary>Throttle response rate in units/sec.</summary>
    public float ThrottleRampRate;
    /// <summary>Brake release/application rate in units/sec.</summary>
    public float BrakeRampRate;
    /// <summary>Steering authority multiplier at low speed (0..1 of <see cref="GroundDriveMath.MaxBurstSteering"/>).</summary>
    public float LowSpeedSteerAuthority;
    /// <summary>Steering authority multiplier at top speed (prevents high-speed rollover/spinout).</summary>
    public float HighSpeedSteerAuthority;
    /// <summary>Speed (m/s) where wheeled steering reaches full low-speed authority.</summary>
    public float WheeledFullSteerSpeedMps;
    /// <summary>Minimum steering fraction at standstill for wheeled vehicles so they never feel stuck.</summary>
    public float WheeledStandstillSteerFloor;
    /// <summary>Grip multiplier off-road (0..1).</summary>
    public float OffRoadGripScale;
    /// <summary>Speed threshold (m/s) above which opposite throttle brakes before reversing.</summary>
    public float ZeroCrossStopSpeedMps;
    /// <summary>Input deadzone for throttle and steering axes.</summary>
    public float InputDeadzone;

    public static GroundDriveConfig TrackedDefault(float topSpeedOnRoadKmh = 65f, float topSpeedOffRoadKmh = 45f) => new GroundDriveConfig
    {
        TopSpeedOnRoadKmh = MathF.Max(topSpeedOnRoadKmh, 10f),
        TopSpeedOffRoadKmh = MathF.Max(topSpeedOffRoadKmh, 8f),
        ReverseSpeedFactor = 0.45f,
        IsTracked = true,
        InvertSteeringInReverse = false,
        ThrottleRampRate = 3.2f,
        BrakeRampRate = 6.5f,
        LowSpeedSteerAuthority = 1.0f,
        HighSpeedSteerAuthority = 0.36f,
        WheeledFullSteerSpeedMps = 1.0f,
        WheeledStandstillSteerFloor = 1.0f,
        OffRoadGripScale = 0.88f,
        ZeroCrossStopSpeedMps = 0.8f,
        InputDeadzone = 0.08f,
    };

    public static GroundDriveConfig WheeledDefault(float topSpeedOnRoadKmh = 85f, float topSpeedOffRoadKmh = 52f) => new GroundDriveConfig
    {
        TopSpeedOnRoadKmh = MathF.Max(topSpeedOnRoadKmh, 12f),
        TopSpeedOffRoadKmh = MathF.Max(topSpeedOffRoadKmh, 8f),
        ReverseSpeedFactor = 0.42f,
        IsTracked = false,
        InvertSteeringInReverse = true,
        ThrottleRampRate = 3.4f,
        BrakeRampRate = 7.0f,
        LowSpeedSteerAuthority = 0.92f,
        HighSpeedSteerAuthority = 0.4f,   // with the grip below, as tight as a tank at full speed
        WheeledFullSteerSpeedMps = 3.5f,
        WheeledStandstillSteerFloor = 0.28f,
        OffRoadGripScale = 0.78f,
        ZeroCrossStopSpeedMps = 0.8f,
        InputDeadzone = 0.08f,
    };

    /// <summary>The armoured train holds itself to the curves it can take (<c>TrainHelm</c>): it gets the wheel as it is. It backs
    /// up no faster than its own tightest curve allows.</summary>
    public static GroundDriveConfig RailDefault(float topSpeedOnRoadKmh, float topSpeedOffRoadKmh)
    {
        GroundDriveConfig config = WheeledDefault(topSpeedOnRoadKmh, topSpeedOffRoadKmh);
        config.LowSpeedSteerAuthority = config.HighSpeedSteerAuthority = 1f;
        config.WheeledStandstillSteerFloor = config.OffRoadGripScale = 1f;
        config.ReverseSpeedFactor = 0.3f;
        return config;
    }
}

internal struct GroundDriveState
{
    public float SmoothedThrottle;
    public float SmoothedBrake;
    public bool CruiseActive;
    public float CruiseThrottle;
    public float OverturnedSeconds;

    public void Reset()
    {
        SmoothedThrottle = 0f;
        SmoothedBrake = 0f;
        CruiseActive = false;
        CruiseThrottle = 0f;
        OverturnedSeconds = 0f;
    }
}

/// <summary>
/// Output written directly into Nuclear Option 0.35's <c>GroundVehicleFields.inputs</c>.
/// </summary>
internal readonly struct GroundDriveOutput
{
    /// <summary>Normalized throttle in [-1, 1] (negative = reverse).</summary>
    public readonly float Throttle;
    /// <summary>Normalized brake in [0, 1].</summary>
    public readonly float Brake;
    /// <summary>
    /// Steering torque command in Nuclear Option 0.35's exact Burst scale <c>[-0.5, +0.5]</c>,
    /// already yaw-rate damped (<c>-angularVelocity.y * 0.2</c>). Positive = right (clockwise from above).
    /// </summary>
    public readonly float Steering;
    public readonly bool WantsStationaryReset;
    public readonly bool BrakingToReverse;
    public readonly bool CruiseActive;
    public readonly float EffectiveMaxSpeedMps;

    public GroundDriveOutput(
        float throttle,
        float brake,
        float steering,
        bool wantsStationaryReset,
        bool brakingToReverse,
        bool cruiseActive,
        float effectiveMaxSpeedMps)
    {
        Throttle = throttle;
        Brake = brake;
        Steering = steering;
        WantsStationaryReset = wantsStationaryReset;
        BrakingToReverse = brakingToReverse;
        CruiseActive = cruiseActive;
        EffectiveMaxSpeedMps = effectiveMaxSpeedMps;
    }
}

internal readonly struct GroundRightingOutput
{
    public readonly bool IsOverturned;
    public readonly bool ShouldApplyRighting;
    public readonly Vec3 TorqueWorld;

    public GroundRightingOutput(bool isOverturned, bool shouldApplyRighting, Vec3 torqueWorld)
    {
        IsOverturned = isOverturned;
        ShouldApplyRighting = shouldApplyRighting;
        TorqueWorld = torqueWorld;
    }
}

/// <summary>
/// Pure-C# driving math calibrated to Nuclear Option 0.35's <c>GroundVehicleJob_Math1</c> (line 172)
/// and <c>GroundVehicleJob_Math2</c> (lines 98-115).
/// </summary>
internal static class GroundDriveMath
{
    /// <summary>Exact steering clamp in <c>GroundVehicleJob_Math1.cs:172</c>: <c>0.05f * Clamp(angleDeg, -10, 10)</c>.</summary>
    public const float MaxBurstSteering = 0.5f;

    /// <summary>Exact yaw angular-velocity damping gain in <c>GroundVehicleJob_Math1.cs:172</c>.</summary>
    public const float YawDampingGain = 0.2f;

    /// <summary>With the throttle let go the brake only creeps in, so the hull rolls out and still stops on a slope.</summary>
    public const float CoastBrakeRate = 0.04f, CoastStopSpeedMps = 1.5f;

    /// <summary>Exact km/h to m/s factor used in <c>GroundVehicleJob_Math2</c>.</summary>
    public const float KmhToMps = 0.277777f;

    public static GroundDriveOutput Step(
        ref GroundDriveState state,
        in GroundDriveConfig cfg,
        float throttleInput,
        float steerInput,
        bool handbrake,
        bool cruiseTogglePressed,
        float cruiseStepDelta,
        float forwardSpeedMps,
        float angularVelocityYRad,
        bool onRoad,
        float dt)
    {
        float safeDt = dt > 0f ? MathF.Min(dt, 0.25f) : 0f;
        float dz = MathF.Max(cfg.InputDeadzone, 0f);
        float rawThrottle = MathF.Abs(throttleInput) > dz ? Scalar.Clamp(throttleInput, -1f, 1f) : 0f;
        float rawSteer = MathF.Abs(steerInput) > dz ? Scalar.Clamp(steerInput, -1f, 1f) : 0f;

        float topSpeedKmh = onRoad ? cfg.TopSpeedOnRoadKmh : cfg.TopSpeedOffRoadKmh;
        float maxSpeedMps = MathF.Max(topSpeedKmh * KmhToMps, 1f);
        float maxReverseMps = maxSpeedMps * Scalar.Clamp(cfg.ReverseSpeedFactor, 0.15f, 1f);
        float gripScale = onRoad ? 1f : Scalar.Clamp(cfg.OffRoadGripScale, 0.35f, 1f);

        // Cruise control latch & cancel semantics
        if (handbrake || rawThrottle < 0f)
        {
            state.CruiseActive = false;
            state.CruiseThrottle = 0f;
        }
        else if (cruiseTogglePressed)
        {
            if (state.CruiseActive)
            {
                state.CruiseActive = false;
                state.CruiseThrottle = 0f;
            }
            else
            {
                state.CruiseActive = true;
                state.CruiseThrottle = rawThrottle > 0.1f
                    ? rawThrottle
                    : Scalar.Clamp(forwardSpeedMps / maxSpeedMps, 0.35f, 1f);
            }
        }

        if (state.CruiseActive && MathF.Abs(cruiseStepDelta) > 1e-4f)
        {
            state.CruiseThrottle = Scalar.Clamp(state.CruiseThrottle + cruiseStepDelta, 0.2f, 1f);
        }

        float desiredThrottleInput = rawThrottle;
        if (state.CruiseActive && desiredThrottleInput < state.CruiseThrottle)
            desiredThrottleInput = state.CruiseThrottle;

        // Smooth zero-crossing brake-before-reverse transition
        bool brakingToReverse = false;
        float targetThrottle = 0f;
        float targetBrake = 0f;

        if (handbrake)
        {
            targetThrottle = 0f;
            targetBrake = 1f;
        }
        else if (desiredThrottleInput < 0f && forwardSpeedMps > cfg.ZeroCrossStopSpeedMps)
        {
            brakingToReverse = true;
            targetThrottle = 0f;
            targetBrake = 1f;
        }
        else if (desiredThrottleInput > 0f && forwardSpeedMps < -cfg.ZeroCrossStopSpeedMps)
        {
            brakingToReverse = true;
            targetThrottle = 0f;
            targetBrake = 1f;
        }
        else if (MathF.Abs(desiredThrottleInput) > 0f)
        {
            if (desiredThrottleInput < 0f)
            {
                // Govern reverse speed smoothly to ReverseSpeedFactor * top speed
                float revThrottle = desiredThrottleInput * Scalar.Clamp(cfg.ReverseSpeedFactor * 1.45f, 0.35f, 1f);
                if (-forwardSpeedMps > maxReverseMps)
                {
                    float over = (-forwardSpeedMps - maxReverseMps) / MathF.Max(maxReverseMps * 0.25f, 1f);
                    revThrottle *= Scalar.Clamp01(1f - over);
                }
                targetThrottle = Scalar.Clamp(revThrottle, -1f, 0f);
            }
            else
            {
                float fwdThrottle = desiredThrottleInput;
                if (forwardSpeedMps > maxSpeedMps)
                {
                    float over = (forwardSpeedMps - maxSpeedMps) / MathF.Max(maxSpeedMps * 0.2f, 1f);
                    fwdThrottle *= Scalar.Clamp01(1f - over);
                }
                targetThrottle = Scalar.Clamp01(fwdThrottle);
            }
        }
        else
        {
            targetThrottle = 0f;
            targetBrake = 1f;
        }

        float throttleRate = MathF.Max(cfg.ThrottleRampRate, 0.1f);
        bool coasting = !handbrake && !brakingToReverse && desiredThrottleInput == 0f && MathF.Abs(forwardSpeedMps) > CoastStopSpeedMps;
        float brakeRate = coasting ? CoastBrakeRate : MathF.Max(cfg.BrakeRampRate, 0.1f);
        state.SmoothedThrottle = MoveToward(state.SmoothedThrottle, targetThrottle, throttleRate * safeDt);
        state.SmoothedBrake = MoveToward(state.SmoothedBrake, targetBrake, brakeRate * safeDt);

        // Speed-sensitive steering calibrated to 0.35 Burst scale [-0.5, +0.5] + yaw damping
        float absSpeed = MathF.Abs(forwardSpeedMps);
        float speed01 = Scalar.Clamp01(absSpeed / maxSpeedMps);
        float highSpeedAuthority = Scalar.Lerp(
            Scalar.Clamp01(cfg.LowSpeedSteerAuthority),
            Scalar.Clamp01(cfg.HighSpeedSteerAuthority),
            speed01 * speed01);

        float lowSpeedRollScale = 1f;
        if (!cfg.IsTracked)
        {
            float fullSpeed = MathF.Max(cfg.WheeledFullSteerSpeedMps, 0.25f);
            float floor = Scalar.Clamp01(cfg.WheeledStandstillSteerFloor);
            lowSpeedRollScale = Scalar.Lerp(floor, 1f, Scalar.Clamp01(absSpeed / fullSpeed));
        }

        float steerSign = (cfg.InvertSteeringInReverse && forwardSpeedMps < -0.5f) ? -1f : 1f;
        float desiredSteering = rawSteer * steerSign * highSpeedAuthority * lowSpeedRollScale * gripScale * MaxBurstSteering;

        // Exact yaw damping term from GroundVehicleJob_Math1.cs:172 (-angularVelocity.y * 0.2f)
        float dampedSteering = desiredSteering - angularVelocityYRad * YawDampingGain;
        float finalSteering = Scalar.Clamp(dampedSteering, -MaxBurstSteering, MaxBurstSteering);

        bool wantsReset = MathF.Abs(desiredThrottleInput) > 0f || MathF.Abs(rawSteer) > 0f || absSpeed > 0.3f;

        return new GroundDriveOutput(
            Scalar.Clamp(state.SmoothedThrottle, -1f, 1f),
            Scalar.Clamp01(state.SmoothedBrake),
            finalSteering,
            wantsReset,
            brakingToReverse,
            state.CruiseActive,
            maxSpeedMps);
    }

    /// <summary>
    /// The throttle and engine strength to hand to the game's job so that it pushes and brakes as asked on every step. On every
    /// 12th step the job sets the brake to 1 - |throttle| by itself, felt as a stab five times a second: so the throttle stands
    /// for the released brake here, and the engine strength makes up the push <c>GroundVehicleJob_Math2</c> works out.
    /// </summary>
    public static (float Throttle, float Acceleration) JobPedals(float throttle, float brake, float speedMps, float acceleration)
    {
        float released = 1f - Scalar.Clamp01(brake);
        if (released <= 0f) return (0f, acceleration);
        float gear = 40f / MathF.Max(MathF.Abs(speedMps), 1f);
        float push = acceleration * MathF.Min(MathF.Abs(throttle) * gear, 5f);
        return (throttle < 0f ? -released : released, push / MathF.Min(released * gear, 5f));
    }

    /// <summary>
    /// Detects overturned/rolled vehicles and computes a smooth world-space righting torque
    /// to roll them upright without violent snaps.
    /// </summary>
    public static GroundRightingOutput EvaluateRighting(
        Vec3 vehicleUp,
        Vec3 vehicleForward,
        Vec3 angularVelocityWorld,
        float dt,
        ref float overturnedSeconds,
        float delaySeconds = 1.8f,
        float uprightCosThreshold = 0.55f,
        float proportionalGain = 2.4f,
        float dampingGain = 0.65f,
        float maxTorque = 1.6f)
    {
        float safeDt = dt > 0f ? MathF.Min(dt, 0.25f) : 0f;
        Vec3 upNorm = vehicleUp.Normalized;
        if (upNorm.SqrLength < 1e-6f)
            return new GroundRightingOutput(false, false, Vec3.Zero);

        float dotUp = Vec3.Dot(upNorm, Vec3.Up);
        bool overturned = dotUp < uprightCosThreshold;
        if (!overturned)
        {
            overturnedSeconds = MathF.Max(0f, overturnedSeconds - safeDt * 3f);
            return new GroundRightingOutput(false, false, Vec3.Zero);
        }

        overturnedSeconds += safeDt;
        if (overturnedSeconds < delaySeconds)
            return new GroundRightingOutput(true, false, Vec3.Zero);

        // Axis rotating vehicleUp toward world Up (Unity left-handed: Cross(up, worldUp) gives roll axis)
        Vec3 axis = Vec3.Cross(upNorm, Vec3.Up);
        float axisLen = axis.Length;
        Vec3 axisDir;
        float tiltAngleRad;

        if (axisLen > 1e-3f)
        {
            axisDir = axis / axisLen;
            tiltAngleRad = MathF.Acos(Scalar.Clamp(dotUp, -1f, 1f));
        }
        else
        {
            // Completely inverted (dotUp ~ -1): roll cleanly around hull forward axis
            Vec3 fwdNorm = vehicleForward.Horizontal.Normalized;
            axisDir = fwdNorm.SqrLength > 1e-6f ? fwdNorm : Vec3.Forward;
            tiltAngleRad = MathF.PI;
        }

        float currentRateAlongAxis = Vec3.Dot(angularVelocityWorld, axisDir);
        float torqueMag = Scalar.Clamp(tiltAngleRad * proportionalGain - currentRateAlongAxis * dampingGain, -maxTorque, maxTorque);
        return new GroundRightingOutput(true, true, axisDir * torqueMag);
    }

    private static float MoveToward(float current, float target, float maxDelta)
    {
        if (maxDelta <= 0f) return current;
        float diff = target - current;
        if (MathF.Abs(diff) <= maxDelta) return target;
        return current + MathF.Sign(diff) * maxDelta;
    }
}
