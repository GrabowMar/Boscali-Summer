using System;

namespace BoscaliSummer.Core.Math;

/// <summary>
/// Pure ballistic arc intercept result produced by <see cref="BallisticComputer"/>.
/// </summary>
internal readonly struct BallisticArcSolution
{
    public readonly bool Valid;
    public readonly Vec3 AimDirection;
    public readonly Vec3 InterceptPoint;
    public readonly float FlightTimeSeconds;
    public readonly float RangeMeters;
    public readonly float PitchRad;
    public readonly bool HighArc;

    public BallisticArcSolution(
        bool valid,
        Vec3 aimDirection,
        Vec3 interceptPoint,
        float flightTimeSeconds,
        float rangeMeters,
        float pitchRad,
        bool highArc)
    {
        Valid = valid;
        AimDirection = aimDirection;
        InterceptPoint = interceptPoint;
        FlightTimeSeconds = flightTimeSeconds;
        RangeMeters = rangeMeters;
        PitchRad = pitchRad;
        HighArc = highArc;
    }
}

/// <summary>
/// Pure-C# ballistic computer supporting vacuum trajectories, quadratic aerodynamic drag
/// (<c>dv/dt = -g*up - |v|*v*(dragCoef / muzzleVelocity)</c>), shooter velocity inheritance,
/// iterative moving-target lead, and closest-point-of-approach (CPA) proximity geometry.
/// </summary>
internal static class BallisticComputer
{
    public const float DefaultGravity = Scalar.G;

    /// <summary>
    /// Solves vacuum ballistic pitch angle (radians) and time-of-flight for horizontal distance
    /// <paramref name="dx"/> and vertical offset <paramref name="dy"/>.
    /// </summary>
    public static bool TrySolveVacuumPitch(
        float dx,
        float dy,
        float launchSpeed,
        float gravity,
        bool highArc,
        out float pitchRad,
        out float flightTimeSeconds)
    {
        pitchRad = 0f;
        flightTimeSeconds = 0f;
        if (launchSpeed <= 1f || dx < 0f) return false;

        if (gravity <= 1e-4f || dx < 1e-3f)
        {
            pitchRad = MathF.Atan2(dy, MathF.Max(dx, 1e-5f));
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            flightTimeSeconds = dist / launchSpeed;
            return true;
        }

        float v2 = launchSpeed * launchSpeed;
        float v4 = v2 * v2;
        float disc = v4 - gravity * (gravity * dx * dx + 2f * dy * v2);
        if (disc < 0f) return false;

        float sqrtDisc = MathF.Sqrt(disc);
        float tanTheta = (highArc ? (v2 + sqrtDisc) : (v2 - sqrtDisc)) / (gravity * dx);
        pitchRad = MathF.Atan(tanTheta);
        float cosTheta = MathF.Cos(pitchRad);
        if (cosTheta <= 1e-5f) return false;

        flightTimeSeconds = dx / (launchSpeed * cosTheta);
        return flightTimeSeconds >= 0f && Scalar.IsFinite(flightTimeSeconds);
    }

    /// <summary>
    /// Compensates for shooter velocity inheritance (<c>v_shell = barrelDir * muzzleVelocity + shooterVel</c>),
    /// returning the barrel direction whose projectile departs along <paramref name="flightDir"/> and its resulting speed.
    /// </summary>
    public static Vec3 BarrelDirection(Vec3 flightDir, float muzzleVelocity, Vec3 shooterVel, out float launchSpeed)
    {
        Vec3 along = flightDir.Normalized;
        float ahead = Vec3.Dot(along, shooterVel);
        float disc = ahead * ahead - shooterVel.SqrLength + muzzleVelocity * muzzleVelocity;
        launchSpeed = muzzleVelocity;
        if (muzzleVelocity <= 1f || disc <= 0f) return along;
        launchSpeed = ahead + MathF.Sqrt(disc);
        return ((along * launchSpeed - shooterVel) / muzzleVelocity).Normalized;
    }

