using System;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TerrainGridTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Terrain grid of the visor");

        TestRunner.Run("Every place lies in the tile whose centre is nearest", () =>
        {
            for (float x = -4300f; x < 4300f; x += 137f)
            for (float z = -4300f; z < 4300f; z += 149f)
            {
                TerrainGridMath.TileAt(x, z, out int column, out int row);
                float own = Away(column, row, x, z);
                for (int r = row - 2; r <= row + 2; r++)
                for (int c = column - 2; c <= column + 2; c++)
                    TestRunner.Assert(own <= Away(c, r, x, z) + .01f, $"{x},{z}: tile {column},{row} is farther than {c},{r}");
            }
        });

        TestRunner.Run("The tiles in reach have a pixel each and cover the sheet", () =>
        {
            var seen = new bool[TerrainGridMath.HoldSide * TerrainGridMath.HoldSide];
            for (int r = -7 - TerrainGridMath.RowsOut; r <= -7 + TerrainGridMath.RowsOut; r++)
            for (int c = -5 - TerrainGridMath.TilesOut; c <= -5 + TerrainGridMath.TilesOut; c++)
            {
                int pixel = TerrainGridMath.HoldPixel(c, r);
                TestRunner.Assert(!seen[pixel], $"tile {c},{r} shares a pixel");
                seen[pixel] = true;
            }
            TestRunner.Assert(TerrainGridMath.TilesOut * TerrainGridMath.TileMetres > TerrainGridMath.Reach * TerrainGridMath.MostSpread + 1000f, "columns reach the rim");
            TestRunner.Assert(TerrainGridMath.RowsOut * TerrainGridMath.TileMetres * .866f > TerrainGridMath.Reach * TerrainGridMath.MostSpread + 1000f, "rows reach the rim");
            TestRunner.AssertEqual(1f, TerrainGridMath.Spread(500f, 1.3f), "low down");
            TestRunner.AssertEqual(TerrainGridMath.MostSpread, TerrainGridMath.Spread(9000f, 1f), "high up");
            TestRunner.AssertEqual(1.5f, TerrainGridMath.Spread(2900f, 1.5f), "a small climb changes nothing");
        });

        TestRunner.Run("The height picture lies on the map like the heights it was read from", () =>
        {
            const int side = 9;
            var heights = new float[side * side];
            var land = new bool[side * side];
            for (int i = 0; i < heights.Length; i++)
            {
                heights[i] = 100f * (i % side) + 10f * (i / side);
                land[i] = i % side >= 4;
            }
            var field = new TerrainHeightField(heights, land, side, 500f, 0f);
            float[] pairs = TerrainGridMath.Heights(field, 1024, out int made);
            TestRunner.AssertEqual(side, made, "side");
            for (int j = 0; j < made; j++)
            for (int i = 0; i < made; i++)
            {
                float x = ((i + .5f) / made - .5f) * 4000f, z = ((j + .5f) / made - .5f) * 4000f;
                int at = (j * made + i) * 2;
                TestRunner.AssertEqual(field.IsLand(x, z) ? 1f : 0f, pairs[at + 1], "land");
                TestRunner.AssertNear(field.IsLand(x, z) ? field.Sample(x, z) : field.SeaLevel, pairs[at], .01f, "height");
            }
            TerrainGridMath.Heights(field, 4, out made);
            TestRunner.AssertEqual(4, made, "the limit holds");
        });
    }

    private static float Away(int column, int row, float x, float z)
    {
        TerrainGridMath.TileCentre(column, row, out float cx, out float cz);
        return MathF.Sqrt((cx - x) * (cx - x) + (cz - z) * (cz - z));
    }
}
