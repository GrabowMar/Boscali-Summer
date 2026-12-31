using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

internal static class SpatialGrid2DTests
{
    private readonly struct PointItem
    {
        public readonly int Id;
        public readonly float X;
        public readonly float Z;

        public PointItem(int id, float x, float z)
        {
            Id = id;
            X = x;
            Z = z;
        }
    }

    private struct SumState
    {
        public int Count;
        public long Sum;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("SpatialGrid2D");

        TestRunner.Run("handles empty grid, invalid cell sizes, and non-finite inputs", () =>
        {
            var grid = new SpatialGrid2D();
            var dest = new List<int>(8);
            Span<int> span = stackalloc int[8];

            grid.Clear(100f);
            grid.Build();
            grid.QueryRadius(0f, 0f, 200f, dest);
            TestRunner.AssertEqual(0, dest.Count, "empty QueryRadius");
            TestRunner.AssertEqual(0, grid.QueryCellSpan(0f, 0f, 200f, span), "empty QueryCellSpan");

            grid.Clear(0f);
            grid.Add(1, 10f, 10f);
            grid.Build();
            TestRunner.AssertEqual(0, grid.Count, "cellSize 0 rejected");

            grid.Clear(-5f);
            grid.Add(2, 10f, 10f);
            grid.Build();
            TestRunner.AssertEqual(0, grid.Count, "negative cellSize rejected");

            grid.Clear(float.NaN);
            grid.Add(3, 10f, 10f);
            grid.Build();
            TestRunner.AssertEqual(0, grid.Count, "NaN cellSize rejected");

            grid.Clear(float.PositiveInfinity);
            grid.Add(4, 10f, 10f);
            grid.Build();
            TestRunner.AssertEqual(0, grid.Count, "Inf cellSize rejected");

            grid.Clear(50f);
            grid.Add(10, float.NaN, 0f);
            grid.Add(11, 0f, float.PositiveInfinity);
            grid.Add(12, float.NegativeInfinity, 5f);
            grid.Add(13, 25f, -25f);
            grid.Build();
            TestRunner.AssertEqual(1, grid.Count, "only finite item admitted");
            grid.QueryRadius(float.NaN, 0f, 100f, dest);
            TestRunner.AssertEqual(0, dest.Count, "NaN query x ignored");
            grid.QueryRadius(0f, 0f, -1f, dest);
            TestRunner.AssertEqual(0, dest.Count, "negative query radius ignored");
            grid.QueryRadius(0f, 0f, float.PositiveInfinity, dest);
            TestRunner.AssertEqual(0, dest.Count, "Inf query radius ignored");
            grid.QueryRadius(25f, -25f, 0f, dest);
            TestRunner.AssertEqual(1, dest.Count, "zero radius finds own cell");
            TestRunner.AssertEqual(13, dest[0], "zero radius returns exact ID");
        });

        TestRunner.Run("single item and exact cell-boundary queries match overlapping cells", () =>
        {
            var grid = new SpatialGrid2D();
            var dest = new List<int>(8);
            grid.Clear(10f);
            // Keep the positive boundary pair (cells (10,10)/(9,9)) disjoint from the origin pair (cells (0,0)/(-1,-1)).
            grid.Add(42, 100f, 100f);
            grid.Add(43, 99.999f, 99.999f);
            grid.Add(44, 0f, 0f);
            grid.Add(45, -0.001f, -0.001f);
            grid.Build();
            grid.Build(); // idempotent double build

            grid.QueryRadius(100f, 100f, 0.01f, dest);
            dest.Sort();
            TestRunner.AssertEqual(2, dest.Count, "boundary straddle finds both adjacent cells");
            TestRunner.AssertEqual(42, dest[0], "contains item 42");
            TestRunner.AssertEqual(43, dest[1], "contains item 43");

            grid.QueryRadius(0f, 0f, 0.01f, dest);
            dest.Sort();
            TestRunner.AssertEqual(2, dest.Count, "origin straddle finds negative and non-negative cells");
            TestRunner.AssertEqual(44, dest[0], "contains item 44");
            TestRunner.AssertEqual(45, dest[1], "contains item 45");
        });

