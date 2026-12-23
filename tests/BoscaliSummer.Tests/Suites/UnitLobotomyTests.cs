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
            TestRunner.AssertEqual(2, solver.NearestReached(graph, 3), "as near to it as the roads lead");
            TestRunner.Assert(!solver.FindPath(graph, 3, 0, path), "nor the other way");
            TestRunner.AssertEqual(3, solver.NearestReached(graph, 0), "nothing but itself");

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

        TestRunner.Run("RoadGraphCsr islands answer what a failed search and NearestReached answer", () =>
        {
            var random = new Random(7);
            for (int round = 0; round < 200; round++)
            {
                int n = 2 + random.Next(40);
                var nodes = new (float x, float y, float z)[n];
                for (int i = 0; i < n; i++) nodes[i] = (random.Next(20) * 100f, random.Next(3) * 10f, random.Next(20) * 100f);
                var edges = new List<(int u, int v, float w)>();
                for (int i = random.Next(n); i > 0; i--)
                {
                    int u = random.Next(n), v = random.Next(n);
                    // Some roads are unusable both ways, as FindPath sees it.
                    float w = random.Next(10) == 0 ? float.NaN : 50f + random.Next(2000);
                    edges.Add((u, v, w));
                    edges.Add((v, u, w));
                }
                RoadGraphCsr graph = BuildGraph(nodes, edges.ToArray());
                TestRunner.Assert(graph.Island != null, "two-way roads make islands");
                var solver = new RoadPathfinderAStar();
                var path = new List<int>();
                for (int pair = 0; pair < 40; pair++)
                {
                    int s = random.Next(n), g = random.Next(n);
                    bool found = solver.FindPath(graph, s, g, path);
                    if (found != (graph.Island[s] == graph.Island[g]))
                        throw new InvalidOperationException("Island and search disagree: " + s + " -> " + g);
                    if (found) continue;
                    TestRunner.AssertEqual(solver.NearestReached(graph, g),
                        RoadPathfinderAStar.Nearest(graph, graph.IslandNodes[graph.Island[s]], g), "nearest node by road");
                }
            }
            var oneWay = BuildGraph(new (float, float, float)[] { (0f, 0f, 0f), (100f, 0f, 0f) }, new[] { (0, 1, 100f) });
            TestRunner.Assert(oneWay.Island == null, "a one-way road leaves the searches to say what is reachable");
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

        TestRunner.Run("UnitLobotomyPolicy Far-LOD tiers and net intervals", () =>
        {
            TestRunner.AssertEqual(0, UnitLobotomyPolicy.GetGroundFarLodTier(2000f, 3500f), "near tier");
            TestRunner.AssertEqual(1, UnitLobotomyPolicy.GetGroundFarLodTier(3500f, 3500f), "mid tier boundary");
            TestRunner.AssertEqual(1, UnitLobotomyPolicy.GetGroundFarLodTier(7999f, 3500f), "mid tier upper");
            TestRunner.AssertEqual(2, UnitLobotomyPolicy.GetGroundFarLodTier(8000f, 3500f), "deep tier boundary");

            TestRunner.AssertNear(0f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(0), 0.0001f, "tier 0 extra");
            TestRunner.AssertNear(0.35f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(1), 0.0001f, "tier 1 extra");
            TestRunner.AssertNear(0.75f, (float)UnitLobotomyPolicy.ExtraNetIntervalSeconds(2), 0.0001f, "tier 2 extra");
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