    /// <summary>
    /// Integrates vertical height and flight time at horizontal distance <paramref name="targetDx"/> under gravity
    /// and quadratic drag (<paramref name="dragScale"/> = <c>dragCoef / muzzleVelocity</c>).
    /// </summary>
    public static bool SimulateDraggedRange(
        float targetDx,
        float launchSpeed,
        float pitchRad,
        float gravity,
        float dragScale,
        out float yAtRange,
        out float timeAtRange)
    {
        yAtRange = 0f;
        timeAtRange = 0f;
        if (targetDx <= 0f || launchSpeed <= 1f) return false;

        float x = 0f;
        float y = 0f;
        float vx = launchSpeed * MathF.Cos(pitchRad);
        float vy = launchSpeed * MathF.Sin(pitchRad);
        float dt = targetDx > 5000f ? 0.08f : 0.03f;
        float t = 0f;
        const int MaxSteps = 1200;

        for (int step = 0; step < MaxSteps; step++)
        {
            float prevX = x;
            float prevY = y;
            float prevT = t;

            vy -= gravity * dt;
            float speed = MathF.Sqrt(vx * vx + vy * vy);
            float dragFactor = speed * dragScale * dt;
            if (dragFactor > 0.5f) dragFactor = 0.5f;
            vx -= vx * dragFactor;
            vy -= vy * dragFactor;

            x += vx * dt;
            y += vy * dt;
            t += dt;

            if (x >= targetDx)
            {
                float frac = (x - prevX) > 1e-5f ? Scalar.Clamp01((targetDx - prevX) / (x - prevX)) : 1f;
                yAtRange = Scalar.Lerp(prevY, y, frac);
                timeAtRange = Scalar.Lerp(prevT, t, frac);
                return true;
            }

            if (vx <= 1f)
                return false;
        }

        return false;
    }

    /// <summary>
    /// Computes the world point where a projectile fired now along <paramref name="barrelDir"/> crosses
    /// horizontal <paramref name="distance"/> metres (accounting for drop, quadratic drag, and shooter velocity).
    /// </summary>
    public static bool TryPointAtDistance(
        Vec3 muzzlePos,
        Vec3 barrelDir,
        float muzzleVelocity,
        Vec3 shooterVel,
        float distance,
        float gravity,
        float dragCoef,
        out Vec3 point)
    {
        point = muzzlePos;
        if (muzzleVelocity <= 1f || distance <= 0f) return false;
        Vec3 velocity = barrelDir.Normalized * muzzleVelocity + shooterVel;
        float flat = MathF.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        if (flat < 1f || !SimulateDraggedRange(
                distance,
                velocity.Length,
                MathF.Atan2(velocity.Y, flat),
                MathF.Max(gravity, 0f),
                MathF.Max(dragCoef, 0f) / muzzleVelocity,
                out float height,
                out _))
            return false;

        point = muzzlePos + new Vec3(velocity.X / flat * distance, height, velocity.Z / flat * distance);
        return true;
    }

    /// <summary>
    /// Solves an iterative moving-target ballistic intercept with optional quadratic drag and shooter velocity inheritance.
    /// </summary>
    public static bool TrySolveIntercept(
        Vec3 muzzlePos,
        float muzzleVelocity,
        Vec3 targetPos,
        Vec3 targetVel,
        out BallisticArcSolution solution,
        Vec3 shooterVel = default,
        float gravity = DefaultGravity,
        float dragCoef = 0f,
        bool highArc = false,
        int iterations = 5)
    {
        Vec3 toInitial = targetPos - muzzlePos;
        float initialDist = toInitial.Length;
        Vec3 fallbackDir = initialDist > 1e-4f ? toInitial / initialDist : Vec3.Forward;

        if (muzzleVelocity <= 1f || initialDist < 1e-3f)
        {
            solution = new BallisticArcSolution(false, fallbackDir, targetPos, 0f, initialDist, 0f, highArc);
            return false;
        }

        float g = MathF.Max(gravity, 0f);
        float drag = MathF.Max(dragCoef, 0f);
        int iters = System.Math.Clamp(iterations, 1, 10);
        float flightTime = initialDist / muzzleVelocity;
        Vec3 predicted = targetPos;
        Vec3 aimDir = fallbackDir;
        float solvedPitch = 0f;
        bool solved = false;
        bool moving = shooterVel.SqrLength > 0.25f;
        float launchSpeed = muzzleVelocity;

        for (int i = 0; i < iters; i++)
        {
            predicted = targetPos + targetVel * flightTime;
            if (!TrySolveStaticPoint(
                muzzlePos,
                predicted,
                launchSpeed,
                muzzleVelocity,
                g,
                drag,
                highArc,
                out Vec3 candidateDir,
                out float candidatePitch,
                out float candidateTime))
            {
                solved = false;
                break;
            }

            aimDir = candidateDir;
            solvedPitch = candidatePitch;
            solved = true;

            float nextLaunch = muzzleVelocity;
            if (moving) BarrelDirection(candidateDir, muzzleVelocity, shooterVel, out nextLaunch);
            bool steady = MathF.Abs(nextLaunch - launchSpeed) < 0.5f;
            launchSpeed = nextLaunch;

            float deltaT = MathF.Abs(candidateTime - flightTime);
            flightTime = candidateTime;
            if (deltaT < 2e-3f && steady)
                break;
        }

        if (solved && moving)
            aimDir = BarrelDirection(aimDir, muzzleVelocity, shooterVel, out _);

        float solvedRange = (predicted - muzzlePos).Length;
        solution = new BallisticArcSolution(solved, aimDir, predicted, solved ? flightTime : 0f, solvedRange, solvedPitch, highArc);
        return solved;
    }

