using System;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class OceanFoamFieldTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Ocean foam memory (anchor grid, advection, calibrated tables)");

        TestRunner.Run("OceanFoamField clamps construction, bind and coordinate mapping", () =>
        {
            var small = new OceanFoamField(1, -5f);
            TestRunner.AssertEqual(OceanFoamField.MinSize, small.Size, "size clamps up");
            TestRunner.AssertNear(OceanFoamField.DefaultCellMetres, small.CellMetres, 1e-4f, "bad cell falls back");
            var big = new OceanFoamField(999, 999f);
            TestRunner.AssertEqual(OceanFoamField.MaxSize, big.Size, "size clamps down");
            TestRunner.AssertNear(OceanFoamField.MaxCellMetres, big.CellMetres, 1e-4f, "cell clamps down");
            TestRunner.AssertNear(0f, big.Sample(0f, 0f), 1e-6f, "unbound field samples 0");
            big.BindAnchor(1234.5, -987.25f);
            float span = big.Size * big.CellMetres;
            TestRunner.Assert(big.OriginX <= 1234.5 && big.OriginX + span >= 1234.5, "origin covers anchor X");
            TestRunner.Assert(big.OriginZ <= -987.25 && big.OriginZ + span >= -987.25, "origin covers anchor Z");
            TestRunner.Assert(big.TryWorldToCell(1234.5f, -987.25f, out _, out _), "anchor maps inside grid");
            TestRunner.Assert(!big.TryWorldToCell(float.NaN, 0f, out _, out _), "NaN does not map");
        });

        TestRunner.Run("OceanFoamField injects, grows with saturation, decays and copies to R8", () =>
        {
            var field = new OceanFoamField(32, 20f);
            field.BindAnchor(0, 0);
            float cx = field.OriginX + field.Size * field.CellMetres * 0.5f;
            float cz = field.OriginZ + field.Size * field.CellMetres * 0.5f;
            field.InjectAt(cx, cz, 0.8f);
            float first = field.Sample(cx, cz);
            TestRunner.Assert(first > 0.1f && first <= 1f, $"bilinear injection stays inside 0..1 ({first:F3})");
            field.InjectAt(cx, cz, 0.8f);
            float second = field.Sample(cx, cz);
            TestRunner.Assert(second > first, "repeated injection fills toward 1");
            TestRunner.Assert(second <= 1f, "foam never exceeds 1");
            var bytes = new byte[field.CellCount];
            field.CopyTo(bytes);
            int max = 0;
            for (int i = 0; i < bytes.Length; i++) if (bytes[i] > max) max = bytes[i];
            TestRunner.Assert(max > 60, $"R8 copy carries the injected patch ({max})");
            TestRunner.Assert(max < 256, "R8 stays byte bounded");
            field.Advance(0.05f, 0f, 0f, 2f);
            float decayed = field.Sample(cx, cz);
            TestRunner.Assert(decayed < second, "decay lowers residual foam");
            TestRunner.Assert(decayed >= 0f, "decay never goes negative");
            field.Clear();
            TestRunner.AssertNear(0f, field.Sample(cx, cz), 1e-6f, "clear empties the grid");
        });

        TestRunner.Run("OceanFoamField advects downwind by the calibrated drift speed", () =>
        {
            var field = new OceanFoamField(64, 4f);
            field.BindAnchor(0, 0);
            float cx = field.OriginX + field.Size * field.CellMetres * 0.5f;
            float cz = field.OriginZ + field.Size * field.CellMetres * 0.5f;
            field.InjectAt(cx, cz, 1f);
            float before = CentroidX(field);
            for (int i = 0; i < 40; i++) field.Advance(0.1f, 20f, 0f, 0f);
            float after = CentroidX(field);
            float speed = OceanFoamMath.DriftMetresPerSecond(20f);
            float expected = speed * 4f;
            TestRunner.AssertNear(0.7f, speed, 1e-4f, "drift speed is 0.035 U");
            TestRunner.Assert(after > before + 0.5f, $"the foam centroid moves downwind ({before:F2} -> {after:F2} m)");
            TestRunner.Assert(after - before < expected * 1.3f, $"advection does not overshoot {expected:F2} m of drift");
        });

        TestRunner.Run("OceanFoamField rebases on anchor jumps and preserves world space", () =>
        {
            var field = new OceanFoamField(64, 30f);
            field.BindAnchor(1000, -500);
            float span = field.Size * field.CellMetres;
            // Place the patch well inside both the old and shifted grids.
            float wx = field.OriginX + span * 0.5f;
            float wz = field.OriginZ + span * 0.5f;
            field.InjectAt(wx, wz, 1f);
            field.InjectAt(wx + 25f, wz, 0.8f);
            float before = field.Sample(wx, wz);
            double step = field.GridAnchorSize;
            field.BindAnchor(1000 + step, -500);
            float after = field.Sample(wx, wz);
            TestRunner.Assert(before > 0.1f, $"source patch exists before the rebase ({before:F3})");
            TestRunner.Assert(Math.Abs(after - before) < 0.05f, $"rebase preserves near-world foam ({before:F3} -> {after:F3})");
            field.BindAnchor(1000 + span * 4, -500);
            TestRunner.AssertNear(0f, field.Sample(wx, wz), 1e-5f, "a jump past the grid span clears stale foam");
        });

        TestRunner.Run("OceanFoamMath tables and growth stay finite, bounded and calibrated", () =>
        {
            TestRunner.AssertNear(0f, OceanFoamMath.DriftMetresPerSecond(-3f), 1e-6f, "negative wind no drift");
            TestRunner.AssertNear(0.035f * 20f, OceanFoamMath.DriftMetresPerSecond(20f), 1e-4f, "drift is 0.035 U");
            TestRunner.Assert(OceanFoamMath.DecayForWind(5f) > OceanFoamMath.DecayForWind(24f), "decay slows in stronger wind");
            TestRunner.Assert(OceanFoamMath.ZFactorForWind(5f) > OceanFoamMath.ZFactorForWind(28f), "whitecap threshold drops in stronger wind");
            TestRunner.AssertFinite(OceanFoamMath.DecayForWind(float.NaN), "NaN decay table finite");
            TestRunner.AssertFinite(OceanFoamMath.ZFactorForWind(float.PositiveInfinity), "Inf threshold finite");
            float grown = OceanFoamMath.Growth(0f, 1f, 0.1f, 1.5f, 0.1f);
            TestRunner.Assert(grown > 0f && grown < 0.2f, $"growth uses source saturation ({grown:F3})");
            TestRunner.AssertNear(0f, OceanFoamMath.Growth(float.NaN, float.NaN, 0.1f), 1e-5f, "bad inputs stay bounded");
            float white = OceanFoamMath.WhitecapLevel(20f);
            TestRunner.Assert(white > 0.05f && white < 0.48f, $"whitecap level calibrated ({white:F3})");
            TestRunner.Assert(OceanFoamMath.WhitecapLevel(20f) > OceanFoamMath.WhitecapLevel(10f), "whitecaps rise with wind");
            TestRunner.AssertFinite(OceanFoamMath.BreakerThreshold(0.05f, 0.8f, 20f), "breaker threshold finite");
            TestRunner.AssertNear(0f, OceanFoamMath.BreakerThreshold(0f, 0f, 0f), 1e-6f, "flat calm yields no breaker");
        });

        TestRunner.Run("OceanFoamMath.AdvectBilinear matches a cell by cell sample for every shift", () =>
        {
            const int n = 17;
            var random = new Random(7);
            var src = new float[n * n];
            var dst = new float[n * n];
            for (int i = 0; i < src.Length; i++) src[i] = (float)random.NextDouble();
            float[] shifts = { 0f, 0.0026f, -0.0026f, 0.49f, -0.7f, 1f, -8f, 3.25f, 16.4f, -40f };
            foreach (float dx in shifts)
                foreach (float dz in shifts)
                {
                    OceanFoamMath.AdvectBilinear(src, dst, n, dx, dz);
                    for (int z = 0; z < n; z++)
                        for (int x = 0; x < n; x++)
                            TestRunner.AssertNear(OceanFoamMath.SampleCellCoordinates(src, n, x - (double)dx, z - (double)dz),
                                dst[z * n + x], 1e-5f, $"cell {x},{z} shifted by {dx},{dz}");
                }
        });

        TestRunner.Run("OceanFoamMath.AdvectBilinear moves a peak along the wind and guards bad input", () =>
        {
            const int n = 32;
            float[] src = new float[n * n], dst = new float[n * n];
            src[(16 * n) + 16] = 1f;
            OceanFoamMath.AdvectBilinear(src, dst, n, 2f, 0f);
            TestRunner.Assert(dst[(16 * n) + 18] > 0.99f, "peak moves +2 cells in X");
            TestRunner.AssertNear(0f, dst[(16 * n) + 16], 1e-5f, "old cell emptied");
            float[] badDst = new float[n * n];
            OceanFoamMath.AdvectBilinear(src, badDst, n, float.NaN, float.PositiveInfinity);
            TestRunner.AssertFinite(badDst[(16 * n) + 16], "bad drift does not inject NaN");
            OceanFoamMath.AdvectBilinear(src, src, n, 1f, 1f);
        });

        TestRunner.Run("OceanFoamField clamps long steps and applies radial InjectAt kernel within bounds", () =>
        {
            var a = new OceanFoamField(32, 20f);
            var b = new OceanFoamField(32, 20f);
            a.BindAnchor(0, 0);
            b.BindAnchor(0, 0);
            float cx = a.OriginX + a.Size * a.CellMetres * 0.5f;
            float cz = a.OriginZ + a.Size * a.CellMetres * 0.5f;
            a.InjectAt(cx, cz, 1f, 80f);
            b.InjectAt(cx, cz, 1f, 80f);
            float peak = a.Sample(cx, cz);
            float edge = a.Sample(cx + 65f, cz);
            float outside = a.Sample(cx + 120f, cz);
            TestRunner.Assert(peak > edge && edge > 0f, $"radial kernel tapers from peak ({peak:F3}) to edge ({edge:F3})");
            TestRunner.AssertNear(0f, outside, 1e-6f, "outside radius untouched");
            a.InjectAt(cx + 50000f, cz, 1f, 40f);
            a.InjectAt(float.NaN, cz, 1f, 40f);

            a.Advance(5f, 18f, 0f, 0.2f);
            b.Advance(OceanFoamField.MaxStepS, 18f, 0f, 0.2f);
            TestRunner.AssertNear(b.Sample(cx, cz), a.Sample(cx, cz), 1e-6f, "a longer step counts as the longest allowed one");
        });

        TestRunner.Run("OceanFoamField rests while it holds no foam", () =>
        {
            var field = new OceanFoamField(32, 20f);
            field.BindAnchor(0, 0);
            float mid = field.OriginX + field.Size * field.CellMetres * 0.5f;
            int version = field.Version;
            field.Advance(0.2f, 18f, 0f, 0.3f);
            TestRunner.AssertEqual(version, field.Version, "an empty grid is not stepped");
            field.InjectAt(mid, mid, 1f, 80f);
            for (int i = 0; i < 100; i++) field.Advance(0.3f, 18f, 0f, 0.3f);
            TestRunner.AssertNear(0f, field.Sample(mid, mid), 0f, "foam fades to nothing");
            version = field.Version;
            field.Advance(0.2f, 18f, 0f, 0.3f);
            TestRunner.AssertEqual(version, field.Version, "a faded grid rests again");
        });

        TestRunner.Run("OceanFoamField preserves world space on negative rebase and guards non-finite cells", () =>
        {
            var field = new OceanFoamField(64, 30f);
            field.BindAnchor(1000, 500);
            float span = field.Size * field.CellMetres;
            float wx = field.OriginX + span * 0.5f;
            float wz = field.OriginZ + span * 0.5f;
            field.InjectAt(wx, wz, 0.9f, 45f);
            float before = field.Sample(wx, wz);
            double step = field.GridAnchorSize;
            field.BindAnchor(1000 - step, 500 - step);
            float after = field.Sample(wx, wz);
            TestRunner.Assert(before > 0.2f, $"source patch present before negative rebase ({before:F3})");
            TestRunner.Assert(Math.Abs(after - before) < 0.05f, $"negative rebase preserves foam ({before:F3} -> {after:F3})");

            // Corrupt internal cells directly to verify CopyTo(byte[]), Sample, and InjectCell sanitize non-finite values.
            var cellsField = typeof(OceanFoamField).GetField("_cells", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            TestRunner.Assert(cellsField != null, "_cells field exists for corruption check");
            float[] rawCells = (float[])cellsField.GetValue(field);
            rawCells[0] = float.NaN;
            rawCells[1] = float.PositiveInfinity;
            rawCells[2] = -1f;
            rawCells[3] = 2f;
            var bytes = new byte[field.CellCount];
            field.CopyTo(bytes);
            TestRunner.AssertEqual(0, bytes[0], "NaN copies to 0");
            TestRunner.AssertEqual(0, bytes[1], "Inf copies to 0");
            TestRunner.AssertEqual(0, bytes[2], "negative clamps to 0");
            TestRunner.AssertEqual(255, bytes[3], "oversized clamps to 255");
            field.InjectCell(0, 0, 0.5f);
            TestRunner.AssertNear(0.5f, field.Get(0, 0), 1e-5f, "InjectCell recovers corrupted NaN cell");
            TestRunner.AssertFinite(field.Sample(field.OriginX, field.OriginZ), "Sample stays finite near corrupted cells");
        });

        TestRunner.EndSuite();
    }

    private static float CentroidX(OceanFoamField field)
    {
        double sum = 0.0, weight = 0.0;
        for (int z = 0; z < field.Size; z++)
        {
            for (int x = 0; x < field.Size; x++)
            {
                float value = field.Get(x, z);
                if (value <= 0f) continue;
                field.CellCenterWorld(x, z, out float wx, out _);
                sum += wx * value;
                weight += value;
            }
        }
        return weight > 0.0 ? (float)(sum / weight) : 0f;
    }
}
