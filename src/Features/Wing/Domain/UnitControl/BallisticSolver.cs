using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

/// <summary>
/// Turret kinematic mount and weapon range limits used for envelope validation.
/// </summary>
internal struct TurretEnvelope
{
    public Vec3 MountOrigin;
    /// <summary>World forward direction of turret base (0 deg azimuth reference).</summary>
    public Vec3 MountForward;
    /// <summary>World up direction of turret base.</summary>
    public Vec3 MountUp;
    public float MinElevationDeg;
    public float MaxElevationDeg;
    /// <summary>Half-angle traverse limit in degrees (>= 180 means full 360-degree rotation).</summary>
    public float MaxTraverseDeg;
    public float MinRangeMeters;
    public float MaxRangeMeters;

    public static TurretEnvelope Unrestricted(float maxRangeMeters = 25000f, float minRangeMeters = 0f) => new TurretEnvelope
    {
        MountOrigin = Vec3.Zero,
        MountForward = Vec3.Forward,
        MountUp = Vec3.Up,
        MinElevationDeg = -15f,
        MaxElevationDeg = 85f,
        MaxTraverseDeg = 180f,
        MinRangeMeters = minRangeMeters,
        MaxRangeMeters = maxRangeMeters,
    };
}

internal readonly struct BallisticSolution
{
    public readonly BallisticStatus Status;
    public readonly Vec3 AimDirection;
    public readonly Vec3 LeadPoint;
    public readonly float FlightTimeSeconds;
    public readonly float RangeMeters;
    public readonly float ElevationDeg;
    public readonly float AzimuthDeg;
    public readonly bool IsHighArc;
    public readonly bool WithinEnvelope;

    public BallisticSolution(
        BallisticStatus status,
        Vec3 aimDirection,
        Vec3 leadPoint,
        float flightTimeSeconds,
        float rangeMeters,
        float elevationDeg,
        float azimuthDeg,
        bool isHighArc,
        bool withinEnvelope)
    {
        Status = status;
        AimDirection = aimDirection;
        LeadPoint = leadPoint;
        FlightTimeSeconds = flightTimeSeconds;
        RangeMeters = rangeMeters;
        ElevationDeg = elevationDeg;
        AzimuthDeg = azimuthDeg;
        IsHighArc = isHighArc;
        WithinEnvelope = withinEnvelope;
    }
}

internal readonly struct IndirectRangeBand
{
    public readonly float MinRangeMeters;
    public readonly float MaxRangeMeters;
    public readonly float OptimalElevationDeg;

    public IndirectRangeBand(float minRangeMeters, float maxRangeMeters, float optimalElevationDeg)
    {
        MinRangeMeters = minRangeMeters;
        MaxRangeMeters = maxRangeMeters;
        OptimalElevationDeg = optimalElevationDeg;
    }
}

internal readonly struct ProxFuseCandidate
{
    public readonly uint UnitId;
    public readonly Vec3 Position;
    public readonly Vec3 Velocity;
    public readonly bool IsMissile;
    public readonly bool IsAircraft;

    public ProxFuseCandidate(uint unitId, Vec3 position, Vec3 velocity, bool isMissile, bool isAircraft)
    {
        UnitId = unitId;
        Position = position;
        Velocity = velocity;
        IsMissile = isMissile;
        IsAircraft = isAircraft;
    }
}

/// <summary>
/// Pure-C# ballistic computer: gravity drop, optional Nuclear Option 0.35 <c>BulletSim</c> quadratic drag, the firing
/// unit's own speed, iterative moving-target lead, low/high artillery arcs, turret envelope checks, and SPAAG 15-deg
/// proximity-fuse assist.
/// </summary>
internal static class BallisticSolver
{
    public const float DefaultGravity = Scalar.G;
    public const float DefaultSpaagConeDeg = 15f;

