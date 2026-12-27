using System;
using System.Collections.Generic;
using CoreRoadGraphCsr = BoscaliSummer.Core.Ai.Flight.Ground.RoadGraphCsr;
using CoreRoadGraphPathfinder = BoscaliSummer.Core.Ai.Flight.Ground.RoadGraphPathfinder;

namespace BoscaliSummer.Features.Theater.Domain.TheaterOps;

/// <summary>
/// Thin Theater domain adapter over <see cref="BoscaliSummer.Core.Ai.Flight.Ground.RoadGraphCsr"/>
/// preserving offline test compatibility while eliminating duplicated CSR/island graph machinery.
/// </summary>
internal sealed class RoadGraphCsr
{
    internal readonly CoreRoadGraphCsr Core;

    public int NodeCount => Core.NodeCount;
    public int EdgeCount => Core.EdgeCount;
    public float[] X => Core.X;
    public float[] Y => Core.Y;
    public float[] Z => Core.Z;
    public int[] EdgeOffset => Core.EdgeOffset;
    public int[] EdgeTo => Core.EdgeTo;
    public float[] EdgeLength => Core.EdgeLength;
    public bool AdmissibleHeuristic => Core.AdmissibleHeuristic;
    public int[] Island => Core.Island;
    public int[][] IslandNodes => Core.IslandNodes;

    public RoadGraphCsr(
        int nodeCount,
        float[] x,
        float[] y,
        float[] z,
        int[] edgeOffset,
        int[] edgeTo,
        float[] edgeLength,
        bool admissibleHeuristic)
    {
        Core = new CoreRoadGraphCsr(nodeCount, x, y, z, edgeOffset, edgeTo, edgeLength, admissibleHeuristic);
    }

    public static bool ComputeAdmissible(
        int nodeCount,
        float[] x,
        float[] y,
        float[] z,
        int[] edgeOffset,
        int[] edgeTo,
        float[] edgeLength) =>
        CoreRoadGraphCsr.ComputeAdmissible(nodeCount, x, y, z, edgeOffset, edgeTo, edgeLength);
}

/// <summary>
/// Thin Theater domain adapter over <see cref="BoscaliSummer.Core.Ai.Flight.Ground.RoadGraphPathfinder"/>.
/// </summary>
internal sealed class RoadPathfinderAStar
{
    private readonly CoreRoadGraphPathfinder inner = new CoreRoadGraphPathfinder();

    public int Capacity => inner.Capacity;
    public int Generation => inner.Generation;

    public void EnsureCapacity(int nodeCount) => inner.EnsureCapacity(nodeCount);

    internal void SetGenerationForTest(int value) => inner.SetGenerationForTest(value);

    public bool FindPath(RoadGraphCsr graph, int startIdx, int goalIdx, List<int> pathIndices) =>
        inner.FindPath(graph != null ? graph.Core : null, startIdx, goalIdx, pathIndices);

    public int NearestReached(RoadGraphCsr graph, int toIdx) =>
        inner.NearestReached(graph.Core, toIdx);

    public static int Nearest(RoadGraphCsr graph, int[] nodes, int toIdx) =>
        CoreRoadGraphPathfinder.Nearest(graph.Core, nodes, toIdx);
}

/// <summary>
/// Pure, unit-testable policy rules for Ground & Air unit lobotomy, sleep, Far-LOD, and simple-physics safety.
/// </summary>
internal static class UnitLobotomyPolicy
{
    public const float SleepMaxSpeedMps = 0.25f;
    public const float FarLodTier2MinMeters = 8000f;
    public const double FarLodTier1ExtraNetS = 0.35;
    public const double FarLodTier2ExtraNetS = 0.75;
    public const float AirPhysicsToggleCooldownS = 2.0f;
    public const float AirPhysicsMaxGForce = 2.0f;

    /// <summary>
    /// Combat safety gate for GroupSharedSensorPatch:
    /// Vanilla direct-fire turrets (assignedTargetDetectors / parentUnitTargetDetector) ONLY acquire
    /// targets via TargetDetector.VisualCheck -> onDetectTarget and NEVER read FactionHQ.trackingDatabase.
    /// Therefore VisualCheck MUST NEVER be suppressed on any turret-armed ground vehicle or aircraft.
    /// </summary>
    public static bool ShouldSuppressVisualCheck(
        bool lobotomyEnabled,
        bool isServer,
        bool isPossessed,
        bool hasTurrets,
        bool isUnarmedGroundFollower,
        bool isNonTurretAirWingman)
    {
        if (!lobotomyEnabled || !isServer || isPossessed || hasTurrets)
            return false;
        return isUnarmedGroundFollower || isNonTurretAirWingman;
    }

