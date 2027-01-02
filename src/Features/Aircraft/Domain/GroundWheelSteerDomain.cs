using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Pure multi-axle Ackermann front-wheel steering math shared by wheeled ground vehicles and PlayableVehicles interop.
/// </summary>
internal static class GroundWheelSteerDomain
{
    public const float JobWheelGain = 0.5f;
    public const float JobSpinGain = 0.2f;
    public const float SteerSlewDegPerS = 95f;
    public const float MinKinematicSpeedMps = 0.4f;
    public const float MinInnerClearanceM = 0.35f;

    private const float RadToDeg = 180f / MathF.PI;
    private const float DegToRad = MathF.PI / 180f;

    /// <summary>
    /// Computes the longitudinal Z coordinate of the fixed rear bogie center from front-to-back axle Z positions.
    /// Returns NaN if fewer than two axles exist or no fixed rear axle remains.
    /// </summary>
    public static float ComputeRearPivotZ(float[] axleZ, int steeredAxles)
    {
        if (axleZ == null || axleZ.Length < 2) return float.NaN;
        int firstFixed = Math.Clamp(steeredAxles, 1, axleZ.Length - 1);
        float sum = 0f;
        int count = 0;
        for (int i = firstFixed; i < axleZ.Length; i++)
        {
            sum += axleZ[i];
            count++;
        }
        return count > 0 ? sum / count : float.NaN;
    }

    /// <summary>
    /// Recovers normalized [-1, +1] steering wheel command (+ right) from GroundVehicleJob inputs and yaw rate.
    /// </summary>
    public static float RecoverSteerCommand(float jobSteering, float angularVelYRad)
    {
        if (!float.IsFinite(jobSteering) || !float.IsFinite(angularVelYRad)) return 0f;
        float raw = (jobSteering + JobSpinGain * angularVelYRad) / JobWheelGain;
        return Math.Clamp(raw, -1f, 1f);
    }

    /// <summary>
    /// Estimates centerline front-axle steer angle (+ right, degrees) from observed forward velocity and yaw rate
    /// for remote multiplayer clients that do not run local GroundVehicleJobs.
    /// </summary>
    public static float KinematicCenterAngleDeg(float forwardSpeedMps, float yawRateRad, float refWheelbaseM, float maxSteerDeg)
    {
        if (!float.IsFinite(forwardSpeedMps) || !float.IsFinite(yawRateRad) ||
            refWheelbaseM <= 0.1f || maxSteerDeg <= 0f || MathF.Abs(forwardSpeedMps) < MinKinematicSpeedMps)
            return 0f;

        float rad = MathF.Atan(yawRateRad * refWheelbaseM / forwardSpeedMps);
        return Math.Clamp(rad * RadToDeg, -maxSteerDeg, maxSteerDeg);
    }

    /// <summary>
    /// Computes the true Ackermann yaw angle (degrees, + right about Unity +Y) for a steered wheel at
    /// (<paramref name="wheelX"/>, <paramref name="axleZ"/>) given the centerline front-axle lock angle.
    /// </summary>
    public static float AckermannWheelDeg(
        float axleZ,
        float wheelX,
        float pivotZ,
        float refWheelbaseM,
        float centerAngleDeg,
        float maxWheelDeg)
    {
        if (!float.IsFinite(centerAngleDeg) || MathF.Abs(centerAngleDeg) < 0.01f ||
            refWheelbaseM <= 0.1f || maxWheelDeg <= 0f)
            return 0f;

        float dz = axleZ - pivotZ;
        if (MathF.Abs(dz) < 1e-4f) return 0f;

        float tan = MathF.Tan(centerAngleDeg * DegToRad);
        if (MathF.Abs(tan) < 1e-5f) return 0f;

        float turnRadius = refWheelbaseM / tan;
        float dx = turnRadius - wheelX;
        if (dx * turnRadius <= 0f || MathF.Abs(dx) < MinInnerClearanceM)
            return MathF.Sign(centerAngleDeg) * (dz >= 0f ? maxWheelDeg : -maxWheelDeg);

        float deg = MathF.Atan(dz / dx) * RadToDeg;
        return Math.Clamp(deg, -maxWheelDeg, maxWheelDeg);
    }

    /// <summary>Rate-limits steering transition smoothly without overshoot.</summary>
    public static float StepAngle(float currentDeg, float targetDeg, float maxRateDegPerS, float dt)
    {
        if (!float.IsFinite(currentDeg)) currentDeg = 0f;
        if (!float.IsFinite(targetDeg)) targetDeg = 0f;
        if (dt <= 0f || maxRateDegPerS <= 0f) return currentDeg;

        float delta = targetDeg - currentDeg;
        float step = maxRateDegPerS * dt;
        if (MathF.Abs(delta) <= step) return targetDeg;
        return currentDeg + MathF.Sign(delta) * step;
    }

    /// <summary>
    /// Validates the steered-axle count passed to optional third-party PlayableVehicles interop,
    /// guaranteeing at least one fixed rear axle remains.
    /// </summary>
    public static int ResolvePlayableVehiclesSteeredAxles(int requestedSteeredAxles, int totalAxles)
    {
        if (requestedSteeredAxles <= 1 || totalAxles < 2) return 0;
        return Math.Clamp(requestedSteeredAxles, 1, totalAxles - 1);
    }
}
