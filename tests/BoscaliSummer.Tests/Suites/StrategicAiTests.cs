using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Tests.Suites;

internal static class StrategicAiTests
{
    private const float WorldM = 80000f;

    public static void Run()
    {
        TestRunner.BeginSuite("5. Core.Ai.Strategic (zones of control)");

        TestRunner.Run("each side holds the ground round its towns, and a town that is taken brings its ground along", () =>
        {
            ControlTown[] towns = { Town(-9000f, 0f, 1), Town(9000f, 0f, -1), Town(0f, 30000f, 0) };
            var tiles = new ControlTiles(WorldM, WorldM, towns, null);
            ControlZones ours = new(tiles, towns), theirs = new(tiles, Array.ConvertAll(towns, t => Town(t.X, t.Z, (sbyte)-t.Holder)));
            foreach (float x in new[] { 2500f, 9000f, 30000f })
            {
                TestRunner.Assert(ours.HoldAt(-x, 0f) > 0f && ours.HoldAt(x, 0f) < 0f, $"each side its own end, {x:0} m out");
                TestRunner.AssertEqual(-ours.HoldAt(x, 0f), theirs.HoldAt(x, 0f), "the enemy sees the same with the sides turned round");
            }
            TestRunner.AssertEqual(1f, ours.HoldAt(-30000f, 0f), "firm far from the enemy");
            TestRunner.Assert(ours.HoldAt(-1500f, 0f) < 0.35f, "loose next to him");
            TestRunner.AssertEqual(0f, ours.HoldAt(0f, 30000f), "nobody's town is nobody's ground");
            TestRunner.AssertEqual(0f, ours.HoldAt(WorldM, 0f) + ours.HoldAt(float.NaN, 0f), "nothing off the map");

            towns = new[] { towns[0], Town(9000f, 0f, 1), towns[2] };
            TestRunner.Assert(!ours.Shows(tiles, new(towns)), "a new owner is noticed");
            TestRunner.Assert(tiles.IsFor(new(towns)), "and the tiles stay as they are");
            TestRunner.AssertEqual(1f, new ControlZones(tiles, towns).HoldAt(9000f, 0f), "the ground comes along");
        });

        TestRunner.Run("a town being taken goes over tile by tile, from the enemy's side", () =>
        {
            ControlTown[] towns = { Town(-9000f, 0f, 1), Town(9000f, 0f, -1) };
            var tiles = new ControlTiles(WorldM, WorldM, towns, null);
            int before = 0;
            foreach (float taken in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                towns[0].Taker = -1;
                towns[0].Taken = taken;
                var zones = new ControlZones(tiles, (ControlTown[])towns.Clone());
                int lost = 0;
                for (int i = 0; i < tiles.Count; i++)
                    if (tiles.TownOf(i) == 0 && zones.HoldAt(tiles.Centre(i).X, tiles.Centre(i).Z) < 0f) lost++;
                TestRunner.Assert(taken == 0f ? lost == 0 : lost > before, $"{taken}: {lost} tiles after {before}");
                if (taken == 0.5f)
                    TestRunner.Assert(zones.HoldAt(-2500f, 0f) < 0f && zones.HoldAt(-38000f, 0f) > 0f, "the near side first");
                before = lost;
            }
        });

        TestRunner.Run("no coast is held from across the water", () =>
        {
            // Two arms of land round a gulf, joined in the south. The tip of the eastern arm is nearer to the western base, but only by air.
            ControlTown[] towns = { Town(-25000f, 20000f, 1), Town(25000f, -10000f, -1) };
            var zones = new ControlZones(new ControlTiles(WorldM, WorldM, towns, Gulf), towns);
            TestRunner.Assert(zones.HoldAt(10000f, 35000f) < 0f && zones.HoldAt(-10000f, 30000f) > 0f, "each arm goes with its own shore");
            TestRunner.AssertEqual(0f, zones.HoldAt(0f, 30000f), "nobody holds the water");
        });

        TestRunner.Run("ours is solid and the enemy's hollow, and the sea stays clear", () =>
        {
            ControlTown[] towns = { Town(-25000f, 20000f, 1), Town(25000f, -10000f, -1) };
            var tiles = new ControlTiles(WorldM, WorldM, towns, Gulf);
            (int width, int height) = ControlTiles.PictureSize(WorldM, WorldM);
            var pixels = new Color32[width * height];
            Color32 At(float x, float z) => pixels[(int)((z / WorldM + 0.5f) * height) * width + (int)((x / WorldM + 0.5f) * width)];
            foreach (bool satellite in new[] { false, true })
            {
                new ControlZones(tiles, towns).Paint(pixels, 0.35f, satellite);
                (float ox, float oz) = tiles.Centre(tiles.At(-25000f, 20000f));
                (float ex, float ez) = tiles.Centre(tiles.At(25000f, -10000f));
                TestRunner.Assert(At(ox, oz).a > 0 && At(ox, oz).b > At(ox, oz).r, "blue in the middle of ours");
                TestRunner.AssertEqual((byte)0, At(ex, ez).a, "nothing in the middle of theirs");
                TestRunner.Assert(At(ex + tiles.TileM * 0.4f, ez).a > 0 && At(ex + tiles.TileM * 0.4f, ez).r > At(ex + tiles.TileM * 0.4f, ez).b, "red round it");
                TestRunner.AssertEqual((byte)0, At(0f, 30000f).a, "no colour on the water");
            }
        });

        TestRunner.Run("an outpost lies ahead of a town of ours and looks at the enemy; an edge is on our side of the map", () =>
        {
            ControlTown[] towns = { Town(-9000f, 0f, 1), Town(9000f, 0f, -1) };
            var zones = new ControlZones(new ControlTiles(WorldM, WorldM, towns, null), towns);
            TestRunner.Assert(zones.TryOutpost(0, out float x, out float z, out float dx, out float dz) && x > -9000f && x < 0f && dx > 0.7f, $"at {x:0},{z:0} looking {dx:0.0},{dz:0.0}");
            TestRunner.Assert(!zones.TryOutpost(1, out _, out _, out _, out _), "none for the enemy's town");
            TestRunner.Assert(zones.TryNearestEdge(30000f, 0f, out float ex, out float ez) && ex <= 0f &&
                MathF.Max(MathF.Abs(ex), MathF.Abs(ez)) > WorldM * 0.5f - 4000f, $"edge at {ex:0},{ez:0}");
            towns[1].Holder = 1;
            TestRunner.Assert(!new ControlZones(zones.Tiles, towns).TryOutpost(0, out _, out _, out _, out _), "nor when there is no enemy left");
        });

        TestRunner.EndSuite();
    }

    private static ControlTown Town(float x, float z, sbyte holder) => new() { X = x, Z = z, Holder = holder };

    private static bool Gulf(float x, float z) => MathF.Abs(x) > 6000f || z < 0f;
}