    /// <summary>
    /// Solves projectile drop and moving-target lead for direct fire or indirect artillery/naval fire.
    /// When <paramref name="dragCoef"/> &gt; 0, refines the vacuum trajectory against Nuclear Option 0.35's
    /// <c>BulletSim.cs:91-92</c> drag law: <c>dv/dt = -g*up - |v|*v*(dragCoef / muzzleVelocity)</c>.
    /// </summary>
    public static BallisticSolution Solve(
        Vec3 muzzlePos,
        float muzzleVelocity,
        Vec3 targetPos,
        Vec3 targetVel,
        in TurretEnvelope envelope,
        float gravity = DefaultGravity,
        float dragCoef = 0f,
        bool preferHighArc = false,
        bool allowArcFallback = false,
        bool hasAmmo = true,
        bool reloading = false,
        bool stowed = false,
        int leadIterations = 5,
        Vec3 shooterVel = default)
    {
        Vec3 toInitial = targetPos - muzzlePos;
        float initialDist = toInitial.Length;
        Vec3 fallbackDir = initialDist > 1e-4f ? toInitial / initialDist : envelope.MountForward.Normalized;
        if (fallbackDir.SqrLength < 1e-6f) fallbackDir = Vec3.Forward;

        if (muzzleVelocity <= 1f || initialDist < 1e-3f)
        {
            ComputeMountAngles(fallbackDir, envelope, out float fElev, out float fAz);
            return new BallisticSolution(
                ResolvePriorityStatus(BallisticStatus.OutOfRange, hasAmmo, reloading, stowed),
                fallbackDir,
                targetPos,
                0f,
                initialDist,
                fElev,
                fAz,
                preferHighArc,
                false);
        }

        float g = MathF.Max(gravity, 0f);
        int iters = Math.Clamp(leadIterations, 1, 10);
        float flightTime = initialDist / muzzleVelocity;
        Vec3 predicted = targetPos;
        bool solved = false;
        bool usedHighArc = preferHighArc;
        Vec3 aimDir = fallbackDir;
        // The shell leaves faster or slower than the muzzle velocity when the unit drives towards or away.
        bool moving = shooterVel.SqrLength > 0.25f;
        float launch = muzzleVelocity;

        for (int i = 0; i < iters; i++)
        {
            predicted = targetPos + targetVel * flightTime;
            if (!TrySolvePoint(muzzlePos, predicted, launch, muzzleVelocity, g, dragCoef, preferHighArc,
                out Vec3 candidateDir, out float candidateTime))
            {
                solved = false;
                break;
            }

            usedHighArc = preferHighArc;
            if (allowArcFallback && !IsDirectionWithinAngles(candidateDir, envelope))
            {
                if (TrySolvePoint(muzzlePos, predicted, launch, muzzleVelocity, g, dragCoef, !preferHighArc,
                    out Vec3 altDir, out float altTime) &&
                    IsDirectionWithinAngles(altDir, envelope))
                {
                    candidateDir = altDir;
                    candidateTime = altTime;
                    usedHighArc = !preferHighArc;
                }
            }

            aimDir = candidateDir;
            solved = true;
            float nextLaunch = muzzleVelocity;
            if (moving) BarrelDirection(candidateDir, muzzleVelocity, shooterVel, out nextLaunch);
            bool steady = MathF.Abs(nextLaunch - launch) < 0.5f;
            launch = nextLaunch;
            float deltaT = MathF.Abs(candidateTime - flightTime);
            flightTime = candidateTime;
            if (deltaT < 2e-3f && steady)
                break;
        }

        if (solved && moving) aimDir = BarrelDirection(aimDir, muzzleVelocity, shooterVel, out _);

        float solvedRange = (predicted - muzzlePos).Length;
        ComputeMountAngles(aimDir, envelope, out float elevDeg, out float azDeg);

        if (!solved)
        {
            return new BallisticSolution(
                ResolvePriorityStatus(BallisticStatus.OutOfRange, hasAmmo, reloading, stowed),
                aimDir,
                predicted,
                0f,
                solvedRange,
                elevDeg,
                azDeg,
                usedHighArc,
                false);
        }

        bool withinRange = solvedRange >= envelope.MinRangeMeters &&
            (envelope.MaxRangeMeters <= 0f || solvedRange <= envelope.MaxRangeMeters);
        bool withinAngles = IsWithinAngles(elevDeg, azDeg, envelope);
        bool withinEnvelope = withinRange && withinAngles;

        BallisticStatus geometryStatus;
        if (!withinRange)
            geometryStatus = BallisticStatus.OutOfRange;
        else if (!withinAngles)
            geometryStatus = BallisticStatus.ElevationLimit;
        else
            geometryStatus = targetVel.SqrLength > 0.25f ? BallisticStatus.LeadSolution : BallisticStatus.Ready;

        return new BallisticSolution(
            ResolvePriorityStatus(geometryStatus, hasAmmo, reloading, stowed),
            aimDir,
            predicted,
            flightTime,
            solvedRange,
            elevDeg,
            azDeg,
            usedHighArc,
            withinEnvelope);
    }