    /// <summary>
    /// Time in <c>[0, maxTime]</c> of closest linear approach for relative state <c>relPos + relVel * t</c>.
    /// </summary>
    public static float ClosestApproachTime(Vec3 relPos, Vec3 relVel, float maxTime)
    {
        float speedSq = relVel.SqrLength;
        if (speedSq < 1e-6f || maxTime <= 0f) return 0f;
        return Scalar.Clamp(-Vec3.Dot(relPos, relVel) / speedSq, 0f, maxTime);
    }

    /// <summary>
    /// Squared distance from <paramref name="point"/> to segment <c>[segStart, segEnd]</c> and normalized parameter <paramref name="t01"/>.
    /// </summary>
    public static float ClosestApproachSegmentSq(Vec3 segStart, Vec3 segEnd, Vec3 point, out float t01)
    {
        Vec3 ab = segEnd - segStart;
        float lenSq = ab.SqrLength;
        if (lenSq < 1e-8f)
        {
            t01 = 0f;
            return (point - segStart).SqrLength;
        }

        t01 = Scalar.Clamp01(Vec3.Dot(point - segStart, ab) / lenSq);
        return (point - (segStart + ab * t01)).SqrLength;
    }

    public static bool TrySolveStaticPoint(
        Vec3 muzzlePos,
        Vec3 targetPos,
        float launchSpeed,
        float muzzleVelocity,
        float gravity,
        float dragCoef,
        bool highArc,
        out Vec3 aimDir,
        out float solvedPitchRad,
        out float flightTimeSeconds)
    {
        aimDir = Vec3.Forward;
        solvedPitchRad = 0f;
        flightTimeSeconds = 0f;

        Vec3 delta = targetPos - muzzlePos;
        float dx = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        float dy = delta.Y;
        float dragScale = dragCoef / muzzleVelocity;

        if (!TrySolveVacuumPitch(dx, dy, launchSpeed, gravity, highArc, out float pitchRad, out float vacTime))
            return false;

        Vec3 horizDir = dx > 1e-4f ? new Vec3(delta.X / dx, 0f, delta.Z / dx) : Vec3.Forward;
        if (dragCoef <= 1e-5f || dx < 1e-2f)
        {
            solvedPitchRad = pitchRad;
            aimDir = ComposeDir(horizDir, pitchRad);
            flightTimeSeconds = vacTime;
            return true;
        }

        float currentPitch = pitchRad;
        for (int corr = 0; corr < 3; corr++)
        {
            if (!SimulateDraggedRange(dx, launchSpeed, currentPitch, gravity, dragScale, out float simY, out _))
                return false;

            float errY = dy - simY;
            if (MathF.Abs(errY) < 0.15f)
                break;

            float probeStep = highArc ? -0.015f : 0.015f;
            float probePitch = Scalar.Clamp(currentPitch + probeStep, -1.5f, 1.54f);
            if (!SimulateDraggedRange(dx, launchSpeed, probePitch, gravity, dragScale, out float probeY, out _))
                break;

            float slope = (probeY - simY) / (probePitch - currentPitch);
            if (MathF.Abs(slope) < 1e-3f)
                break;

            float step = Scalar.Clamp(errY / slope, -0.25f, 0.25f);
            currentPitch = Scalar.Clamp(currentPitch + step, -1.5f, 1.54f);
        }

        if (!SimulateDraggedRange(dx, launchSpeed, currentPitch, gravity, dragScale, out float finalY, out float finalT))
            return false;

        if (MathF.Abs(finalY - dy) > MathF.Max(25f, dx * 0.04f))
            return false;

        solvedPitchRad = currentPitch;
        aimDir = ComposeDir(horizDir, currentPitch);
        flightTimeSeconds = finalT;
        return true;
    }

    private static Vec3 ComposeDir(Vec3 horizDir, float pitchRad)
    {
        float c = MathF.Cos(pitchRad);
        float s = MathF.Sin(pitchRad);
        return new Vec3(horizDir.X * c, s, horizDir.Z * c).Normalized;
    }
}
