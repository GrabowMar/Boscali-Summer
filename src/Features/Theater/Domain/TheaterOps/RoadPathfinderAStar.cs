using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Theater.Domain.TheaterOps;

/// <summary>
/// Immutable flat Compressed Sparse Row (CSR) road graph snapshot built once per RoadNetwork.
/// Pure C# (no Unity/Mirage types) so offline unit tests execute directly against shipping logic.
/// </summary>
internal sealed class RoadGraphCsr
{
    public readonly int NodeCount;
    public readonly int EdgeCount;
    public readonly float[] X;
    public readonly float[] Y;
    public readonly float[] Z;
    public readonly int[] EdgeOffset;
    public readonly int[] EdgeTo;
    public readonly float[] EdgeLength;
    public readonly bool AdmissibleHeuristic;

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
        NodeCount = Math.Max(0, nodeCount);
        X = x ?? Array.Empty<float>();
        Y = y ?? Array.Empty<float>();
        Z = z ?? Array.Empty<float>();
        EdgeOffset = edgeOffset ?? Array.Empty<int>();
        EdgeTo = edgeTo ?? Array.Empty<int>();
        EdgeLength = edgeLength ?? Array.Empty<float>();
        EdgeCount = EdgeTo.Length;
        AdmissibleHeuristic = admissibleHeuristic;
    }

    public static bool ComputeAdmissible(
        int nodeCount,
        float[] x,
        float[] y,
        float[] z,
        int[] edgeOffset,
        int[] edgeTo,
        float[] edgeLength)
    {
        if (nodeCount <= 0 || edgeOffset == null || edgeOffset.Length < nodeCount + 1)
            return false;

        for (int u = 0; u < nodeCount; u++)
        {
            int start = edgeOffset[u];
            int end = edgeOffset[u + 1];
            float ux = x[u];
            float uy = y[u];
            float uz = z[u];
            for (int e = start; e < end; e++)
            {
                int v = edgeTo[e];
                if (v < 0 || v >= nodeCount) continue;
                float len = edgeLength[e];
                if (!float.IsFinite(len) || len < 0f) return false;
                float dx = x[v] - ux;
                float dy = y[v] - uy;
                float dz = z[v] - uz;
                float straightSq = dx * dx + dy * dy + dz * dz;
                // Allow tiny floating-point tolerance (0.5%) so valid straight roads use A*
                if (len * len * 1.01f + 0.01f < straightSq)
                    return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Zero-allocation indexed binary-heap A* solver with generation-stamped scratch arrays.
/// Replaces vanilla RoadPathfinder.TryPathfind's O(V^2 log V) sort-inside-while Dijkstra loop.
/// Falls back seamlessly to exact binary-heap Dijkstra when a graph has non-Euclidean shortcut edges.
/// </summary>
internal sealed class RoadPathfinderAStar
{
    private int capacity;
    private int generation;
    private int[] seenGen = Array.Empty<int>();
    private int[] closedGen = Array.Empty<int>();
    private float[] gScore = Array.Empty<float>();
    private int[] parent = Array.Empty<int>();
    private int[] heapPos = Array.Empty<int>();
    private int[] heapNode = Array.Empty<int>();
    private float[] heapF = Array.Empty<float>();
    private int heapCount;

    public int Capacity => capacity;
    public int Generation => generation;

    public void EnsureCapacity(int nodeCount)
    {
        if (nodeCount <= capacity) return;
        int next = capacity > 0 ? capacity : 64;
        while (next < nodeCount) next *= 2;
        capacity = next;
        seenGen = new int[capacity];
        closedGen = new int[capacity];
        gScore = new float[capacity];
        parent = new int[capacity];
        heapPos = new int[capacity];
        heapNode = new int[capacity];
        heapF = new float[capacity];
        generation = 0;
    }

    /// <summary>
    /// For testing generation rollover without running 2 billion queries.
    /// </summary>
    internal void SetGenerationForTest(int value) => generation = value;

    public bool FindPath(RoadGraphCsr graph, int startIdx, int goalIdx, List<int> pathIndices)
    {
        if (pathIndices == null) return false;
        pathIndices.Clear();
        if (graph == null || graph.NodeCount <= 0) return false;
        if ((uint)startIdx >= (uint)graph.NodeCount || (uint)goalIdx >= (uint)graph.NodeCount)
            return false;

        if (startIdx == goalIdx)
        {
            pathIndices.Add(startIdx);
            return true;
        }

        EnsureCapacity(graph.NodeCount);
        if (generation == int.MaxValue)
        {
            Array.Clear(seenGen, 0, capacity);
            Array.Clear(closedGen, 0, capacity);
            generation = 0;
        }
        int gen = ++generation;
        heapCount = 0;

        float[] gx = graph.X;
        float[] gy = graph.Y;
        float[] gz = graph.Z;
        int[] offsets = graph.EdgeOffset;
        int[] edgesTo = graph.EdgeTo;
        float[] edgeLens = graph.EdgeLength;
        bool useHeuristic = graph.AdmissibleHeuristic;
        float goalX = gx[goalIdx];
        float goalY = gy[goalIdx];
        float goalZ = gz[goalIdx];

        seenGen[startIdx] = gen;
        gScore[startIdx] = 0f;
        parent[startIdx] = -1;
        heapPos[startIdx] = -1;
        float startH = useHeuristic ? Heuristic(gx[startIdx], gy[startIdx], gz[startIdx], goalX, goalY, goalZ) : 0f;
        HeapPush(startIdx, startH);

        bool found = false;
        while (heapCount > 0)
        {
            int current = HeapPopMin();
            if (current == goalIdx)
            {
                found = true;
                break;
            }

            closedGen[current] = gen;
            float currentG = gScore[current];
            int eStart = offsets[current];
            int eEnd = offsets[current + 1];

            for (int e = eStart; e < eEnd; e++)
            {
                int neighbor = edgesTo[e];
                if ((uint)neighbor >= (uint)graph.NodeCount) continue;
                if (closedGen[neighbor] == gen) continue;

                float edgeLen = edgeLens[e];
                if (edgeLen < 0f || !float.IsFinite(edgeLen)) continue;
                float tentativeG = currentG + edgeLen;

                if (seenGen[neighbor] != gen)
                {
                    seenGen[neighbor] = gen;
                    gScore[neighbor] = tentativeG;
                    parent[neighbor] = current;
                    heapPos[neighbor] = -1;
                    float h = useHeuristic
                        ? Heuristic(gx[neighbor], gy[neighbor], gz[neighbor], goalX, goalY, goalZ)
                        : 0f;
                    HeapPush(neighbor, tentativeG + h);
                }
                else if (tentativeG < gScore[neighbor])
                {
                    gScore[neighbor] = tentativeG;
                    parent[neighbor] = current;
                    float h = useHeuristic
                        ? Heuristic(gx[neighbor], gy[neighbor], gz[neighbor], goalX, goalY, goalZ)
                        : 0f;
                    int pos = heapPos[neighbor];
                    if (pos >= 0)
                        HeapDecreaseKey(pos, tentativeG + h);
                    else
                        HeapPush(neighbor, tentativeG + h);
                }
            }
        }

        if (!found) return false;

        int walk = goalIdx;
        int guard = graph.NodeCount + 1;
        while (walk >= 0 && guard-- > 0)
        {
            pathIndices.Add(walk);
            walk = parent[walk];
        }
        if (walk >= 0)
        {
            pathIndices.Clear();
            return false;
        }
        pathIndices.Reverse();
        return true;
    }

    private static float Heuristic(float x, float y, float z, float gx, float gy, float gz)
    {
        float dx = gx - x;
        float dy = gy - y;
        float dz = gz - z;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private void HeapPush(int node, float f)
    {
        int i = heapCount++;
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
        SiftUp(i);
    }

    private void HeapDecreaseKey(int index, float newF)
    {
        heapF[index] = newF;
        SiftUp(index);
    }

    private int HeapPopMin()
    {
        int topNode = heapNode[0];
        heapPos[topNode] = -1;
        heapCount--;
        if (heapCount > 0)
        {
            int lastNode = heapNode[heapCount];
            float lastF = heapF[heapCount];
            heapNode[0] = lastNode;
            heapF[0] = lastF;
            heapPos[lastNode] = 0;
            SiftDown(0);
        }
        return topNode;
    }

    private void SiftUp(int i)
    {
        int node = heapNode[i];
        float f = heapF[i];
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (heapF[p] <= f) break;
            int pNode = heapNode[p];
            heapNode[i] = pNode;
            heapF[i] = heapF[p];
            heapPos[pNode] = i;
            i = p;
        }
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
    }

    private void SiftDown(int i)
    {
        int node = heapNode[i];
        float f = heapF[i];
        int half = heapCount >> 1;
        while (i < half)
        {
            int left = (i << 1) + 1;
            int right = left + 1;
            int smallest = left;
            float smallestF = heapF[left];
            if (right < heapCount && heapF[right] < smallestF)
            {
                smallest = right;
                smallestF = heapF[right];
            }
            if (f <= smallestF) break;
            int sNode = heapNode[smallest];
            heapNode[i] = sNode;
            heapF[i] = smallestF;
            heapPos[sNode] = i;
            i = smallest;
        }
        heapNode[i] = node;
        heapF[i] = f;
        heapPos[node] = i;
    }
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
    public const float AirSlotMaxExtrapolationS = 0.75f;
    public const float AirFixedWingLeadSeconds = 2.0f;
    public const float AirFixedWingMinThrottle = 0.05f;
    public const float AirFixedWingStallFloorMult = 1.35f;
    public const float AirTiltwingMinLeadMeters = 400f;
    public const float BridgeMinTrailMeters = 18f;
    public const float BridgeMaxTrailMeters = 260f;
    public const float BridgeStepLookaheadMeters = 12f;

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
    /// Computes per-follower longitudinal trail distance behind a bridge-crossing group leader so
    /// followers align onto the bridge centerline without piling 15 vehicles onto a single 18 m point.
    /// </summary>
    public static float ComputeBridgeCenterlineTrailMeters(
        float currentBehindMeters,
        float minTrailMeters = BridgeMinTrailMeters,
        float maxTrailMeters = BridgeMaxTrailMeters,
        float lookaheadMeters = BridgeStepLookaheadMeters)
    {
        if (!float.IsFinite(currentBehindMeters))
            return minTrailMeters;
        float clamped = Math.Clamp(currentBehindMeters, minTrailMeters, maxTrailMeters);
        return MathF.Max(minTrailMeters, clamped - MathF.Max(0f, lookaheadMeters));
    }

    /// <summary>
    /// Fixed-wing formation follower guidance: extrapolates 2 Hz slot velocity up to 0.75 s, aims
    /// 2.0 s ahead of the extrapolated slot to prevent AutopilotPlane's >60 deg pitch-up wobble,
    /// enforces stall-safe minimum speed (Max(corner*0.55, landing*1.35)), and allows low throttle (0.05)
    /// to bleed overshoot cleanly.
    /// </summary>
    public static void ComputeFixedWingSlotGuidance(
        float slotX, float slotY, float slotZ,
        float velX, float velY, float velZ,
        float dtSinceSlotUpdate,
        float acX, float acY, float acZ,
        float fwdX, float fwdY, float fwdZ,
        float acSpeed,
        float cornerSpeed,
        float landingSpeed,
        out float aimX, out float aimY, out float aimZ,
        out float throttle)
    {
        float dt = float.IsFinite(dtSinceSlotUpdate)
            ? Math.Clamp(dtSinceSlotUpdate, 0f, AirSlotMaxExtrapolationS)
            : 0f;

        float curX = slotX + velX * dt;
        float curY = slotY + velY * dt;
        float curZ = slotZ + velZ * dt;

        float velSq = velX * velX + velY * velY + velZ * velZ;
        float leaderSpd = velSq > 0.0001f ? MathF.Sqrt(velSq) : 0f;

        float leadVx = velX;
        float leadVy = velY;
        float leadVz = velZ;
        if (velSq <= 400f)
        {
            float fallbackSpd = MathF.Max(acSpeed, 120f);
            leadVx = fwdX * fallbackSpd;
            leadVy = fwdY * fallbackSpd;
            leadVz = fwdZ * fallbackSpd;
        }

        aimX = curX + leadVx * AirFixedWingLeadSeconds;
        aimY = curY + leadVy * AirFixedWingLeadSeconds;
        aimZ = curZ + leadVz * AirFixedWingLeadSeconds;

        float safeCorner = cornerSpeed > 40f ? cornerSpeed : 180f;
        float safeLanding = landingSpeed > 20f ? landingSpeed : 65f;
        float minSafeSpd = MathF.Max(safeCorner * 0.55f, safeLanding * AirFixedWingStallFloorMult);
        float maxSafeSpd = MathF.Max(minSafeSpd + 30f, safeCorner * 1.45f);
        float baseSpd = leaderSpd > 40f ? leaderSpd : safeCorner * 0.85f;

        float toX = curX - acX;
        float toY = curY - acY;
        float toZ = curZ - acZ;
        float ahead = toX * fwdX + toY * fwdY + toZ * fwdZ;
        float wantSpd = Math.Clamp(baseSpd + Math.Clamp(ahead * 0.15f, -45f, 65f), minSafeSpd, maxSafeSpd);
        float spdErr = wantSpd - acSpeed;
        throttle = Math.Clamp(0.75f + spdErr * 0.012f, AirFixedWingMinThrottle, 1f);
    }

    /// <summary>
    /// Rotary / Tiltwing formation aim point: extrapolates slot velocity and ensures tiltwing/VTOL
    /// aircraft always aim at least 400 m horizontally ahead so AutopilotTiltwing.AutoAim's
    /// distance-based altitudeHold scaling (Clamp01(dist*0.005 + speed*0.01 - 1)) never collapses to 0.
    /// </summary>
    public static void ComputeRotarySlotAimPoint(
        bool isTiltwingOrVtol,
        float slotX, float slotY, float slotZ,
        float velX, float velY, float velZ,
        float dtSinceSlotUpdate,
        float acX, float acZ,
        float fwdX, float fwdZ,
        out float aimX, out float aimY, out float aimZ)
    {
        float dt = float.IsFinite(dtSinceSlotUpdate)
            ? Math.Clamp(dtSinceSlotUpdate, 0f, AirSlotMaxExtrapolationS)
            : 0f;

        float curX = slotX + velX * dt;
        float curY = slotY + velY * dt;
        float curZ = slotZ + velZ * dt;

        float horizVelSq = velX * velX + velZ * velZ;
        if (isTiltwingOrVtol)
        {
            float dirX;
            float dirZ;
            if (horizVelSq > 25f)
            {
                float inv = 1f / MathF.Sqrt(horizVelSq);
                dirX = velX * inv;
                dirZ = velZ * inv;
            }
            else
            {
                float fwdSq = fwdX * fwdX + fwdZ * fwdZ;
                if (fwdSq > 0.0001f)
                {
                    float inv = 1f / MathF.Sqrt(fwdSq);
                    dirX = fwdX * inv;
                    dirZ = fwdZ * inv;
                }
                else
                {
                    dirX = 0f;
                    dirZ = 1f;
                }
            }

            float leadDist = MathF.Max(AirTiltwingMinLeadMeters, MathF.Sqrt(horizVelSq) * 2.0f);
            float candX = curX + dirX * leadDist;
            float candZ = curZ + dirZ * leadDist;

            // Guarantee horizontal distance from aircraft >= 400 m even when overtaking the slot.
            float dx = candX - acX;
            float dz = candZ - acZ;
            float distSq = dx * dx + dz * dz;
            if (distSq < AirTiltwingMinLeadMeters * AirTiltwingMinLeadMeters)
            {
                candX = acX + dirX * AirTiltwingMinLeadMeters;
                candZ = acZ + dirZ * AirTiltwingMinLeadMeters;
            }

            aimX = candX;
            aimY = curY;
            aimZ = candZ;
            return;
        }

        // Pure helicopter: add gentle 1.25 s velocity lead while cruising; hold slot tightly near hover.
        float heloLead = horizVelSq > 225f ? 1.25f : 0f;
        aimX = curX + velX * heloLead;
        aimY = curY;
        aimZ = curZ + velZ * heloLead;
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
    /// Drops vanilla 5 Hz (every 12 FixedUpdates) ground pathfinder updates to 1.25 Hz for Far-LOD followers.
    /// </summary>
    public static bool ShouldRunFarPathfinderTick(int unitHash, int frameCount)
    {
        int bucket = ((unitHash & 0x7FFFFFFF) + (Math.Max(0, frameCount) / 12)) & 3;
        return bucket == 0;
    }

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
