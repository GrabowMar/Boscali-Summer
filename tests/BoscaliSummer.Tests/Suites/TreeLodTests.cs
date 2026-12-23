using System;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TreeLodTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Tree levels of detail");

        TestRunner.Run("the bands lie in order and follow the game's tree range", () =>
        {
            TreeLodBands bands = TreeLodBands.For(1080f, 50f, 34.3f, 4000f, 1f, 2000f);
            TestRunner.Assert(bands.Near > 850f && bands.Near < 920f, "a clump 45 pixels tall at 1080p is about 880 m away, got " + bands.Near);
            TestRunner.Assert(bands.Shadow == 2000f && bands.Far == 12000f && bands.ThinFrom < bands.Far && bands.ThinFrom > bands.Shadow,
                "shadows to URP's distance, pictures to three times the game's trees");
            TestRunner.Assert(bands.Full == 2500f && TreeLodBands.Kept > 0f && TreeLodBands.Kept < 1f,
                "the far forest thins only past the shadow cards, so no step shows where they end");
            TreeLodBands far = TreeLodBands.For(2160f, 50f, 34.3f, 4000f, 2f, 2000f);
            TestRunner.Assert(far.Far == 20000f && far.Near > 1700f && far.Near <= 2500f, "capped on a 4K screen at the largest range");
            TestRunner.Assert(TreeLodBands.For(1080f, 50f, 34.3f, 4000f, 1f, 12000f).Shadow == 4000f, "shadows no farther than the game's own trees");
            TreeLodBands none = TreeLodBands.For(1080f, 50f, 34.3f, 300f, .5f, 2000f);
            TestRunner.Assert(none.Near == 150f && none.Shadow >= none.Near && none.Far >= none.Shadow,
                "never meshes beyond the game's own radius");
        });

        TestRunner.Run("each picture's direction maps onto its own cell, none from higher than 40 degrees", () =>
        {
            for (int row = 0; row < TreeImpostorViews.Grid; row++)
            for (int column = 0; column < TreeImpostorViews.Grid; column++)
            {
                var d = TreeImpostorViews.Direction(column, row);
                TestRunner.Assert(d.y >= 0f && Math.Abs(d.x * d.x + d.y * d.y + d.z * d.z - 1f) < 1e-5f, "a unit direction from above");
                float flat = (float)Math.Sqrt(d.x * d.x + d.z * d.z);
                TestRunner.Assert(d.y <= flat * TreeImpostorViews.MaxRise + 1e-5f, "never from higher than 40 degrees");
                // A lowered view keeps its cell's compass bearing; the others map back onto the cell exactly.
                float e = column / (TreeImpostorViews.Grid - 1f) * 2f - 1f, f = row / (TreeImpostorViews.Grid - 1f) * 2f - 1f;
                TestRunner.Assert(Math.Abs(Math.Atan2(d.z, d.x) - Math.Atan2((e - f) * .5f, (e + f) * .5f)) < 1e-4, "bearing " + column + "," + row);
                if (d.y > flat * TreeImpostorViews.MaxRise - 1e-4f) continue;
                float sum = Math.Abs(d.x) + Math.Abs(d.y) + Math.Abs(d.z), x = d.x / sum, z = d.z / sum;
                float u = ((x + z) * .5f + .5f) * (TreeImpostorViews.Grid - 1), v = ((x - z) * .5f + .5f) * (TreeImpostorViews.Grid - 1);
                TestRunner.Assert(Math.Abs(u - column) < 1e-4f && Math.Abs(v - row) < 1e-4f, "cell " + column + "," + row);
                var (right, up) = TreeImpostorViews.Basis(d);
                float across = right.x * d.x + right.y * d.y + right.z * d.z, rise = up.x * d.x + up.y * d.y + up.z * d.z;
                TestRunner.Assert(Math.Abs(across) < 1e-5f && Math.Abs(rise) < 1e-5f && right.y == 0f && up.y >= -1e-6f,
                    "an upright picture facing its viewer");
            }
        });
    }
}