    /// <summary>
    /// Computes both low-angle (direct) and high-angle (indirect) firing solutions for artillery,
    /// MLRS, or >=90mm naval guns.
    /// </summary>
    public static void SolveIndirectPair(
        Vec3 muzzlePos,
        float muzzleVelocity,
        Vec3 targetPos,
        Vec3 targetVel,
        in TurretEnvelope envelope,
        float gravity,
        float dragCoef,
        out BallisticSolution lowArc,
        out BallisticSolution highArc)
    {
        lowArc = Solve(muzzlePos, muzzleVelocity, targetPos, targetVel, envelope, gravity, dragCoef,
            preferHighArc: false, allowArcFallback: false);
        highArc = Solve(muzzlePos, muzzleVelocity, targetPos, targetVel, envelope, gravity, dragCoef,
            preferHighArc: true, allowArcFallback: false);
    }

    /// <summary>
    /// Computes ballistic min/max range rings for a gun's elevation limits and optional weapon range cap.
    /// When <paramref name="preferHighArc"/> is false (direct / low-angle fire), only <paramref name="weaponMinRangeMeters"/>
    /// and any positive minimum elevation floor restrict the inner deadzone.
    /// </summary>
    public static IndirectRangeBand ComputeIndirectRangeBand(
        float muzzleVelocity,
        float minElevationDeg,
        float maxElevationDeg,
        float gravity = DefaultGravity,
        float weaponMinRangeMeters = 0f,
        float weaponMaxRangeMeters = 0f,
        bool preferHighArc = true)
    {
        if (muzzleVelocity <= 1f || gravity <= 0.01f)
            return new IndirectRangeBand(weaponMinRangeMeters, weaponMaxRangeMeters, 45f);

        float clampedMin = Scalar.Clamp(minElevationDeg, -89f, 89f);
        float clampedMax = Scalar.Clamp(maxElevationDeg, clampedMin, 89f);
        float optimalDeg = Scalar.Clamp(45f, clampedMin, clampedMax);
        float v2OverG = (muzzleVelocity * muzzleVelocity) / gravity;
        float ballisticMax = v2OverG * MathF.Sin(2f * optimalDeg * Scalar.Deg2Rad);
        float maxRange = weaponMaxRangeMeters > 0f ? MathF.Min(ballisticMax, weaponMaxRangeMeters) : ballisticMax;

        // High-angle minimum range occurs at max elevation (when > 45 deg); low-angle fire is limited only by
        // positive minimum elevation and weaponMinRangeMeters.
        float ballisticMin;
        if (preferHighArc)
        {
            ballisticMin = clampedMax > 45f
                ? v2OverG * MathF.Sin(2f * clampedMax * Scalar.Deg2Rad)
                : 0f;
        }
        else
        {
            ballisticMin = clampedMin > 0f && clampedMin < 45f
                ? v2OverG * MathF.Sin(2f * clampedMin * Scalar.Deg2Rad)
                : 0f;
        }
        float minRange = MathF.Max(weaponMinRangeMeters, MathF.Min(ballisticMin, maxRange));

        return new IndirectRangeBand(MathF.Max(0f, minRange), MathF.Max(0f, maxRange), optimalDeg);
    }

    /// <summary>
    /// Evaluates vacuum ballistic pitch angle and flight time for horizontal range <paramref name="dx"/> and
    /// vertical offset <paramref name="dy"/>. Returns false if physically out of reach.
    /// </summary>
    public static bool TrySolveVacuumPitch(
        float dx,
        float dy,
        float muzzleVelocity,
        float gravity,
        bool highArc,
        out float pitchRad,
        out float flightTimeSeconds)
    {
        pitchRad = 0f;
        flightTimeSeconds = 0f;
        if (muzzleVelocity <= 1f) return false;

        if (gravity <= 1e-4f || dx < 1e-3f)
        {
            pitchRad = MathF.Atan2(dy, MathF.Max(dx, 1e-5f));
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            flightTimeSeconds = dist / muzzleVelocity;
            return true;
        }

        float v2 = muzzleVelocity * muzzleVelocity;
        float v4 = v2 * v2;
        float disc = v4 - gravity * (gravity * dx * dx + 2f * dy * v2);
        if (disc < 0f) return false;

        float sqrtDisc = MathF.Sqrt(disc);
        float tanTheta = (highArc ? (v2 + sqrtDisc) : (v2 - sqrtDisc)) / (gravity * dx);
        pitchRad = MathF.Atan(tanTheta);
        float cosTheta = MathF.Cos(pitchRad);
        if (cosTheta <= 1e-5f) return false;

        flightTimeSeconds = dx / (muzzleVelocity * cosTheta);
        return flightTimeSeconds >= 0f && Scalar.IsFinite(flightTimeSeconds);
    }

