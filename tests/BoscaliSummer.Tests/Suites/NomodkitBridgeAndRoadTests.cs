using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Tests.Suites;

internal static class NomodkitBridgeAndRoadTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("88. Nomodkit BSA Fast Paths (BsaIndex Pooling/WithPrefix) & Core Road CSR A*");

        TestRunner.Run("BsaIndex(keepStreamsOpen: true) mounts shipped assets/*.bsa, matches WithPrefix binary search, and reopens cleanly after Dispose", () =>
        {
            TestRepo.NeedAssetPacks();
            var warnings = new List<string>();
            using var index = new BsaIndex(keepStreamsOpen: true);
            index.Mount(TestRepo.Path("assets"), warnings.Add);

            TestRunner.Assert(index.Containers >= 40, $"expected >= 40 mounted .bsa packs, got {index.Containers}");
            TestRunner.AssertEqual(0, warnings.Count, "zero corrupt/duplicate warnings mounting shipped assets/*.bsa");

            // Core logical BSA contracts required by ContentPack, AvBundle/AvStyleHost, and Wing AI
            TestRunner.Assert(index.TryGet("BoscaliSummer.Content.bundle", out BsaIndex.Entry contentBundle), "BoscaliSummer.Content.bundle present");
            TestRunner.AssertEqual(BsaIndex.KindBundle, contentBundle.Kind, "Content.bundle carries KindBundle=1");
            TestRunner.Assert(contentBundle.Length > 1024, "Content.bundle non-empty");

            TestRunner.Assert(index.TryGet("WingCommand.formations.json", out _), "WingCommand.formations.json present");
            TestRunner.Assert(index.TryGet("WingCommand.airframes.json", out _), "WingCommand.airframes.json present");

            ReadOnlySpan<string> sorted = index.SortedNames;
            TestRunner.Assert(sorted.Length >= 100, $"expected >= 100 logical assets, found {sorted.Length}");
            for (int i = 1; i < sorted.Length; i++)
                TestRunner.Assert(string.CompareOrdinal(sorted[i - 1], sorted[i]) < 0, "SortedNames strictly ordinal-sorted");

            ArraySegment<string> avionicsAssets = index.WithPrefix("NOAvionics.");
            TestRunner.Assert(avionicsAssets.Count >= 3, $"expected >= 3 NOAvionics.* assets, found {avionicsAssets.Count}");

            // Exact WithPrefix binary-search parity against brute-force ordinal StartsWith scan
            string[] prefixes =
            {
                "NOAvionics.",
                "WingCommand.",
                "BoscaliSummer.",
                sorted[0],
                sorted[sorted.Length - 1],
                "",
                "__NoSuchAssetPrefix__",
            };
            foreach (string prefix in prefixes)
            {
                ArraySegment<string> slice = index.WithPrefix(prefix);
                var expected = new List<string>();
                for (int i = 0; i < sorted.Length; i++)
                    if (sorted[i].StartsWith(prefix, StringComparison.Ordinal))
                        expected.Add(sorted[i]);

                TestRunner.AssertEqual(expected.Count, slice.Count, $"WithPrefix('{prefix}') count");
                for (int i = 0; i < expected.Count; i++)
                    TestRunner.AssertEqual(expected[i], slice[i], $"WithPrefix('{prefix}')[{i}]");
            }
            TestRunner.AssertEqual(0, index.WithPrefix(null).Count, "WithPrefix(null) returns empty segment");

            // Concurrent pooled stream reads must never corrupt seek offsets
            byte[] baselineFormations = index.ReadBytes("WingCommand.formations.json", 4 * 1024 * 1024);
            byte[] baselineAvionics = index.ReadBytes(avionicsAssets[0], 16 * 1024 * 1024);
            TestRunner.Assert(baselineFormations != null && baselineFormations.Length > 32, "formations payload read");
            TestRunner.Assert(baselineAvionics != null && baselineAvionics.Length > 0, "NOAvionics payload read");

            Parallel.For(0, 32, i =>
            {
                string key = (i & 1) == 0 ? "WingCommand.formations.json" : avionicsAssets[0];
                byte[] expected = (i & 1) == 0 ? baselineFormations : baselineAvionics;
                byte[] actual = index.ReadBytes(key, 16 * 1024 * 1024);
                TestRunner.Assert(actual != null && actual.AsSpan().SequenceEqual(expected), "thread-safe pooled stream ReadBytes");
            });

            // Dispose closes pooled handles; subsequent ReadBytes lazily reopens and returns identical bytes
            index.Dispose();
            byte[] reopened = index.ReadBytes("WingCommand.formations.json", 4 * 1024 * 1024);
            TestRunner.Assert(reopened != null && reopened.AsSpan().SequenceEqual(baselineFormations), "ReadBytes lazily reopens stream after Dispose");
        });

        TestRunner.Run("MinHeap<T> pops strictly in non-decreasing key order across growth, negative keys, and Clear reuse", () =>
        {
            var heap = new MinHeap<int>();
            TestRunner.AssertThrows<InvalidOperationException>(() => heap.Peek(out _), "empty Peek throws");
            TestRunner.AssertThrows<InvalidOperationException>(() => heap.Pop(out _), "empty Pop throws");

            var rng = new Random(20261225);
            for (int i = 0; i < 200; i++)
            {
                float k = (float)(rng.NextDouble() * 2000.0 - 1000.0);
                heap.Push(i, k);
            }
            TestRunner.AssertEqual(200, heap.Count, "heap grew past initial 64 capacity");

            float prevKey = float.NegativeInfinity;
            for (int i = 0; i < 200; i++)
            {
                int peekItem = heap.Peek(out float peekKey);
                int popItem = heap.Pop(out float popKey);
                TestRunner.AssertEqual(peekItem, popItem, "Peek item == Pop item");
                TestRunner.AssertEqual(peekKey, popKey, "Peek key == Pop key");
                TestRunner.Assert(popKey >= prevKey, "non-decreasing pop order");
                prevKey = popKey;
            }
            TestRunner.AssertEqual(0, heap.Count, "heap empty after 200 pops");

            heap.Push(7, 3f);
            heap.Push(9, 1f);
            heap.Clear();
            TestRunner.AssertEqual(0, heap.Count, "Clear resets Count");
            heap.Push(42, 0.5f);
            TestRunner.AssertEqual(42, heap.Pop(out _), "heap reusable after Clear");
        });

        TestRunner.Run("RoadGraphCsr spatial grid matches brute-force 3D nearest node and partitions symmetric islands", () =>
        {
            var rng = new Random(424242);
            const int n = 180;
            var x = new float[n];
            var y = new float[n];
            var z = new float[n];
            for (int i = 0; i < n; i++)
            {
                x[i] = (float)(rng.NextDouble() * 24000.0 - 12000.0);
                y[i] = (float)(rng.NextDouble() * 800.0);
                z[i] = (float)(rng.NextDouble() * 24000.0 - 12000.0);
            }

            // No edges -> n singleton symmetric islands
            var emptyOffsets = new int[n + 1];
            var gridGraph = new RoadGraphCsr(n, x, y, z, emptyOffsets, Array.Empty<int>(), Array.Empty<float>(), admissibleHeuristic: true);
            TestRunner.Assert(gridGraph.Island != null && gridGraph.IslandNodes.Length == n, "edgeless graph yields n singleton islands");

            // Test 120 random 3D queries (near nodes, cell borders, and far >10 km outside populated cells)
            for (int q = 0; q < 120; q++)
            {
                float qx = (float)(rng.NextDouble() * 40000.0 - 20000.0);
                float qy = (float)(rng.NextDouble() * 1200.0 - 200.0);
                float qz = (float)(rng.NextDouble() * 40000.0 - 20000.0);

                int actual = gridGraph.FindNearestNode(qx, qy, qz);
                int brute = -1;
                float bestSq = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    float dx = x[i] - qx;
                    float dy = y[i] - qy;
                    float dz = z[i] - qz;
                    float sq = dx * dx + dy * dy + dz * dz;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        brute = i;
                    }
                }
                TestRunner.AssertEqual(brute, actual, $"FindNearestNode query {q} matches 3D brute-force");
            }

            // Directed one-way graph disables symmetric Island table (returns null)
            var oneWayGraph = new RoadGraphCsr(
                2,
                new[] { 0f, 100f },
                new[] { 0f, 0f },
                new[] { 0f, 0f },
                new[] { 0, 1, 1 },
                new[] { 1 },
                new[] { 100f },
                admissibleHeuristic: true);
            TestRunner.Assert(oneWayGraph.Island == null, "one-way road graph marks Island null so full directed search runs");
        });

        TestRunner.Run("RoadGraphPathfinder solves optimal A*, falls back to Dijkstra on shortcut edges, rolls over generation, and finds nearest island node", () =>
        {
            // Island 0: nodes 0..3; Island 1 (disconnected across strait): nodes 4..5
            // 0=(0,0), 1=(1000,0), 2=(1000,1000), 3=(2000,0)
            // Direct 0->3 has rough-road penalty length 2600; 0->1->3 has length 1000 + 1000 = 2000
            float[] gx = { 0f, 1000f, 1000f, 2000f, 5000f, 6000f };
            float[] gy = { 0f, 0f, 0f, 0f, 0f, 0f };
            float[] gz = { 0f, 0f, 1000f, 0f, 0f, 0f };

            var edges = new List<(int U, int V, float Len)>
            {
                (0, 1, 1000f), (1, 0, 1000f),
                (1, 3, 1000f), (3, 1, 1000f),
                (0, 3, 2600f), (3, 0, 2600f),
                (1, 2, 1000f), (2, 1, 1000f),
                (4, 5, 1000f), (5, 4, 1000f),
            };
            RoadGraphCsr graph = BuildCsr(6, gx, gy, gz, edges);
            TestRunner.Assert(graph.AdmissibleHeuristic, "Euclidean road network has admissible heuristic");
            TestRunner.Assert(graph.Island != null && graph.IslandNodes.Length == 2, "2 connected road islands detected");
            TestRunner.Assert(graph.Island[0] != graph.Island[4], "nodes 0 and 4 lie on distinct islands");

            var solver = new RoadGraphPathfinder();
            var path = new List<int>();

            TestRunner.Assert(solver.FindPath(graph, 0, 3, path), "path 0->3 found");
            TestRunner.AssertEqual("0,1,3", string.Join(",", path), "A* chooses lower-cost 0->1->3 over penalized direct 0->3");

            // Generation rollover at int.MaxValue
            solver.SetGenerationForTest(int.MaxValue);
            TestRunner.Assert(solver.FindPath(graph, 2, 3, path), "path found across int.MaxValue generation rollover");
            TestRunner.AssertEqual(1, solver.Generation, "generation rolled over cleanly to 1");
            TestRunner.AssertEqual("2,1,3", string.Join(",", path), "post-rollover path intact");

            // Disconnected island search: 0 -> 5 fails, and both NearestReached and static Nearest pick node 3 (x=2000, closest to x=6000)
            TestRunner.Assert(!solver.FindPath(graph, 0, 5, path), "disconnected island search returns false");
            TestRunner.AssertEqual(3, solver.NearestReached(graph, 5), "NearestReached identifies closest reachable node 3 to goal 5");
            int island0 = graph.Island[0];
            TestRunner.AssertEqual(3, RoadGraphPathfinder.Nearest(graph, graph.IslandNodes[island0], 5), "static Nearest over IslandNodes matches NearestReached");

            // Non-Euclidean shortcut edge (e.g. fast ferry/tunnel weight 50m spanning 2000m straight line):
            // ComputeAdmissible must detect non-admissibility and RoadGraphPathfinder must fall back to exact Dijkstra
            var shortcutEdges = new List<(int U, int V, float Len)>
            {
                (0, 1, 1000f), (1, 0, 1000f),
                (1, 2, 1000f), (2, 1, 1000f), // 0->1->2 = 2000
                (0, 3, 1200f), (3, 0, 1200f),
                (3, 2, 50f),   (2, 3, 50f),   // 0->3->2 = 1250 via shortcut 3<->2 (Euclidean dist between 3 and 2 is ~1414 > 50!)
            };
            RoadGraphCsr shortcutGraph = BuildCsr(4, new[] { 0f, 1000f, 2000f, 3000f }, new float[4], new float[4], shortcutEdges);
            TestRunner.Assert(!shortcutGraph.AdmissibleHeuristic, "ComputeAdmissible detects non-Euclidean shortcut edge");
            TestRunner.Assert(solver.FindPath(shortcutGraph, 0, 2, path), "Dijkstra fallback finds path");
            TestRunner.AssertEqual("0,3,2", string.Join(",", path), "Dijkstra fallback finds optimal 1250-cost shortcut 0->3->2");
        });

        TestRunner.EndSuite();
    }

    private static RoadGraphCsr BuildCsr(int nodeCount, float[] x, float[] y, float[] z, List<(int U, int V, float Len)> edges)
    {
        var buckets = new List<(int To, float Len)>[nodeCount];
        for (int i = 0; i < nodeCount; i++) buckets[i] = new List<(int, float)>();
        foreach ((int u, int v, float len) in edges)
            buckets[u].Add((v, len));

        var offsets = new int[nodeCount + 1];
        var to = new int[edges.Count];
        var lengths = new float[edges.Count];
        int at = 0;
        for (int u = 0; u < nodeCount; u++)
        {
            offsets[u] = at;
            foreach ((int v, float len) in buckets[u])
            {
                to[at] = v;
                lengths[at] = len;
                at++;
            }
        }
        offsets[nodeCount] = at;
        bool admissible = RoadGraphCsr.ComputeAdmissible(nodeCount, x, y, z, offsets, to, lengths);
        return new RoadGraphCsr(nodeCount, x, y, z, offsets, to, lengths, admissible);
    }
}
