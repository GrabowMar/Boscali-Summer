using System;
using System.Collections.Generic;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class RoadIndexTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Road index (cells under roads and nodes)");

        TestRunner.Run("a cell lists every box over it, in order", () =>
        {
            var random = new Random(11);
            var boxes = new List<(float x0, float z0, float x1, float z1)>();
            var cells = new CellIndex(500f);
            for (int i = 0; i < 400; i++)
            {
                float x = random.Next(-4000, 4000), z = random.Next(-4000, 4000);
                boxes.Add((x, z, x + random.Next(0, 3000), z + random.Next(0, 300)));
                TestRunner.Assert(cells.Add(i, boxes[i].x0, boxes[i].z0, boxes[i].x1, boxes[i].z1), "an ordinary box is filed");
            }
            for (int q = 0; q < 4000; q++)
            {
                // Every fourth point sits on a box corner, the edge a floor() would lose first.
                float x = q % 4 == 0 ? boxes[q % 400].x1 : random.Next(-4500, 7500);
                float z = q % 4 == 0 ? boxes[q % 400].z1 : random.Next(-4500, 4500);
                string all = "", listed = "";
                for (int i = 0; i < boxes.Count; i++)
                    if (Holds(boxes[i], x, z)) all += i + " ";
                foreach (int i in cells.At(cells.CellOf(x), cells.CellOf(z)) ?? new List<int>())
                    if (Holds(boxes[i], x, z)) listed += i + " ";
                if (all != listed) throw new InvalidOperationException("Cell lost a box at " + x + ", " + z);
            }
            TestRunner.Assert(!cells.Add(400, float.NaN, 0f, 1f, 1f), "a box that is not finite is refused");
            TestRunner.Assert(!cells.Add(400, -1e9f, -1e9f, 1e9f, 1e9f), "a box as large as the world is refused");
        });

        TestRunner.Run("the nine cells around a point hold everything within reach of it", () =>
        {
            var random = new Random(12);
            var points = new List<(float x, float z)>();
            var cells = new CellIndex(20f);
            for (int i = 0; i < 2000; i++)
            {
                points.Add((random.Next(-300, 300) * 1.7f, random.Next(-300, 300) * 1.7f));
                cells.Add(i, points[i].x, points[i].z, points[i].x, points[i].z);
            }
            for (int q = 0; q < 2000; q++)
            {
                (float x, float z) = points[q];
                x += (float)(random.NextDouble() * 30.0 - 15.0);
                int last = -1, found = -1;
                for (int i = 0; i < points.Count; i++)
                    if (Near(points[i], x, z)) last = i;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        foreach (int i in cells.At(cells.CellOf(x) + dx, cells.CellOf(z) + dz) ?? new List<int>())
                            if (i > found && Near(points[i], x, z)) found = i;
                TestRunner.AssertEqual(last, found, "last point within 10 m");
            }
        });

        TestRunner.EndSuite();
    }

    private static bool Holds((float x0, float z0, float x1, float z1) box, float x, float z) =>
        x >= box.x0 && x <= box.x1 && z >= box.z0 && z <= box.z1;

    private static bool Near((float x, float z) p, float x, float z) =>
        (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z) < 100f;
}
