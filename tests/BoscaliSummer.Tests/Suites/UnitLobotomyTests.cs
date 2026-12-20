using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;

namespace BoscaliSummer.Tests.Suites;

internal static class UnitLobotomyTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Unit Lobotomy Domain (A* RoadPathfinder, Sleep, Far-LOD, Air SimplePhysics)");

        TestRunner.Run("RoadPathfinderAStar matches reference Dijkstra on diamond, multi-path & cycle graphs", () =>
        {
            // 6-node graph with trap detour vs optimal multi-hop path + cycle:
            // 0(0,0) --120--> 1(100,0) --120--> 5(200,0)  (cost 240)
            // 0(0,0) --60---> 2(50,30) --60---> 3(100,40) --60---> 4(150,30) --60---> 5(200,0) (cost 240)
            // 2 --55--> 4 (shortcut making 0->2->4->5 cost 175!)
            // 3 --40--> 1 (cycle edge)
            var nodes = new (float x, float y, float z)[]
            {
                (0f, 0f, 0f),
                (100f, 0f, 0f),
                (50f, 0f, 30f),
                (100f, 0f, 40f),
                (150f, 0f, 30f),
                (200f, 0f, 0f),
            };
            var edges = new (int u, int v, float w)[]
            {
                (0, 1, 120f), (1, 5, 120f),
                (0, 2, 60f),  (2, 3, 60f), (3, 4, 60f), (4, 5, 60f),
                (2, 4, 105f), // 105 >= straight 100 -> admissible! Total 0->2->4->5 = 225 < 240
                (3, 1, 45f),  (1, 3, 45f),
            };
            RoadGraphCsr graph = BuildGraph(nodes, edges);
            TestRunner.Assert(graph.AdmissibleHeuristic, "Euclidean graph should be marked admissible");

            var solver = new RoadPathfinderAStar();
            var path = new List<int>(16);

            for (int s = 0; s < nodes.Length; s++)
            {
                for (int g = 0; g < nodes.Length; g++)
                {
                    bool found = solver.FindPath(graph, s, g, path);
                    float refDist = ReferenceDijkstra(graph, s, g);
                    bool expectedFound = float.IsFinite(refDist);
                    TestRunner.AssertEqual(expectedFound, found, $"reachability {s}->{g}");
                    if (found)
                    {
                        TestRunner.AssertEqual(s, path[0], $"start {s}->{g}");
                        TestRunner.AssertEqual(g, path[path.Count - 1], $"goal {s}->{g}");
                        float cost = ComputePathCost(graph, path);
                        TestRunner.AssertNear(refDist, cost, 0.001f, $"optimal cost {s}->{g}");
                    }
                }
            }
        });

        TestRunner.Run("RoadPathfinderAStar falls back to exact Dijkstra on non-Euclidean shortcut edges", () =>
        {
            var nodes = new (float x, float y, float z)[]
            {
                (0f, 0f, 0f),
                (50f, 0f, 50f),
                (100f, 0f, 0f),
            };
            // Edge 0->1->2 has total length 20 < straight 100 (non-admissible Euclidean heuristic!)
            var edges = new (int u, int v, float w)[]
            {
                (0, 2, 100f),
                (0, 1, 10f),
                (1, 2, 10f),
            };
            RoadGraphCsr graph = BuildGraph(nodes, edges);
            TestRunner.Assert(!graph.AdmissibleHeuristic, "Shortcut graph must disable Euclidean heuristic");

            var solver = new RoadPathfinderAStar();
            var path = new List<int>(8);
            bool found = solver.FindPath(graph, 0, 2, path);
            TestRunner.Assert(found, "path found");
            TestRunner.AssertEqual(3, path.Count, "takes 0->1->2 shortcut");
            TestRunner.AssertNear(20f, ComputePathCost(graph, path), 0.001f, "shortcut cost");
        });

        TestRunner.Run("RoadPathfinderAStar handles disconnected nodes, single-node & generation rollover with zero allocs", () =>
        {
            var nodes = new (float x, float y, float z)[]
            {
                (0f, 0f, 0f),
                (100f, 0f, 0f),
                (200f, 0f, 0f),
                (1000f, 0f, 1000f), // isolated
            };
            var edges = new (int u, int v, float w)[]
            {
                (0, 1, 105f), (1, 2, 105f), (1, 0, 105f), (2, 1, 105f),
            };
            RoadGraphCsr graph = BuildGraph(nodes, edges);
            var solver = new RoadPathfinderAStar();
            var path = new List<int>(16);

            // Warmup allocates internal scratch once
            TestRunner.Assert(solver.FindPath(graph, 0, 2, path), "warmup");
            TestRunner.Assert(!solver.FindPath(graph, 0, 3, path), "disconnected returns false");
            TestRunner.AssertEqual(0, path.Count, "disconnected clears path");

            // Force generation rollover across int.MaxValue
            solver.SetGenerationForTest(int.MaxValue);
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                bool ok = solver.FindPath(graph, 0, 2, path);
                if (!ok || path.Count != 3 || path[2] != 2)
                    throw new InvalidOperationException("Path failed across generation rollover.");
            }
            long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            TestRunner.AssertEqual(0L, deltaBytes, "zero allocations across 64 repeated A* queries + rollover");
        });

        TestRunner.Run("UnitLobotomyPolicy.ShouldSleepGroundVehicle enforces every safety guard & periodic wake", () =>
        {
            bool happy = UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                lobotomyEnabled: true, sleepEnabled: true, isServer: true, isPossessed: false,
                disabled: false, networkStationary: true, resetStationary: false,
                jobStationary: true, isKinematic: true, isSlung: false, speed: 0.05f);
            TestRunner.Assert(happy, "all guards satisfied should sleep (including non-War garrisons/SAMs)");

            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, isPossessed: true, false, true, false, true, true, false, 0f),
                "possessed unit must never sleep");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, false, true, true, isSlung: true, 0f),
                "slung unit must never sleep");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, resetStationary: true, true, true, false, 0f),
                "resetStationary must wake");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, false, jobStationary: false, true, false, 0f),
                "non-stationary job field must wake");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, false, true, isKinematic: false, false, 0f),
                "dynamic RB must not sleep");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, false, true, true, false, speed: 0.5f),
                "moving vehicle must not sleep");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, isServer: false, false, false, true, false, true, true, false, 0f),
                "client must never run server sleep");
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSleepGroundVehicle(
                true, true, true, false, false, true, false, true, true, false, 0f, isPeriodicWakeWindow: true),
                "periodic wake window must wake idle mobile unit");

            int wakeWindows = 0;
            for (int w = 0; w < 16; w++)
                if (UnitLobotomyPolicy.ShouldRunIdleMobileWakeWindow(54321, w * 12))
                    wakeWindows++;
            TestRunner.AssertEqual(1, wakeWindows, "exactly 1 of 16 12-tick windows wakes idle mobile vehicle");
        });

        TestRunner.Run("UnitLobotomyPolicy Far-LOD tiers, net intervals and 1-in-4 pathfinder stagger", () =>
        {
            TestRunner.AssertEqual(0, UnitLobotomyPolicy.GetGroundFarLodTier(2000f, 3500f), "near tier");
            TestRunner.AssertEqual(1, UnitLobotomyPolicy.GetGroundFarLodTier(3500f, 3500f), "mid tier boundary");
            TestRunner.AssertEqual(1, UnitLobotomyPolicy.GetGroundFarLodTier(7999f, 3500f), "mid tier upper");
            TestRunner.AssertEqual(2, UnitLobotomyPolicy.GetGroundFarLodTier(8000f, 3500f), "deep tier boundary");

            TestRunner.AssertNear(0f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(0), 0.0001f, "tier 0 extra");
            TestRunner.AssertNear(0.35f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(1), 0.0001f, "tier 1 extra");
            TestRunner.AssertNear(0.75f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(2), 0.0001f, "tier 2 extra");

            int active = 0;
            for (int tick = 0; tick < 4; tick++)
                if (UnitLobotomyPolicy.ShouldRunFarPathfinderTick(12345, tick * 12))
                    active++;
            TestRunner.AssertEqual(1, active, "exactly 1 of 4 5Hz ticks runs for Far-LOD follower");
        });

        TestRunner.Run("UnitLobotomyPolicy.EvaluateAirPhysicsMode one-way simple->complex safety & no complex->simple revert", () =>
        {
            // Far AI stays simple
            bool tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 5000f, enterComplexM: 2000f, absGForce: 1f,
                now: 20f, lastToggleAt: 0f, out bool targetSimple);
            TestRunner.Assert(!tx && targetSimple, "5km AI stays simple");

            // Inside 2km undamaged enters complex
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 1800f, enterComplexM: 2000f, absGForce: 1f,
                now: 20f, lastToggleAt: 0f, out targetSimple);
            TestRunner.Assert(tx && !targetSimple, "1.8km intact AI enters complex");

            // Detached-part or disabled AI NEVER promotes simple -> complex (vanilla breaks parts cleanly in simplePhysics)
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: true,
                minDistToObserverM: 500f, enterComplexM: 2000f, absGForce: 1f,
                now: 20f, lastToggleAt: 0f, out targetSimple);
            TestRunner.Assert(!tx && targetSimple, "detached-part AI stays simple");

            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: true, hasDetachedParts: false,
                minDistToObserverM: 500f, enterComplexM: 2000f, absGForce: 1f,
                now: 20f, lastToggleAt: 0f, out targetSimple);
            TestRunner.Assert(!tx && targetSimple, "disabled AI stays simple");

            // Already-complex aircraft NEVER reverts complex -> simple even far away (prevents FixedJoint/AeroPart NRE storm)
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: false, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 25000f, enterComplexM: 2000f, absGForce: 1f,
                now: 40f, lastToggleAt: 20f, out targetSimple);
            TestRunner.Assert(!tx && !targetSimple, "already-complex AI never reverts to simple");

            // Blocked during 2s cooldown or high G
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 1200f, enterComplexM: 2000f, absGForce: 1f,
                now: 21f, lastToggleAt: 20f, out targetSimple);
            TestRunner.Assert(!tx && targetSimple, "cooldown prevents flap");

            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 1200f, enterComplexM: 2000f, absGForce: 4.5f,
                now: 30f, lastToggleAt: 20f, out targetSimple);
            TestRunner.Assert(!tx && targetSimple, "high G defers promotion");

            // enterM == 0 keeps AI permanently in simplePhysics
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, false, currentlySimple: true, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 100f, enterComplexM: 0f, absGForce: 1f,
                now: 30f, lastToggleAt: 0f, out targetSimple);
            TestRunner.Assert(!tx && targetSimple, "enterComplexM=0 keeps AI simple");

            // Possessed aircraft bypasses lobotomy
            tx = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                true, false, isPossessed: true, currentlySimple: false, disabled: false, hasDetachedParts: false,
                minDistToObserverM: 12000f, enterComplexM: 2000f, absGForce: 1f,
                now: 30f, lastToggleAt: 0f, out targetSimple);
            TestRunner.Assert(!tx && !targetSimple, "possessed aircraft stays complex");
        });

        TestRunner.Run("UnitLobotomyPolicy.ShouldSuppressVisualCheck never blinds turret-armed ground or air units", () =>
        {
            // Armed MBT/IFV/APC/UGV follower: hasTurrets == true -> MUST NEVER suppress VisualCheck!
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                lobotomyEnabled: true, isServer: true, isPossessed: false,
                hasTurrets: true, isUnarmedGroundFollower: true, isNonTurretAirWingman: false),
                "turret-armed ground follower must keep VisualCheck");

            // Armed gunship/bomber/helo with EOTS turret: hasTurrets == true -> MUST NEVER suppress VisualCheck!
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                lobotomyEnabled: true, isServer: true, isPossessed: false,
                hasTurrets: true, isUnarmedGroundFollower: false, isNonTurretAirWingman: true),
                "turret-armed aircraft must keep VisualCheck");

            // Unarmed support ground follower (ammo/repair truck): safe to skip VisualCheck
            TestRunner.Assert(UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                lobotomyEnabled: true, isServer: true, isPossessed: false,
                hasTurrets: false, isUnarmedGroundFollower: true, isNonTurretAirWingman: false),
                "unarmed support ground follower may skip VisualCheck");

            // Non-turret fixed-wing wingman in LobotomizedFollow: safe to skip VisualCheck
            TestRunner.Assert(UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                lobotomyEnabled: true, isServer: true, isPossessed: false,
                hasTurrets: false, isUnarmedGroundFollower: false, isNonTurretAirWingman: true),
                "non-turret fixed-wing follower may skip VisualCheck");

            // Possessed unit never suppressed even if unarmed
            TestRunner.Assert(!UnitLobotomyPolicy.ShouldSuppressVisualCheck(
                lobotomyEnabled: true, isServer: true, isPossessed: true,
                hasTurrets: false, isUnarmedGroundFollower: true, isNonTurretAirWingman: false),
                "possessed unit must never suppress VisualCheck");
        });

        TestRunner.Run("UnitLobotomyPolicy bridge centerline trail preserves staggered spacing without pileup", () =>
        {
            float leadFollower = UnitLobotomyPolicy.ComputeBridgeCenterlineTrailMeters(22f);
            float midFollower = UnitLobotomyPolicy.ComputeBridgeCenterlineTrailMeters(100f);
            float rearFollower = UnitLobotomyPolicy.ComputeBridgeCenterlineTrailMeters(240f);
            TestRunner.Assert(leadFollower >= UnitLobotomyPolicy.BridgeMinTrailMeters, "never closer than 18m");
            TestRunner.Assert(midFollower > leadFollower + 40f, "mid follower preserves spacing behind front follower");
            TestRunner.Assert(rearFollower > midFollower + 100f, "rear follower preserves spacing instead of piling onto 18m");
            TestRunner.AssertNear(UnitLobotomyPolicy.BridgeMinTrailMeters,
                UnitLobotomyPolicy.ComputeBridgeCenterlineTrailMeters(float.NaN), 0.001f, "NaN falls back safely");
        });

        TestRunner.Run("UnitLobotomyPolicy fixed-wing slot extrapolation, stall floor & throttle range", () =>
        {
            // Extrapolate 0.5 s at 200 m/s (+Z) -> curZ = 100, lead 2.0 s -> aimZ = 500
            UnitLobotomyPolicy.ComputeFixedWingSlotGuidance(
                slotX: 0f, slotY: 1500f, slotZ: 0f,
                velX: 0f, velY: 0f, velZ: 200f,
                dtSinceSlotUpdate: 0.5f,
                acX: 0f, acY: 1500f, acZ: 100f,
                fwdX: 0f, fwdY: 0f, fwdZ: 1f,
                acSpeed: 200f, cornerSpeed: 220f, landingSpeed: 90f,
                out float aimX, out float aimY, out float aimZ, out float throttle);
            TestRunner.AssertNear(0f, aimX, 0.01f, "aimX aligned");
            TestRunner.AssertNear(1500f, aimY, 0.01f, "aimY aligned");
            TestRunner.AssertNear(500f, aimZ, 0.01f, "aimZ extrapolates 0.5s + 2.0s lead");
            TestRunner.Assert(throttle >= 0.70f && throttle <= 0.80f, "steady cruise throttle on slot");

            // Overshooting far ahead of slot allows low throttle down to 0.05 to bleed speed cleanly
            UnitLobotomyPolicy.ComputeFixedWingSlotGuidance(
                slotX: 0f, slotY: 1500f, slotZ: 0f,
                velX: 0f, velY: 0f, velZ: 180f,
                dtSinceSlotUpdate: 0f,
                acX: 0f, acY: 1500f, acZ: 400f,
                fwdX: 0f, fwdY: 0f, fwdZ: 1f,
                acSpeed: 260f, cornerSpeed: 200f, landingSpeed: 80f,
                out _, out _, out _, out float decelThrottle);
            TestRunner.Assert(decelThrottle < 0.25f && decelThrottle >= UnitLobotomyPolicy.AirFixedWingMinThrottle,
                "overshoot cuts throttle smoothly down toward 0.05");

            // Slow near stall speed commands high throttle even when slightly ahead of slot (stall floor >= landing*1.35)
            UnitLobotomyPolicy.ComputeFixedWingSlotGuidance(
                slotX: 0f, slotY: 1500f, slotZ: 0f,
                velX: 0f, velY: 0f, velZ: 90f,
                dtSinceSlotUpdate: 0f,
                acX: 0f, acY: 1500f, acZ: 300f,
                fwdX: 0f, fwdY: 0f, fwdZ: 1f,
                acSpeed: 95f, cornerSpeed: 180f, landingSpeed: 90f, // stall floor = 121.5 m/s!
                out _, out _, out _, out float stallRecoveryThrottle);
            TestRunner.Assert(stallRecoveryThrottle > 0.90f, "stall floor forces throttle recovery above 1.35x landingSpeed");
        });

        TestRunner.Run("UnitLobotomyPolicy tiltwing/VTOL aim lead stays >= 400m ahead to prevent altitudeHold collapse", () =>
        {
            // Tiltwing hovering right at/past slot -> must still aim >= 400 m horizontally ahead!
            UnitLobotomyPolicy.ComputeRotarySlotAimPoint(
                isTiltwingOrVtol: true,
                slotX: 100f, slotY: 180f, slotZ: 100f,
                velX: 0f, velY: 0f, velZ: 5f,
                dtSinceSlotUpdate: 0.25f,
                acX: 100f, acZ: 120f,
                fwdX: 0f, fwdZ: 1f,
                out float aimX, out float aimY, out float aimZ);
            float dx = aimX - 100f;
            float dz = aimZ - 120f;
            float horizDist = MathF.Sqrt(dx * dx + dz * dz);
            TestRunner.Assert(horizDist >= UnitLobotomyPolicy.AirTiltwingMinLeadMeters - 0.5f,
                "tiltwing horizontal aim lead must stay >= 400m so AutopilotTiltwing.altitudeHold never collapses");
            TestRunner.AssertNear(180f, aimY, 0.01f, "tiltwing altitude preserved");

            // Pure helo at hover holds exact extrapolated slot without overshooting 400m
            UnitLobotomyPolicy.ComputeRotarySlotAimPoint(
                isTiltwingOrVtol: false,
                slotX: 100f, slotY: 120f, slotZ: 100f,
                velX: 0f, velY: 0f, velZ: 0f,
                dtSinceSlotUpdate: 0.25f,
                acX: 100f, acZ: 100f,
                fwdX: 0f, fwdZ: 1f,
                out float hAimX, out _, out float hAimZ);
            TestRunner.AssertNear(100f, hAimX, 0.01f, "hovering helo holds slot X");
            TestRunner.AssertNear(100f, hAimZ, 0.01f, "hovering helo holds slot Z");
        });

        TestRunner.EndSuite();
    }

    private static RoadGraphCsr BuildGraph((float x, float y, float z)[] nodes, (int u, int v, float w)[] edges)
    {
        int n = nodes.Length;
        float[] xs = new float[n];
        float[] ys = new float[n];
        float[] zs = new float[n];
        for (int i = 0; i < n; i++)
        {
            xs[i] = nodes[i].x;
            ys[i] = nodes[i].y;
            zs[i] = nodes[i].z;
        }

        int[] counts = new int[n];
        for (int i = 0; i < edges.Length; i++)
            counts[edges[i].u]++;

        int[] offsets = new int[n + 1];
        for (int i = 0; i < n; i++)
            offsets[i + 1] = offsets[i] + counts[i];

        int[] to = new int[edges.Length];
        float[] len = new float[edges.Length];
        int[] cursor = new int[n];
        for (int i = 0; i < n; i++) cursor[i] = offsets[i];
        for (int i = 0; i < edges.Length; i++)
        {
            int idx = cursor[edges[i].u]++;
            to[idx] = edges[i].v;
            len[idx] = edges[i].w;
        }

        bool admissible = RoadGraphCsr.ComputeAdmissible(n, xs, ys, zs, offsets, to, len);
        return new RoadGraphCsr(n, xs, ys, zs, offsets, to, len, admissible);
    }

    private static float ReferenceDijkstra(RoadGraphCsr graph, int start, int goal)
    {
        int n = graph.NodeCount;
        float[] dist = new float[n];
        bool[] visited = new bool[n];
        for (int i = 0; i < n; i++) dist[i] = float.PositiveInfinity;
        dist[start] = 0f;

        for (int step = 0; step < n; step++)
        {
            int u = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (!visited[i] && dist[i] < best)
                {
                    best = dist[i];
                    u = i;
                }
            }
            if (u < 0 || u == goal) break;
            visited[u] = true;
            for (int e = graph.EdgeOffset[u]; e < graph.EdgeOffset[u + 1]; e++)
            {
                int v = graph.EdgeTo[e];
                float alt = dist[u] + graph.EdgeLength[e];
                if (alt < dist[v]) dist[v] = alt;
            }
        }
        return dist[goal];
    }

    private static float ComputePathCost(RoadGraphCsr graph, List<int> path)
    {
        float sum = 0f;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            int u = path[i];
            int v = path[i + 1];
            float best = float.PositiveInfinity;
            for (int e = graph.EdgeOffset[u]; e < graph.EdgeOffset[u + 1]; e++)
                if (graph.EdgeTo[e] == v && graph.EdgeLength[e] < best)
                    best = graph.EdgeLength[e];
            if (!float.IsFinite(best))
                throw new InvalidOperationException($"Missing edge {u}->{v} in returned path.");
            sum += best;
        }
        return sum;
    }
}