    /// <summary>
    /// Decides whether a stationary, kinematic ground vehicle may skip its Burst suspension/raycast job
    /// on this FixedUpdate tick. Holding and immobile vehicles sleep 100% of ticks until resetStationary,
    /// damage, sling, or possession wakes them; idle mobile non-holding vehicles wake periodically via
    /// ShouldRunIdleMobileWakeWindow so followers/patrols react automatically if their leader or goal moves.
    /// </summary>
    public static bool ShouldSleepGroundVehicle(
        bool lobotomyEnabled,
        bool sleepEnabled,
        bool isServer,
        bool isPossessed,
        bool disabled,
        bool networkStationary,
        bool resetStationary,
        bool jobStationary,
        bool isKinematic,
        bool isSlung,
        float speed,
        bool isPeriodicWakeWindow = false)
    {
        if (!lobotomyEnabled || !sleepEnabled || !isServer || isPossessed || disabled)
            return false;
        if (!networkStationary || resetStationary || !jobStationary)
            return false;
        if (!isKinematic || isSlung || isPeriodicWakeWindow)
            return false;
        return float.IsFinite(speed) && MathF.Abs(speed) < SleepMaxSpeedMps;
    }

    /// <summary>
    /// For stationary mobile vehicles that are NOT holding position, opens one 12-tick wake window
    /// every 192 frames (~3.2 s at 60 Hz, staggered by unit hash) so GroundVehicleJobSettings.ShouldRunInputs
    /// (period 12) runs once to detect leader/destination changes while keeping 93.75% of ticks asleep.
    /// </summary>
    public static bool ShouldRunIdleMobileWakeWindow(int unitHash, int frameCount)
    {
        int bucket = ((unitHash & 0x7FFFFFFF) + (Math.Max(0, frameCount) / 12)) & 15;
        return bucket == 0;
    }

    /// <summary>
    /// 0 = Near (normal 0.15s sync), 1 = Mid Far-LOD (farLodMeters..max(8km, 2x)), 2 = Deep Far-LOD (>= max(8km, 2x)).
    /// </summary>
    public static int GetGroundFarLodTier(float minDistMeters, float farLodMeters)
    {
        if (!float.IsFinite(minDistMeters) || minDistMeters < 0f) return 0;
        float tier1 = MathF.Max(1000f, farLodMeters);
        if (minDistMeters < tier1) return 0;
        float tier2 = MathF.Max(FarLodTier2MinMeters, tier1 * 2f);
        return minDistMeters >= tier2 ? 2 : 1;
    }

    public static double ExtraNetIntervalSeconds(int lodTier) => lodTier switch
    {
        1 => FarLodTier1ExtraNetS,
        2 => FarLodTier2ExtraNetS,
        _ => 0.0,
    };

    /// <summary>
    /// Safe one-way AI aircraft physics policy:
    /// - Non-player AI aircraft spawn in simplePhysics and stay in simplePhysics outside enterComplexM.
    /// - Undamaged, intact AI aircraft within enterComplexM at stable G-force may promote simple -> complex.
    /// - Damaged/detached aircraft stay in simplePhysics (vanilla UnitPart.TakeDamage already breaks parts cleanly).
    /// - Already-complex aircraft NEVER revert complex -> simple (vanilla AeroPart.MergeWithParent destroys
    ///   FixedJoint and Rigidbody in the same loop, causing FixedJoint/NRE storms on multi-joint VTOLs & damaged airframes).
    /// </summary>
    public static bool EvaluateAirPhysicsMode(
        bool lobotomyEnabled,
        bool isPlayerOrLocal,
        bool isPossessed,
        bool currentlySimple,
        bool disabled,
        bool hasDetachedParts,
        float minDistToObserverM,
        float enterComplexM,
        float absGForce,
        float now,
        float lastToggleAt,
        out bool targetSimplePhysics)
    {
        targetSimplePhysics = currentlySimple;
        if (!lobotomyEnabled || isPlayerOrLocal || isPossessed)
        {
            targetSimplePhysics = false;
            return false;
        }

        // Never revert already-complex aircraft back to simplePhysics.
        if (!currentlySimple)
        {
            targetSimplePhysics = false;
            return false;
        }

        if (disabled || hasDetachedParts || !float.IsFinite(minDistToObserverM) || minDistToObserverM < 0f)
        {
            targetSimplePhysics = true;
            return false;
        }

        float enter = MathF.Max(0f, enterComplexM);
        if (enter <= 0f || minDistToObserverM > enter)
        {
            targetSimplePhysics = true;
            return false;
        }

        bool cooldownOk = lastToggleAt <= 0f || (now - lastToggleAt) >= AirPhysicsToggleCooldownS;
        bool gOk = float.IsFinite(absGForce) && absGForce <= AirPhysicsMaxGForce;
        if (gOk && cooldownOk)
        {
            targetSimplePhysics = false;
            return true;
        }

        targetSimplePhysics = true;
        return false;
    }
}