    /// <summary>
    /// SPAAG soft proximity-fuse target-assist selector: picks the best airborne/missile target
    /// inside a <paramref name="maxConeDeg"/> cone (default 15 deg) around <paramref name="aimRayDir"/>
    /// within <paramref name="maxRangeMeters"/>. Returns candidate index or -1.
    /// </summary>
    public static int SelectSpaagProximityAssist(
        Vec3 muzzlePos,
        Vec3 aimRayDir,
        float maxRangeMeters,
        ProxFuseCandidate[] candidates,
        int candidateCount,
        float maxConeDeg = DefaultSpaagConeDeg)
    {
        if (candidates == null || candidateCount <= 0 || maxRangeMeters <= 0f)
            return -1;

        Vec3 rayNorm = aimRayDir.Normalized;
        if (rayNorm.SqrLength < 1e-6f)
            return -1;

        int count = Math.Min(candidateCount, candidates.Length);
        float maxRangeSq = maxRangeMeters * maxRangeMeters;
        float minCos = MathF.Cos(Scalar.Clamp(maxConeDeg, 0.5f, 90f) * Scalar.Deg2Rad);

        int bestIdx = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            ProxFuseCandidate c = candidates[i];
            if (!c.IsAircraft && !c.IsMissile)
                continue;

            Vec3 delta = c.Position - muzzlePos;
            float distSq = delta.SqrLength;
            if (distSq < 1f || distSq > maxRangeSq)
                continue;

            float dist = MathF.Sqrt(distSq);
            float cosAngle = Vec3.Dot(delta, rayNorm) / dist;
            if (cosAngle < minCos)
                continue;

            float angleDeg = MathF.Acos(Scalar.Clamp(cosAngle, -1f, 1f)) * Scalar.Rad2Deg;
            // Prioritize tightest angular alignment, with a modest bonus for incoming missiles and closer targets
            float missileBonus = c.IsMissile ? 0.75f : 1.0f;
            float rangePenalty = (dist / maxRangeMeters) * 2.5f;
            float score = (angleDeg + rangePenalty) * missileBonus;

            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    /// <summary>
    /// Computes turret-relative elevation (deg) and azimuth (deg in [-180, 180], + = right)
    /// for a world direction vector in Unity's left-handed coordinate frame.
    /// </summary>
    public static void ComputeMountAngles(Vec3 worldDir, in TurretEnvelope envelope, out float elevationDeg, out float azimuthDeg)
    {
        Vec3 dir = worldDir.Normalized;
        Vec3 up = envelope.MountUp.Normalized;
        if (up.SqrLength < 1e-6f) up = Vec3.Up;

        Vec3 fwd = envelope.MountForward - up * Vec3.Dot(envelope.MountForward, up);
        fwd = fwd.Normalized;
        if (fwd.SqrLength < 1e-6f)
            fwd = MathF.Abs(Vec3.Dot(up, Vec3.Forward)) < 0.99f ? Vec3.Forward : Vec3.Right;

        // Unity left-handed: Cross(Up, Forward) == Right
        Vec3 right = Vec3.Cross(up, fwd).Normalized;

        float localUp = Scalar.Clamp(Vec3.Dot(dir, up), -1f, 1f);
        elevationDeg = MathF.Asin(localUp) * Scalar.Rad2Deg;

        float localFwd = Vec3.Dot(dir, fwd);
        float localRight = Vec3.Dot(dir, right);
        azimuthDeg = MathF.Atan2(localRight, localFwd) * Scalar.Rad2Deg;
    }

    /// <summary>
    /// The game adds the firing unit's own velocity to every bullet (<c>Gun.velocityInherit</c>). Returns the barrel
    /// direction whose shell then leaves along <paramref name="flightDir"/>, and the speed it leaves at.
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
    /// Where a shell leaving the barrel now passes <paramref name="distance"/> metres out over the ground: drop, drag and
    /// the unit's own speed included. False when it never gets that far.
    /// </summary>
    public static bool TryPointAtDistance(Vec3 muzzlePos, Vec3 barrelDir, float muzzleVelocity, Vec3 shooterVel,
        float distance, float gravity, float dragCoef, out Vec3 point)
    {
        point = muzzlePos;
        if (muzzleVelocity <= 1f || distance <= 0f) return false;
        Vec3 velocity = barrelDir.Normalized * muzzleVelocity + shooterVel;
        float flat = MathF.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        if (flat < 1f || !SimulateDraggedShotAtRange(distance, velocity.Length, MathF.Atan2(velocity.Y, flat),
                MathF.Max(gravity, 0f), MathF.Max(dragCoef, 0f) / muzzleVelocity, out float height, out _))
            return false;
        point = muzzlePos + new Vec3(velocity.X / flat * distance, height, velocity.Z / flat * distance);
        return true;
    }

    private static bool TrySolvePoint(
        Vec3 muzzlePos,
        Vec3 targetPos,
        float launchSpeed,
        float muzzleVelocity,
        float gravity,
        float dragCoef,
        bool highArc,
        out Vec3 aimDir,
        out float flightTimeSeconds)
    {
        aimDir = Vec3.Forward;
        flightTimeSeconds = 0f;

        Vec3 delta = targetPos - muzzlePos;
        float dx = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        float dy = delta.Y;
        float dragScale = dragCoef / muzzleVelocity;

        if (!TrySolveVacuumPitch(dx, dy, launchSpeed, gravity, highArc, out float pitchRad, out float vacTime))
            return false;

        Vec3 horizDir = dx > 1e-4f
            ? new Vec3(delta.X / dx, 0f, delta.Z / dx)
            : Vec3.Forward;

        if (dragCoef <= 1e-5f || dx < 1e-2f)
        {
            aimDir = ComposeDir(horizDir, pitchRad);
            flightTimeSeconds = vacTime;
            return true;
        }

        // Refine pitch against Nuclear Option 0.35's BulletSim quadratic drag law using 3 shooting corrections
        float currentPitch = pitchRad;
        for (int corr = 0; corr < 3; corr++)
        {
            if (!SimulateDraggedShotAtRange(dx, launchSpeed, currentPitch, gravity, dragScale, out float simY, out _))
                return false;

            float errY = dy - simY;
            if (MathF.Abs(errY) < 0.15f)
                break;

            // Approximate sensitivity dY/dPitch via secant perturbation
            float probeStep = highArc ? -0.015f : 0.015f;
            float probePitch = Scalar.Clamp(currentPitch + probeStep, -1.5f, 1.54f);
            if (!SimulateDraggedShotAtRange(dx, launchSpeed, probePitch, gravity, dragScale, out float probeY, out _))
                break;

            float slope = (probeY - simY) / (probePitch - currentPitch);
            if (MathF.Abs(slope) < 1e-3f)
                break;

            float step = Scalar.Clamp(errY / slope, -0.25f, 0.25f);
            currentPitch = Scalar.Clamp(currentPitch + step, -1.5f, 1.54f);
        }

        if (!SimulateDraggedShotAtRange(dx, launchSpeed, currentPitch, gravity, dragScale, out float finalY, out float finalT))
            return false;

        // If dragged projectile still falls far short of target height, target is beyond effective dragged reach
        if (MathF.Abs(finalY - dy) > MathF.Max(25f, dx * 0.04f))
            return false;

        aimDir = ComposeDir(horizDir, currentPitch);
        flightTimeSeconds = finalT;
        return true;
    }

    private static bool SimulateDraggedShotAtRange(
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

        float x = 0f;
        float y = 0f;
        float vx = launchSpeed * MathF.Cos(pitchRad);
        float vy = launchSpeed * MathF.Sin(pitchRad);
        float dt = targetDx > 5000f ? 0.08f : 0.03f;
        float t = 0f;
        const int maxSteps = 1200;

        for (int step = 0; step < maxSteps; step++)
        {
            float prevX = x;
            float prevY = y;
            float prevT = t;

            // Exact BulletSim.cs:91-92 Euler step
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

    private static Vec3 ComposeDir(Vec3 horizDir, float pitchRad)
    {
        float c = MathF.Cos(pitchRad);
        float s = MathF.Sin(pitchRad);
        return new Vec3(horizDir.X * c, s, horizDir.Z * c).Normalized;
    }

    private static bool IsDirectionWithinAngles(Vec3 dir, in TurretEnvelope envelope)
    {
        ComputeMountAngles(dir, envelope, out float elevDeg, out float azDeg);
        return IsWithinAngles(elevDeg, azDeg, envelope);
    }

    private static bool IsWithinAngles(float elevDeg, float azDeg, in TurretEnvelope envelope)
    {
        if (elevDeg < envelope.MinElevationDeg - 0.1f || elevDeg > envelope.MaxElevationDeg + 0.1f)
            return false;
        if (envelope.MaxTraverseDeg < 179.9f && MathF.Abs(azDeg) > envelope.MaxTraverseDeg + 0.1f)
            return false;
        return true;
    }

    private static BallisticStatus ResolvePriorityStatus(BallisticStatus geometryStatus, bool hasAmmo, bool reloading, bool stowed)
    {
        if (stowed) return BallisticStatus.Stowed;
        if (!hasAmmo) return BallisticStatus.NoAmmo;
        if (reloading) return BallisticStatus.Reloading;
        return geometryStatus;
    }
}
