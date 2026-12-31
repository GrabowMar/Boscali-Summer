using System;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TornadoTests
{
    private static StormCell Supercell(uint seed) => new StormCell
    {
        Gx = int.MaxValue, Seed = seed, X = 5000f, Z = -3000f, Radius = 3000f, Strength = 1f, Severe = true, Base = 1000f,
    };

    public static void Run()
    {
        TestRunner.BeginSuite("Tornadoes");
        var frame = new TapeFrame(90f, 0f);

        TestRunner.Run("a set-piece supercell shows a grown tornado at once, on its rear flank", () =>
        {
            for (uint seed = 1; seed < 60; seed++)
            {
                StormCell cell = Supercell(seed);
                TestRunner.Assert(Tornadoes.TryCell(cell, frame, 1f, 0f, 0f, out Tornado t), "seed " + seed + " has one");
                TestRunner.Assert(t.Grown > 0.99f && t.Tip <= 0f && t.Debris >= 1f, "it is on the ground");
                float dx = t.X - cell.X, dz = t.Z - cell.Z, far = (float)Math.Sqrt(dx * dx + dz * dz);
                TestRunner.Assert(dx < -0.9f * cell.Radius && far < 2.5f * cell.Radius, "it hangs upwind of the core, under the storm");
            }
        });
        TestRunner.Run("weak and ordinary storms have none, and few of the severe ones do", () =>
        {
            StormCell cell = Supercell(3);
            cell.Severe = false;
            TestRunner.Assert(!Tornadoes.TryCell(cell, frame, 1f, 0f, 0f, out _), "not severe");
            cell.Severe = true; cell.Strength = 0.5f;
            TestRunner.Assert(!Tornadoes.TryCell(cell, frame, 1f, 0f, 0f, out _), "dying");
            int found = 0;
            for (uint seed = 0; seed < 1000; seed++)
            {
                cell = Supercell(seed * 2654435761u); cell.Gx = 0;
                if (Tornadoes.TryCell(cell, frame, 1f, 0f, 5000f, out _)) found++;
            }
            TestRunner.Assert(found > 200 && found < 400, "about three in ten, got " + found);
        });
        TestRunner.Run("it neither jumps nor pops while it lives", () =>
        {
            StormCell cell = Supercell(11);
            bool had = Tornadoes.TryCell(cell, frame, 1f, 0f, 0f, out Tornado last);
            for (float time = 1f; time < 3f * Tornadoes.Period; time += 1f)
            {
                bool has = Tornadoes.TryCell(cell, frame, 1f, 0f, time, out Tornado t);
                if (has != had) TestRunner.Assert((has ? t : last).Grown < 0.03f, "it comes and goes thin, at " + time);
                else if (has) TestRunner.Assert(Math.Abs(t.X - last.X) + Math.Abs(t.Z - last.Z) < 8f && Math.Abs(t.Grown - last.Grown) < 0.03f, "it moves smoothly, at " + time);
                had = has; last = t;
            }
        });
    }
}
