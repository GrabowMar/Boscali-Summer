using System;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FeaturePerfStabilityTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Feature Performance & Stability (WeatherField, GroundGlidePolicy, WarNetPayloadPolicy)");

        TestRunner.Run("CellCache.Release clears retained chunk arrays and WeatherField reduced slots match full parity", () =>
        {
            var cache = new CellCache<CumulusGroup>(128);
            CumulusGroup[] buf = cache.Reserve(1, 2, 4);
            buf[0].Gx = 1;
            buf[0].Gz = 2;
            cache.Commit(1, 2, 1);
            TestRunner.Assert(cache.TryGet(1, 2, out _, out int count) && count == 1, "entry cached before Release");

            cache.Release();
            TestRunner.Assert(!cache.TryGet(1, 2, out _, out _), "entry evicted after Release");

            var key = new WeatherKey(91u, 0f, dynamic: true, skyPin: 44);
            var full = new WeatherField(8192, 8192);
            var compact = new WeatherField(256, 128);
            full.Build(key, 120f, 60000f, 60000f, 15f, moving: true);
            compact.Build(key, 120f, 60000f, 60000f, 15f, moving: true);

            for (int iz = -4; iz <= 4; iz++)
            {
                for (int ix = -4; ix <= 4; ix++)
                {
                    float x = ix * 11000f;
                    float z = iz * 11000f;
                    WeatherPoint a = full.Sample(x, z);
                    WeatherPoint b = compact.Sample(x, z);
                    TestRunner.AssertNear(a.RainRate, b.RainRate, 0f, $"RainRate parity ({ix},{iz})");
                    TestRunner.AssertNear(a.LowCover, b.LowCover, 0f, $"LowCover parity ({ix},{iz})");
                    TestRunner.AssertNear(a.CloudBase, b.CloudBase, 0f, $"CloudBase parity ({ix},{iz})");
                    TestRunner.AssertNear(a.WindX, b.WindX, 0f, $"WindX parity ({ix},{iz})");
                    TestRunner.AssertNear(a.WindZ, b.WindZ, 0f, $"WindZ parity ({ix},{iz})");
                }
            }

            float[] fx = new float[4], fz = new float[4], fr = new float[4], fs = new float[4];
            float[] cx = new float[4], cz = new float[4], cr = new float[4], cs = new float[4];
            int fn = full.FillNearestStormCores(0f, 0f, 80000f, fx, fz, fr, fs, 4);
            int cn = compact.FillNearestStormCores(0f, 0f, 80000f, cx, cz, cr, cs, 4);
            TestRunner.AssertEqual(fn, cn, "storm core count matches");
            for (int i = 0; i < fn; i++)
            {
                TestRunner.AssertNear(fx[i], cx[i], 0f, $"core {i} x");
                TestRunner.AssertNear(fz[i], cz[i], 0f, $"core {i} z");
                TestRunner.AssertNear(fr[i], cr[i], 0f, $"core {i} ring");
                TestRunner.AssertNear(fs[i], cs[i], 0f, $"core {i} strength");
            }

            compact.ReleaseCache();
            compact.Build(key, 120f, 60000f, 60000f, 15f, moving: true);
            WeatherPoint rebuilt = compact.Sample(0f, 0f);
            WeatherPoint expected = full.Sample(0f, 0f);
            TestRunner.AssertNear(expected.RainRate, rebuilt.RainRate, 0f, "sample matches after ReleaseCache + rebuild");
        });

        TestRunner.Run("GroundGlidePolicy.SafeStepInterval stays positive, finite, and respects fixed step floor", () =>
        {
            TestRunner.AssertNear(0.2f, GroundGlidePolicy.SafeStepInterval(GroundGlidePolicy.NearIntervalS, 0.02f), 1e-6f, "normal near step");
            TestRunner.AssertNear(0.4f, GroundGlidePolicy.SafeStepInterval(GroundGlidePolicy.DeepIntervalS, 0.02f), 1e-6f, "normal deep step");
            TestRunner.AssertNear(0.05f, GroundGlidePolicy.SafeStepInterval(0.01f, 0.05f), 1e-6f, "clamps up to fixedDt");
            TestRunner.AssertNear(0.02f, GroundGlidePolicy.SafeStepInterval(0f, 0f), 1e-6f, "zero interval & dt falls back to 0.02s");
            TestRunner.AssertNear(0.02f, GroundGlidePolicy.SafeStepInterval(-1f, float.NaN), 1e-6f, "negative/NaN falls back safely");
            TestRunner.AssertNear(0.2f, GroundGlidePolicy.SafeStepInterval(float.PositiveInfinity, 0.02f), 1e-6f, "Inf target uses near interval");

            // Simulate identical 2s motion at fixed 0.02s steps regardless of render FPS.
            float speedA = 0f, speedB = 0f;
            float dt = GroundGlidePolicy.SafeStepInterval(0.02f, 0.02f);
            for (int i = 0; i < 100; i++)
            {
                speedA = GroundGlidePolicy.StepSpeed(speedA, 15f, dt);
                speedB = GroundGlidePolicy.StepSpeed(speedB, 15f, dt);
            }
            TestRunner.AssertNear(speedA, speedB, 0f, "deterministic fixed-step speed");
        });

        TestRunner.Run("WarNetPayloadPolicy guards Mirage reliable payload ceiling", () =>
        {
            TestRunner.AssertEqual(WarPayloadVerdict.Allow, WarNetPayloadPolicy.Evaluate(0), "empty allowed");
            TestRunner.AssertEqual(WarPayloadVerdict.Allow, WarNetPayloadPolicy.Evaluate(32 * 1024), "32 KB allowed");
            TestRunner.AssertEqual(WarPayloadVerdict.Allow, WarNetPayloadPolicy.Evaluate(WarNetPayloadPolicy.WarnBytes), "exact warn threshold allowed");
            TestRunner.AssertEqual(WarPayloadVerdict.Warn, WarNetPayloadPolicy.Evaluate(WarNetPayloadPolicy.WarnBytes + 1), "above warn threshold warns");
            TestRunner.AssertEqual(WarPayloadVerdict.Warn, WarNetPayloadPolicy.Evaluate(WarNetPayloadPolicy.MaxBytes), "exact max threshold warns");
            TestRunner.AssertEqual(WarPayloadVerdict.Refuse, WarNetPayloadPolicy.Evaluate(WarNetPayloadPolicy.MaxBytes + 1), "above max threshold refused");
            TestRunner.AssertEqual(WarPayloadVerdict.Refuse, WarNetPayloadPolicy.Evaluate(-1), "negative size refused");
        });

        TestRunner.Run("CloudCacheBudget.StartLevel preserves full depth on Default and halves depth on reduced RT scale", () =>
        {
            TestRunner.AssertEqual(0, CloudCacheBudget.StartLevel(1.0f), "default full scale");
            TestRunner.AssertEqual(0, CloudCacheBudget.StartLevel(0.99f), "threshold full scale");
            TestRunner.AssertEqual(0, CloudCacheBudget.StartLevel(float.NaN), "NaN falls back to full");
            TestRunner.AssertEqual(0, CloudCacheBudget.StartLevel(float.PositiveInfinity), "Inf falls back to full");
            TestRunner.AssertEqual(1, CloudCacheBudget.StartLevel(0.98f), "just below threshold reduces depth");
            TestRunner.AssertEqual(1, CloudCacheBudget.StartLevel(0.5f), "FAST half scale reduces depth");
            TestRunner.AssertEqual(1, CloudCacheBudget.StartLevel(0f), "zero scale reduces depth");
        });

        TestRunner.Run("StanceDoctrine.FillAxes matches Axes output without allocating and ignores short buffers", () =>
        {
            WingDoctrine[] samples = { WingDoctrine.Reserve, WingDoctrine.Escort, WingDoctrine.Sweep };
            var buf = new byte[Stance.AxisCount];
            foreach (WingDoctrine d in samples)
            {
                byte[] expected = StanceDoctrine.Axes(d);
                StanceDoctrine.FillAxes(d, buf);
                for (int i = 0; i < Stance.AxisCount; i++)
                    TestRunner.AssertEqual(expected[i], buf[i], $"axis {i} matches");
            }
            StanceDoctrine.FillAxes(WingDoctrine.Sweep, null);
            StanceDoctrine.FillAxes(WingDoctrine.Sweep, new byte[1]);
        });

        TestRunner.Run("OceanAttachPolicy skips non-playable states to prevent MainMenu double-attach", () =>
        {
            TestRunner.Assert(OceanAttachPolicy.CanAttach(false, false, false, false), "SinglePlayer/Multiplayer/Editor allowed");
            TestRunner.Assert(!OceanAttachPolicy.CanAttach(true, false, false, false), "Encyclopedia blocked");
            TestRunner.Assert(!OceanAttachPolicy.CanAttach(false, true, false, false), "Menu blocked");
            TestRunner.Assert(!OceanAttachPolicy.CanAttach(false, false, true, false), "Uninitialized blocked");
            TestRunner.Assert(!OceanAttachPolicy.CanAttach(false, false, false, true), "ServerWaiting blocked");
        });

        TestRunner.Run("TreeImpostorViews.AtlasCellSize keeps 128 on Default and drops to 64 on reduced RT budget", () =>
        {
            TestRunner.AssertEqual(TreeImpostorViews.FullCell, TreeImpostorViews.AtlasCellSize(1.0f), "default full atlas");
            TestRunner.AssertEqual(TreeImpostorViews.FullCell, TreeImpostorViews.AtlasCellSize(0.99f), "threshold full atlas");
            TestRunner.AssertEqual(TreeImpostorViews.FullCell, TreeImpostorViews.AtlasCellSize(float.NaN), "NaN falls back to full");
            TestRunner.AssertEqual(TreeImpostorViews.FullCell, TreeImpostorViews.AtlasCellSize(float.PositiveInfinity), "Inf falls back to full");
            TestRunner.AssertEqual(TreeImpostorViews.ReducedCell, TreeImpostorViews.AtlasCellSize(0.5f), "FAST reduced atlas");
            TestRunner.AssertEqual(TreeImpostorViews.ReducedCell, TreeImpostorViews.AtlasCellSize(0f), "zero scale reduced atlas");
        });

        TestRunner.EndSuite();
    }
}