        TestRunner.Run("dense random grid matches brute-force O(N) parity across QueryRadius, QueryCellSpan, ForEachInRadius, and large fallback", () =>
        {
            const int n = 1000;
            const float cellSize = 100f;
            var rng = new Random(123456);
            var items = new PointItem[n];
            var grid = new SpatialGrid2D(16); // force growth past initial capacity

            grid.Clear(cellSize);
            for (int i = 0; i < n; i++)
            {
                float x = (float)(rng.NextDouble() * 4000.0 - 2000.0);
                float z = (float)(rng.NextDouble() * 4000.0 - 2000.0);
                items[i] = new PointItem(i + 1, x, z);
                grid.Add(i + 1, x, z);
            }
            grid.Build();

            var found = new List<int>(256);
            var expected = new List<int>(256);
            int[] spanBuf = new int[n];

            for (int q = 0; q < 40; q++)
            {
                float qx = (float)(rng.NextDouble() * 4200.0 - 2100.0);
                float qz = (float)(rng.NextDouble() * 4200.0 - 2100.0);
                float radius = q == 0 ? 50000f : (float)(rng.NextDouble() * 600.0); // q==0 exercises giant-radius scanCells fallback

                int minX = (int)System.Math.Floor((double)(qx - radius) / cellSize);
                int maxX = (int)System.Math.Floor((double)(qx + radius) / cellSize);
                int minZ = (int)System.Math.Floor((double)(qz - radius) / cellSize);
                int maxZ = (int)System.Math.Floor((double)(qz + radius) / cellSize);

                expected.Clear();
                for (int i = 0; i < n; i++)
                {
                    int cx = (int)System.Math.Floor((double)items[i].X / cellSize);
                    int cz = (int)System.Math.Floor((double)items[i].Z / cellSize);
                    if (cx >= minX && cx <= maxX && cz >= minZ && cz <= maxZ)
                        expected.Add(items[i].Id);
                }
                expected.Sort();

                grid.QueryRadius(qx, qz, radius, found);
                found.Sort();
                TestRunner.AssertEqual(expected.Count, found.Count, $"query {q} QueryRadius count");
                for (int i = 0; i < expected.Count; i++)
                    TestRunner.AssertEqual(expected[i], found[i], $"query {q} QueryRadius id[{i}]");

                int written = grid.QueryCellSpan(qx, qz, radius, spanBuf);
                TestRunner.AssertEqual(expected.Count, written, $"query {q} QueryCellSpan count");
                Array.Sort(spanBuf, 0, written);
                for (int i = 0; i < expected.Count; i++)
                    TestRunner.AssertEqual(expected[i], spanBuf[i], $"query {q} QueryCellSpan id[{i}]");

                var sumState = default(SumState);
                grid.ForEachInRadius(qx, qz, radius, ref sumState, static (int id, ref SumState s) =>
                {
                    s.Count++;
                    s.Sum += id;
                });
                long expectedSum = 0;
                for (int i = 0; i < expected.Count; i++) expectedSum += expected[i];
                TestRunner.AssertEqual(expected.Count, sumState.Count, $"query {q} ForEachInRadius count");
                TestRunner.AssertEqual(expectedSum, sumState.Sum, $"query {q} ForEachInRadius sum");
            }

            // Truncated span buffer stops cleanly without throwing.
            Span<int> tiny = stackalloc int[3];
            TestRunner.AssertEqual(3, grid.QueryCellSpan(0f, 0f, 50000f, tiny), "QueryCellSpan respects buffer length");
        });

        TestRunner.Run("duplicate rebuilds stay exact and allocate zero bytes after warmup", () =>
        {
            var grid = new SpatialGrid2D(64);
            var dest = new List<int>(64);
            for (int r = 0; r < 3; r++)
            {
                grid.Clear(25f);
                for (int i = 0; i < 64; i++) grid.Add(i + r * 1000, i * 10f, i * 5f);
                grid.Build();
                grid.QueryRadius(100f, 50f, 50f, dest);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            grid.Clear(25f);
            for (int i = 0; i < 64; i++) grid.Add(i + 5000, i * 10f, i * 5f);
            grid.Build();
            grid.QueryRadius(100f, 50f, 50f, dest);
            long after = GC.GetAllocatedBytesForCurrentThread();

            TestRunner.AssertEqual(0L, after - before, "warm rebuild + query allocates 0 bytes");
            TestRunner.Assert(dest.Count > 0, "rebuilt query returns items");
            for (int i = 0; i < dest.Count; i++)
                TestRunner.Assert(dest[i] >= 5000, "no stale IDs survive Clear/Build");
        });

        TestRunner.EndSuite();
    }
}
