using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class OceanDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Ocean Domain (spectrum, memory, clock, sampler)");

        TestRunner.Run("InitialPhase is deterministic, distinct, and stays in [0, 2pi)", () =>
        {
            for (int wave = -2; wave < 24; wave++)
            {
                float a = OceanSpectrum.InitialPhase(wave);
                float b = OceanSpectrum.InitialPhase(wave);
                TestRunner.AssertEqual(a, b, $"wave {wave} deterministic");
                TestRunner.AssertFinite(a, $"wave {wave} phase finite");
                TestRunner.Assert(a >= 0f && a < 6.2831855f, $"wave {wave} phase inside range ({a})");
            }
            TestRunner.Assert(
                MathF.Abs(OceanSpectrum.InitialPhase(0) - OceanSpectrum.InitialPhase(1)) > 1e-6f,
                "adjacent waves get distinct phases");
            TestRunner.Assert(
                MathF.Abs(OceanSpectrum.InitialPhase(3, 0x5EA5u) - OceanSpectrum.InitialPhase(3, 0x1234u)) > 1e-4f,
                "seed changes phase");
        });

        TestRunner.Run("TmaFactor follows the Kitaigorodskii depth regimes and guards bad input", () =>
        {
            // depth = g makes sqrt(depth / g) = 1, so omega_h = omega.
            TestRunner.AssertNear(0.125f, OceanSpectrum.TmaFactor(0.5, 9.81), 1e-4f, "omega_h = 0.5");
            TestRunner.AssertNear(0.5f, OceanSpectrum.TmaFactor(1.0, 9.81), 1e-4f, "omega_h = 1 joins smoothly");
            TestRunner.AssertNear(0.875f, OceanSpectrum.TmaFactor(1.5, 9.81), 1e-4f, "omega_h = 1.5");
            TestRunner.AssertNear(1f, OceanSpectrum.TmaFactor(3.0, 9.81), 1e-4f, "omega_h > 2 is deep");
            TestRunner.Assert(OceanSpectrum.TmaFactor(1.0, 5.0) < OceanSpectrum.TmaFactor(1.0, 1000.0), "shallow water damps low frequency");
            TestRunner.AssertNear(1f, OceanSpectrum.TmaFactor(1.0, double.PositiveInfinity), 1e-6f, "infinite depth");
            TestRunner.AssertNear(1f, OceanSpectrum.TmaFactor(1.0, 1e9), 1e-6f, "very deep water");
            TestRunner.AssertNear(1f, OceanSpectrum.TmaFactor(double.NaN, 10.0), 1e-6f, "NaN omega");
            TestRunner.AssertNear(1f, OceanSpectrum.TmaFactor(1.0, double.NaN), 1e-6f, "NaN depth");
            foreach (double omega in new[] { -2.0, 0.0, 0.001, 1.0, 5.0 })
                foreach (double depth in new[] { -1.0, 0.0, 0.01, 3.0, 100.0, double.PositiveInfinity })
                {
                    float f = OceanSpectrum.TmaFactor(omega, depth);
                    TestRunner.AssertFinite(f, $"Tma({omega},{depth}) finite");
                    TestRunner.Assert(f >= 0f && f <= 1f, $"Tma({omega},{depth}) clamped ({f})");
                }
        });

        TestRunner.Run("OmegaForWavelength matches deep and finite-depth dispersion", () =>
        {
            double expectedDeep = Math.Sqrt(9.81 * 2.0 * Math.PI / 320.0);
            TestRunner.AssertNear((float)expectedDeep, (float)OceanSpectrum.OmegaForWavelength(320.0), 1e-4f, "deep 320 m");
            TestRunner.AssertNear((float)expectedDeep, (float)OceanSpectrum.OmegaForWavelength(320.0, 1e9), 1e-4f, "very deep");
            const double depth = 20.0;
            double k = 2.0 * Math.PI / 320.0;
            double expectedFinite = Math.Sqrt(9.81 * k * Math.Tanh(k * depth));
            TestRunner.AssertNear((float)expectedFinite, (float)OceanSpectrum.OmegaForWavelength(320.0, depth), 1e-4f, "finite 20 m");
            TestRunner.Assert(OceanSpectrum.OmegaForWavelength(320.0, depth) < expectedDeep, "finite depth slows long waves");
            TestRunner.Assert(OceanSpectrum.OmegaForWavelength(320.0, double.NaN) > 0.0, "NaN depth falls back to deep");
            TestRunner.AssertEqual(0.0, OceanSpectrum.OmegaForWavelength(0.0), "zero wavelength guarded");
            TestRunner.AssertEqual(0.0, OceanSpectrum.OmegaForWavelength(-5.0), "negative wavelength guarded");
            TestRunner.AssertEqual(0.0, OceanSpectrum.OmegaForWavelength(double.NaN), "NaN wavelength guarded");
            TestRunner.AssertEqual(0.0, OceanSpectrum.OmegaForWavelength(double.PositiveInfinity), "infinite wavelength guarded");
        });

        TestRunner.Run("DonelanBannerSpreading is symmetric, positive, finite, and integrates to one", () =>
        {
            const int steps = 1440;
            double step = 2.0 * Math.PI / steps;
            foreach (double ratio in new[] { 0.4, 1.0, 1.4, 2.5, 8.0 })
            {
                double omega = ratio;
                double peak = 1.0;
                double integral = 0.0;
                for (int i = 0; i < steps; i++)
                {
                    double theta = -Math.PI + (i + 0.5) * step;
                    double d = OceanSpectrum.DonelanBannerSpreading(omega, peak, theta);
                    TestRunner.Assert(double.IsFinite(d) && d > 0.0, $"ratio {ratio} spread positive finite");
                    integral += d * step;
                }
                TestRunner.AssertNear(1f, (float)integral, 2e-3f, $"ratio {ratio} normalized");
                double pos = OceanSpectrum.DonelanBannerSpreading(omega, peak, 0.6);
                double neg = OceanSpectrum.DonelanBannerSpreading(omega, peak, -0.6);
                TestRunner.AssertNear((float)pos, (float)neg, 1e-6f, $"ratio {ratio} symmetric");
                double peakValue = OceanSpectrum.DonelanBannerSpreading(omega, peak, 0.0);
                double tail = OceanSpectrum.DonelanBannerSpreading(omega, peak, 2.8);
                TestRunner.Assert(peakValue > tail, $"ratio {ratio} peaks along wind");
            }
            TestRunner.AssertFinite((float)OceanSpectrum.DonelanBannerSpreading(double.NaN, 1.0, 0.0), "NaN omega");
            TestRunner.AssertFinite((float)OceanSpectrum.DonelanBannerSpreading(1.0, 0.0, 0.0), "zero peak");
            TestRunner.AssertFinite((float)OceanSpectrum.DonelanBannerSpreading(1.0, 1.0, double.NaN), "NaN theta");
            TestRunner.AssertFinite((float)OceanSpectrum.DonelanBannerSpreading(1e12, 1.0, 0.0), "huge ratio");
            TestRunner.AssertFinite((float)OceanSpectrum.DonelanBannerSpreading(1e-12, 1.0, 0.0), "tiny ratio");
        });

        TestRunner.Run("DirectionalWeight is normalized and peaks along the wind", () =>
        {
            float aligned = OceanSpectrum.DirectionalWeight(30f, 30f, 10f, 60.0);
            float wrapped = OceanSpectrum.DirectionalWeight(30f, 390f, 10f, 60.0);
            float side = OceanSpectrum.DirectionalWeight(120f, 30f, 10f, 60.0);
            float opposite = OceanSpectrum.DirectionalWeight(210f, 30f, 10f, 60.0);
            TestRunner.AssertNear(1f, aligned, 1e-4f, "aligned with wind");
            TestRunner.AssertNear(aligned, wrapped, 1e-4f, "wrapped angles");
            TestRunner.Assert(side > 0f && side < aligned, $"side weight decays ({side})");
            TestRunner.Assert(opposite > 0f && opposite < side, $"opposite weight smallest ({opposite})");
            TestRunner.AssertNear(1f, OceanSpectrum.DirectionalWeight(float.NaN, 0f, 10f, 60.0), 1e-6f, "bad direction falls back neutral");
            TestRunner.AssertNear(1f, OceanSpectrum.DirectionalWeight(0f, 0f, 10f, 0.0), 1e-6f, "bad wavelength falls back neutral");
        });

        TestRunner.Run("OceanSpectrum.Fill enforces calm swell floor and calm sea range", () =>
        {
            float[] amps = new float[OceanSpectrum.WaveCount];
            foreach (float wind in new[] { 0f, 0.5f, 1f, 2f, 2.5f })
            {
                OceanSpectrum.Fill(wind, amps);
                float hs = SignificantHeight(amps);
                TestRunner.Assert(hs >= 0.65f && hs <= 0.75f, $"wind {wind} keeps SwellHeight floor ({hs:F3})");
                for (int i = 0; i < amps.Length; i++)
                {
                    TestRunner.AssertFinite(amps[i], $"amp {i} finite");
                    TestRunner.Assert(amps[i] >= 0f, $"amp {i} non-negative");
                }
            }
            OceanSpectrum.Fill(3.5f, amps);
            float calmHs = SignificantHeight(amps);
            TestRunner.Assert(calmHs >= 0.5f && calmHs <= 1.2f, $"calm 3.5 m/s stays serene ({calmHs:F3})");
        });

        TestRunner.Run("OceanSpectrum.Fill is monotonic, hits mid-wind and storm height targets", () =>
        {
            float[] amps = new float[OceanSpectrum.WaveCount];
            float previous = -1f;
            for (int step = 0; step <= 70; step++)
            {
                float wind = step * 0.5f;
                OceanSpectrum.Fill(wind, amps);
                float hs = SignificantHeight(amps);
                TestRunner.AssertFinite(hs, $"wind {wind} significant height");
                TestRunner.Assert(hs >= previous - 1e-4f, $"wind {wind} monotonic ({previous:F4} -> {hs:F4})");
                if (MathF.Abs(wind - 10f) < 1e-3f)
                    TestRunner.Assert(hs >= 1.6f && hs <= 2.7f, $"10 m/s Hs in [1.6, 2.7] ({hs:F3})");
                previous = hs;
            }
            foreach (float wind in new[] { 33f, 34f, 35f })
            {
                OceanSpectrum.Fill(wind, amps);
                float hs = SignificantHeight(amps);
                TestRunner.AssertNear(SeaState.HeightCap, hs, 0.01f, $"wind {wind} caps at HeightCap");
            }
        });

        TestRunner.Run("OceanSpectrum.Fill respects shallow water and sanitizes bad inputs", () =>
        {
            float[] deep = new float[OceanSpectrum.WaveCount];
            float[] shallow = new float[OceanSpectrum.WaveCount];
            float[] fallback = new float[OceanSpectrum.WaveCount];
            OceanSpectrum.Fill(20f, deep);
            OceanSpectrum.Fill(20f, shallow, 5f);
            float deepHs = SignificantHeight(deep);
            float shallowHs = SignificantHeight(shallow);
            TestRunner.AssertFinite(shallowHs, "shallow height finite");
            TestRunner.Assert(shallowHs > 0f && shallowHs < deepHs, $"shallow water reduces waves ({shallowHs:F2} < {deepHs:F2})");

            OceanSpectrum.Fill(10f, fallback, float.NaN);
            float[] reference = new float[OceanSpectrum.WaveCount];
            OceanSpectrum.Fill(10f, reference);
            for (int i = 0; i < reference.Length; i++)
                TestRunner.AssertNear(reference[i], fallback[i], 1e-5f, $"NaN depth fallback band {i}");

            OceanSpectrum.Fill(10f, fallback, -5f, float.NaN);
            for (int i = 0; i < reference.Length; i++)
                TestRunner.AssertNear(reference[i], fallback[i], 1e-5f, $"negative depth / NaN fetch fallback band {i}");

            OceanSpectrum.Fill(float.NaN, fallback);
            float nanHs = SignificantHeight(fallback);
            OceanSpectrum.Fill(-4f, fallback);
            float negativeHs = SignificantHeight(fallback);
            OceanSpectrum.Fill(0f, reference);
            float calmHs = SignificantHeight(reference);
            TestRunner.AssertNear(calmHs, nanHs, 0.01f, "NaN wind falls back to calm");
            TestRunner.AssertNear(calmHs, negativeHs, 0.01f, "negative wind falls back to calm");

            OceanSpectrum.Fill(float.PositiveInfinity, fallback);
            float infHs = SignificantHeight(fallback);
            TestRunner.AssertFinite(infHs, "infinite wind finite");
            TestRunner.AssertNear(SeaState.HeightCap, infHs, 0.01f, "infinite wind caps at HeightCap");

            OceanSpectrum.Fill(10f, null);
            float[] shortArray = new float[4];
            OceanSpectrum.Fill(10f, shortArray);
            for (int i = 0; i < shortArray.Length; i++) TestRunner.AssertFinite(shortArray[i], $"short array band {i}");
            OceanSpectrum.Fill(10f, new float[0]);
        });

        TestRunner.Run("OceanSwellMemory snap copies targets and fits wave age", () =>
        {
            var memory = new OceanSwellMemory();
            TestRunner.Assert(!memory.Initialized, "fresh memory is uninitialized");
            TestRunner.AssertNear(0f, memory.WaveAge, 1e-6f, "fresh wave age");

            float[] amps = new float[OceanSwellMemory.WaveCount];
            float[] dirs = new float[OceanSwellMemory.WaveCount];
            for (int i = 0; i < amps.Length; i++)
            {
                amps[i] = 0.2f + 0.1f * i;
                dirs[i] = -80f + 11f * i;
            }
            memory.Snap(amps, dirs, 14f);
            TestRunner.Assert(memory.Initialized, "snap initializes");
            TestRunner.AssertNear(0.5f, memory.WaveAge, 1e-5f, "14 m/s is half wave age");
            for (int i = 0; i < amps.Length; i++)
            {
                TestRunner.AssertNear(amps[i], memory.Amplitudes[i], 1e-6f, $"amplitude copied {i}");
                TestRunner.AssertNear(dirs[i], memory.DirectionsDeg[i], 1e-6f, $"direction copied {i}");
            }
            amps[0] = 99f;
            dirs[0] = 123f;
            TestRunner.AssertNear(0.2f, memory.Amplitudes[0], 1e-6f, "snap does not alias targets");
            TestRunner.AssertNear(-80f, memory.DirectionsDeg[0], 1e-6f, "directions not aliased");

            memory.Snap(amps, dirs, 100f);
            TestRunner.AssertNear(1f, memory.WaveAge, 1e-5f, "high wind clamps wave age to 1");
            memory.Snap(amps, dirs, -3f);
            TestRunner.AssertNear(0f, memory.WaveAge, 1e-5f, "negative wind clamps wave age to 0");
            memory.Snap(new[] { float.NaN, -2f, float.PositiveInfinity }, new[] { float.NaN, 15f }, float.NaN);
            TestRunner.Assert(memory.Initialized, "sanitized snap still initialized");
            TestRunner.AssertNear(0f, memory.WaveAge, 1e-5f, "NaN wind age 0");
            for (int i = 0; i < OceanSwellMemory.WaveCount; i++)
            {
                TestRunner.AssertFinite(memory.Amplitudes[i], $"sanitized amp {i}");
                TestRunner.Assert(memory.Amplitudes[i] >= 0f, $"sanitized amp {i} non-negative");
                TestRunner.AssertFinite(memory.DirectionsDeg[i], $"sanitized dir {i}");
            }
            memory.Reset();
            TestRunner.Assert(!memory.Initialized, "reset clears initialized");
            TestRunner.AssertNear(0f, memory.WaveAge, 1e-6f, "reset clears wave age");
            for (int i = 0; i < OceanSwellMemory.WaveCount; i++)
            {
                TestRunner.AssertNear(0f, memory.Amplitudes[i], 1e-6f, $"reset amp {i}");
                TestRunner.AssertNear(0f, memory.DirectionsDeg[i], 1e-6f, $"reset dir {i}");
            }
        });

        TestRunner.Run("OceanSwellMemory lingers after storm targets drop", () =>
        {
            float[] stormAmps = new float[OceanSwellMemory.WaveCount];
            float[] calmAmps = new float[OceanSwellMemory.WaveCount];
            OceanSpectrum.Fill(34f, stormAmps);
            OceanSpectrum.Fill(3.5f, calmAmps);
            float[] stormDirs = new float[OceanSwellMemory.WaveCount];
            float[] calmDirs = new float[OceanSwellMemory.WaveCount];
            for (int i = 0; i < stormDirs.Length; i++)
            {
                stormDirs[i] = -100f + 15f * i;
                calmDirs[i] = 0f;
            }
            float calmHs = SignificantHeight(calmAmps);
            var memory = new OceanSwellMemory();
            memory.Snap(stormAmps, stormDirs, 34f);
            float stormHs = SignificantHeight(memory.Amplitudes);
            TestRunner.AssertNear(1f, memory.WaveAge, 1e-5f, "storm wave age");

            for (int i = 0; i < 100; i++) memory.Advance(calmAmps, calmDirs, 3.5f, 0.1f); // 10 s
            float after10 = SignificantHeight(memory.Amplitudes);
            TestRunner.Assert(after10 > calmHs * 2f, $"sea stays rough shortly after storm ({after10:F2} vs calm {calmHs:F2})");
            TestRunner.Assert(after10 > stormHs * 0.7f, $"most storm energy lingers 10 s ({after10:F2} vs {stormHs:F2})");
            TestRunner.Assert(memory.WaveAge < 1f && memory.WaveAge > 0.85f, $"wave age eases slowly ({memory.WaveAge:F3})");

            float swellRetain = memory.Amplitudes[0] / stormAmps[0];
            float windSeaRetain = memory.Amplitudes[15] / stormAmps[15];
            TestRunner.Assert(swellRetain > 0.9f, $"swell band barely decays 10 s ({swellRetain:F3})");
            TestRunner.Assert(windSeaRetain < swellRetain - 0.05f, $"short wind sea decays faster than swell ({windSeaRetain:F3} vs {swellRetain:F3})");

            float swellTurn = MathF.Abs(Scalar.Wrap180(memory.DirectionsDeg[0] - stormDirs[0]));
            float windTurn = MathF.Abs(Scalar.Wrap180(memory.DirectionsDeg[12] - stormDirs[12]));
            TestRunner.Assert(swellTurn <= 0.5f * 1.05f && swellTurn > 0f, $"swell turns slowly ({swellTurn:F3} deg)");
            TestRunner.Assert(windTurn > 4.5f && windTurn <= 5.0f * 1.05f, $"wind sea turns near 0.5 deg/s ({windTurn:F3} deg)");

            for (int i = 0; i < 400; i++) memory.Advance(calmAmps, calmDirs, 3.5f, 0.25f); // another 100 s
            float after110 = SignificantHeight(memory.Amplitudes);
            TestRunner.Assert(after110 < after10, $"sea keeps subsiding ({after110:F2} < {after10:F2})");
            TestRunner.Assert(after110 > calmHs, $"lingering swell keeps sea above calm target ({after110:F2} > {calmHs:F2})");
            for (int i = 0; i < memory.Amplitudes.Length; i++)
            {
                TestRunner.AssertFinite(memory.Amplitudes[i], $"memory amp {i} finite");
                TestRunner.Assert(memory.Amplitudes[i] >= 0f, $"memory amp {i} non-negative");
            }
        });

        TestRunner.Run("OceanSwellMemory clamps dt, wraps direction, and recovers from non-finite values", () =>
        {
            float[] amps = new float[OceanSwellMemory.WaveCount];
            float[] dirs = new float[OceanSwellMemory.WaveCount];
            for (int i = 0; i < amps.Length; i++) amps[i] = 1f;
            for (int i = 0; i < dirs.Length; i++) dirs[i] = 10f;
            float[] calmAmps = new float[OceanSwellMemory.WaveCount];
            float[] calmDirs = new float[OceanSwellMemory.WaveCount];

            var uninitialized = new OceanSwellMemory();
            uninitialized.Advance(amps, dirs, 14f, 0.1f);
            TestRunner.Assert(uninitialized.Initialized, "advance on uninitialized snaps");
            TestRunner.AssertNear(1f, uninitialized.Amplitudes[5], 1e-6f, "snap target amplitude");
            TestRunner.AssertNear(0.5f, uninitialized.WaveAge, 1e-5f, "snap wave age");

            var clamped = new OceanSwellMemory();
            var exact = new OceanSwellMemory();
            clamped.Snap(amps, dirs, 34f);
            exact.Snap(amps, dirs, 34f);
            clamped.Advance(calmAmps, calmDirs, 3.5f, 10f);
            exact.Advance(calmAmps, calmDirs, 3.5f, 0.25f);
            TestRunner.AssertNear(exact.Amplitudes[7], clamped.Amplitudes[7], 1e-6f, "dt clamps to 0.25");
            TestRunner.AssertNear(exact.WaveAge, clamped.WaveAge, 1e-6f, "wave age dt clamp");
            TestRunner.AssertNear(exact.DirectionsDeg[10], clamped.DirectionsDeg[10], 1e-4f, "direction dt clamp");

            float before = clamped.Amplitudes[7];
            clamped.Advance(calmAmps, calmDirs, 3.5f, -1f);
            TestRunner.AssertNear(before, clamped.Amplitudes[7], 1e-7f, "negative dt clamps to no change");
            clamped.Advance(calmAmps, calmDirs, 3.5f, 0f);
            TestRunner.AssertNear(before, clamped.Amplitudes[7], 1e-7f, "zero dt does nothing");
            clamped.Advance(calmAmps, calmDirs, 3.5f, float.NaN);
            for (int i = 0; i < clamped.Amplitudes.Length; i++)
                TestRunner.AssertNear(calmAmps[i], clamped.Amplitudes[i], 1e-6f, $"NaN dt snaps band {i}");
            TestRunner.AssertNear(0.125f, clamped.WaveAge, 1e-5f, "NaN dt snaps wave age");

            clamped.Amplitudes[3] = float.NaN;
            clamped.DirectionsDeg[3] = float.PositiveInfinity;
            clamped.Advance(calmAmps, calmDirs, 3.5f, 0.1f);
            TestRunner.AssertFinite(clamped.Amplitudes[3], "NaN amplitude recovers");
            TestRunner.AssertFinite(clamped.DirectionsDeg[3], "infinite direction recovers");

            var wrap = new OceanSwellMemory();
            float[] startDirs = new float[OceanSwellMemory.WaveCount];
            float[] endDirs = new float[OceanSwellMemory.WaveCount];
            startDirs[8] = 179f;
            endDirs[8] = -179f;
            wrap.Snap(amps, startDirs, 20f);
            for (int i = 0; i < 20; i++) wrap.Advance(amps, endDirs, 20f, 0.25f);
            float wrapDiff = Scalar.Wrap180(wrap.DirectionsDeg[8] - (-179f));
            TestRunner.AssertNear(0f, wrapDiff, 0.05f, "direction crosses the +-180 seam");
        });

        TestRunner.Run("OceanClock starts at zero, clamps delta, and continues past 1000 s", () =>
        {
            var clock = new OceanClock();
            TestRunner.Assert(!clock.Started, "fresh clock not started");
            TestRunner.AssertEqual(0.0, clock.Now, "fresh clock now");
            TestRunner.AssertNear(0f, clock.Advance(100.0), 1e-7f, "first call returns 0");
            TestRunner.Assert(clock.Started, "first call starts clock");
            TestRunner.AssertEqual(100.0, clock.Now, "now recorded");
            TestRunner.AssertNear(0.05f, clock.Advance(100.05), 1e-4f, "ordinary delta");
            TestRunner.AssertNear(0.1f, clock.Advance(100.5), 1e-5f, "large delta clamped");
            TestRunner.AssertNear(0f, clock.Advance(100.5), 1e-7f, "repeated time returns 0");
            TestRunner.AssertNear(0f, clock.Advance(50.0), 1e-7f, "backwards time returns 0");
            TestRunner.AssertEqual(50.0, clock.Now, "backwards resets now");
            TestRunner.AssertNear(0.04f, clock.Advance(50.04), 1e-4f, "continues after rewind");

            clock.Reset(999.95);
            TestRunner.Assert(!clock.Started, "reset un-starts clock");
            TestRunner.AssertEqual(999.95, clock.Now, "reset sets now");
            TestRunner.AssertNear(0f, clock.Advance(999.95), 1e-7f, "first call after reset");
            TestRunner.AssertNear(0.1f, clock.Advance(1000.05), 1e-5f, "crosses 1000 s without wrap");
            TestRunner.AssertNear(0.05f, clock.Advance(1000.10), 1e-5f, "continuous after 1000 s");

            TestRunner.AssertNear(0f, clock.Advance(double.NaN), 1e-7f, "NaN now ignored");
            TestRunner.AssertNear(0.02f, clock.Advance(1000.12, float.NaN), 1e-4f, "NaN maxDelta falls back to default");
            clock.Reset(double.PositiveInfinity);
            TestRunner.AssertEqual(0.0, clock.Now, "non-finite reset now is zero");
            clock.Reset(12.5);
            TestRunner.Assert(!clock.Started, "second reset un-starts");
            TestRunner.AssertNear(0f, clock.Advance(12.7), 1e-7f, "first call anchors after reset");
            TestRunner.AssertEqual(12.7, clock.Now, "anchored at first call time");
        });

        TestRunner.Run("OceanWaveField matches a single Gerstner wave analytically", () =>
        {
            const double length = 20.0;
            double k = 2.0 * Math.PI / length;
            const double phase = 0.4;
            var field = new OceanWaveField();
            field.SetActiveWaves(1);
            field.SetWave(0, 1f, 0f, k, length, phase, 1.2f, 2.4f, 0.3f, 0.7f);

            float x = 3.5f, z = 2.2f;
            foreach (float blend in new[] { 0f, 0.5f, 1f })
            {
                float amp = 1.2f + (2.4f - 1.2f) * blend;
                float qa = 0.3f * 1.2f + (0.7f * 2.4f - 0.3f * 1.2f) * blend;
                double theta = k * x + phase;
                field.SampleDisplacement(x, z, blend, out float dx, out float dy, out float dz);
                TestRunner.AssertNear((float)(qa * Math.Cos(theta)), dx, 1e-4f, $"dx blend {blend}");
                TestRunner.AssertNear((float)(amp * Math.Sin(theta)), dy, 1e-4f, $"dy blend {blend}");
                TestRunner.AssertNear(0f, dz, 1e-4f, $"dz blend {blend}");
                TestRunner.AssertNear(dy, field.SampleHeight(x, z, blend), 1e-5f, $"height blend {blend}");
            }
            field.SampleDisplacement(x, z, -1f, out float dx0, out float dy0, out float dz0);
            TestRunner.AssertNear((float)(0.3 * 1.2 * Math.Cos(k * x + phase)), dx0, 1e-4f, "negative blend clamps to 0");
            TestRunner.AssertNear((float)(1.2 * Math.Sin(k * x + phase)), dy0, 1e-4f, "negative blend height");
            field.SampleDisplacement(x, z, 2f, out float dx1, out float dy1, out _);
            TestRunner.AssertNear((float)(0.7 * 2.4 * Math.Cos(k * x + phase)), dx1, 1e-4f, "blend > 1 clamps");
            TestRunner.AssertNear((float)(2.4 * Math.Sin(k * x + phase)), dy1, 1e-4f, "blend > 1 height");
            field.SampleDisplacement(x, z, float.NaN, out float dxN, out float dyN, out float dzN);
            TestRunner.AssertNear(dx0, dxN, 1e-5f, "NaN blend finite default");
            TestRunner.AssertFinite(dyN, "NaN blend height finite");
            TestRunner.AssertFinite(dzN, "NaN blend dz finite");
        });

        TestRunner.Run("OceanWaveField surface slope and cofactor normal match analytic", () =>
        {
            const double length = 20.0;
            double k = 2.0 * Math.PI / length;
            const double phase = 0.4;
            var field = new OceanWaveField();
            field.SetActiveWaves(1);
            field.SetWave(0, 1f, 0f, k, length, phase, 1.2f, 2.4f, 0.3f, 0.7f);
            float x = 2f, z = 0f;
            double theta = k * x + phase;
            double s = Math.Sin(theta), c = Math.Cos(theta);
            double amp = 1.2, q = 0.3;
            double sx = k * amp * c;
            double jxx = 1.0 - k * q * amp * s;
            double denom = Math.Max(jxx, 0.05);
            double slopeX = sx / denom;
            double len = Math.Sqrt(slopeX * slopeX + 1.0);
            field.SampleSurface(x, z, 0f, out float height, out float gotSx, out float gotSz,
                out float nx, out float ny, out float nz);
            TestRunner.AssertNear((float)(amp * s), height, 1e-4f, "height");
            TestRunner.AssertNear((float)slopeX, gotSx, 1e-4f, "slopeX");
            TestRunner.AssertNear(0f, gotSz, 1e-4f, "slopeZ");
            TestRunner.AssertNear((float)(-slopeX / len), nx, 1e-4f, "normal x");
            TestRunner.AssertNear((float)(1.0 / len), ny, 1e-4f, "normal y");
            TestRunner.AssertNear(0f, nz, 1e-4f, "normal z");

            // Zero choppiness reduces to the plain height-field derivative.
            field.SetWave(0, 1f, 0f, k, length, phase, 1.2f, 1.2f, 0f, 0f);
            field.SampleSurface(x, z, 0f, out height, out gotSx, out gotSz, out float nx0, out float ny0, out float nz0);
            double derivative = k * 1.2 * c;
            double nlen = Math.Sqrt(derivative * derivative + 1.0);
            TestRunner.AssertNear((float)derivative, gotSx, 1e-4f, "invertible slope");
            TestRunner.AssertNear((float)(-derivative / nlen), nx0, 1e-4f, "invertible normal x");
            TestRunner.AssertNear((float)(1.0 / nlen), ny0, 1e-4f, "invertible normal y");
            TestRunner.AssertNear(0f, gotSz, 1e-4f, "invertible slope z");
            TestRunner.AssertNear(0f, nz0, 1e-4f, "invertible normal z");

            // Extreme choppiness hits the Jacobian clamp and still produces a finite unit normal.
            field.SetWave(0, 1f, 0f, k, length, phase, 10f, 10f, 1f, 1f);
            field.SampleSurface(0.3f, 0f, 0f, out height, out gotSx, out gotSz, out nx, out ny, out nz);
            TestRunner.AssertFinite(height, "clamped height finite");
            TestRunner.AssertFinite(gotSx, "clamped slope finite");
            TestRunner.AssertFinite(nx + ny + nz, "clamped normal finite");
            TestRunner.AssertNear(1f, MathF.Sqrt(nx * nx + ny * ny + nz * nz), 1e-4f, "clamped normal unit length");
        });

        TestRunner.Run("OceanWaveField multi-wave sampling stays finite with unit normals", () =>
        {
            var field = new OceanWaveField();
            field.SetActiveWaves(6);
            for (int i = 0; i < 6; i++)
            {
                float angle = (i * 37f - 50f) * (MathF.PI / 180f);
                double length = 160.0 * Math.Pow(0.68, i);
                double k = 2.0 * Math.PI / length;
                field.SetWave(i, MathF.Cos(angle), MathF.Sin(angle), k, length,
                    OceanSpectrum.InitialPhase(i), 0.8f - 0.09f * i, 1.6f - 0.15f * i,
                    0.35f, 0.85f);
            }
            field.SetAnchor(240.5, -180.25);
            foreach (float blend in new[] { 0f, 0.4f, 1f })
            {
                field.SampleSurface(263.2f, -171.8f, blend, out float h, out float sx, out float sz,
                    out float nx, out float ny, out float nz);
                TestRunner.AssertFinite(h, $"height finite blend {blend}");
                TestRunner.AssertFinite(sx, $"slope x finite blend {blend}");
                TestRunner.AssertFinite(sz, $"slope z finite blend {blend}");
                float length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                TestRunner.AssertNear(1f, length, 1e-4f, $"normal unit length blend {blend}");
                TestRunner.Assert(ny > 0f, $"normal points up blend {blend}");
            }
        });

        TestRunner.Run("OceanWaveField is periodic and anchor-relative", () =>
        {
            const double length = 20.0;
            double k = 2.0 * Math.PI / length;
            var field = new OceanWaveField();
            field.SetActiveWaves(1);
            field.SetWave(0, 1f, 0f, k, length, 0.4, 1.2f, 1.8f, 0.3f, 0.5f);
            float h0 = field.SampleHeight(3.5f, 2.2f, 0.5f);
            float hPeriod = field.SampleHeight(3.5f + (float)length, 2.2f, 0.5f);
            float hPeriod2 = field.SampleHeight(3.5f + (float)(2.0 * length), 2.2f, 0.5f);
            TestRunner.AssertNear(h0, hPeriod, 1e-3f, "periodic along wave direction");
            TestRunner.AssertNear(h0, hPeriod2, 1e-3f, "periodic over two lengths");
            float zShift = field.SampleHeight(3.5f, 9.2f, 0.5f);
            TestRunner.AssertNear(h0, zShift, 1e-5f, "no variation across wave crests for dirX only");

            field.SampleDisplacement(3.5f, 2.2f, 0.5f, out float dx0, out float dy0, out float dz0);
            field.SetAnchor(123.5, -77.25);
            float anchored = field.SampleHeight(123.5f + 3.5f, -77.25f + 2.2f, 0.5f);
            TestRunner.AssertNear(h0, anchored, 1e-3f, "anchor translation preserves wave phase");
            field.SampleDisplacement(123.5f + 3.5f, -77.25f + 2.2f, 0.5f, out float dxA, out float dyA, out float dzA);
            TestRunner.AssertNear(dx0, dxA, 1e-3f, "anchored dx");
            TestRunner.AssertNear(dy0, dyA, 1e-3f, "anchored dy");
            TestRunner.AssertNear(dz0, dzA, 1e-3f, "anchored dz");
        });

        TestRunner.Run("OceanWaveField.ResolvePosition round-trips choppy displacement", () =>
        {
            var field = new OceanWaveField();
            field.SetActiveWaves(2);
            float angle0 = 20f * (MathF.PI / 180f);
            float angle1 = -35f * (MathF.PI / 180f);
            double length0 = 80.0, length1 = 45.0;
            field.SetWave(0, MathF.Cos(angle0), MathF.Sin(angle0), 2.0 * Math.PI / length0, length0,
                0.3, 1.5f, 1.5f, 0.9f, 0.9f);
            field.SetWave(1, MathF.Cos(angle1), MathF.Sin(angle1), 2.0 * Math.PI / length1, length1,
                1.1, 1.2f, 1.2f, 0.9f, 0.9f);
            field.SetAnchor(120.5, -45.25);
            const float blend = 0.5f;
            float paramX = 123.4f, paramZ = -44.1f;
            field.SampleDisplacement(paramX, paramZ, blend, out float dx, out float dy, out float dz);
            float worldX = paramX + dx, worldZ = paramZ + dz;
            TestRunner.Assert(MathF.Abs(dx) + MathF.Abs(dz) > 0.05f, "wave displaces horizontally");
            bool ok = field.ResolvePosition(worldX, worldZ, blend, out float resolvedX, out float resolvedZ, out float resolvedH);
            TestRunner.Assert(ok, "inversion converges");
            TestRunner.AssertNear(paramX, resolvedX, 0.02f, "recovered param x");
            TestRunner.AssertNear(paramZ, resolvedZ, 0.02f, "recovered param z");
            TestRunner.AssertNear(dy, resolvedH, 0.02f, "recovered height matches sampled height");
            TestRunner.AssertNear(field.SampleHeight(paramX, paramZ, blend), resolvedH, 0.02f, "height matches param height");

            TestRunner.Assert(field.ResolvePosition(worldX, worldZ, blend, out _, out _, out _, 100, 5f), "iteration/damping clamps high");
            TestRunner.Assert(field.ResolvePosition(worldX, worldZ, blend, out _, out _, out _, -5, float.NaN), "iteration/damping clamps low");

            var empty = new OceanWaveField();
            TestRunner.Assert(empty.ResolvePosition(10f, 20f, 0.5f, out float ex, out float ez, out float eh), "empty field resolves");
            TestRunner.AssertNear(10f, ex, 1e-4f, "empty param x");
            TestRunner.AssertNear(20f, ez, 1e-4f, "empty param z");
            TestRunner.AssertNear(0f, eh, 1e-6f, "empty height");
        });

        TestRunner.Run("OceanWaveField handles NaN input, empty waves, Clear, and active count clamps", () =>
        {
            var field = new OceanWaveField();
            field.SampleSurface(1f, 2f, 0.5f, out float h, out float sx, out float sz,
                out float nx, out float ny, out float nz);
            TestRunner.AssertNear(0f, h, 1e-6f, "empty height");
            TestRunner.AssertNear(0f, sx + sz, 1e-6f, "empty slopes");
            TestRunner.AssertNear(0f, nx + nz, 1e-6f, "empty normal x/z");
            TestRunner.AssertNear(1f, ny, 1e-6f, "empty normal y");

            field.SetActiveWaves(1);
            field.SetWave(0, 1f, 0f, 0.2, 31.4, 0.5, 1f, 2f, 0.4f, 0.8f);
            field.SampleDisplacement(float.NaN, 0f, 0.5f, out float dx, out float dy, out float dz);
            TestRunner.AssertNear(0f, dx + dy + dz, 1e-6f, "NaN world x displacement zero");
            field.SampleSurface(0f, float.PositiveInfinity, 0.5f, out h, out sx, out sz, out nx, out ny, out nz);
            TestRunner.AssertNear(0f, h + sx + sz + nx + nz, 1e-6f, "infinite world z surface zero");
            TestRunner.AssertNear(1f, ny, 1e-6f, "infinite world z normal identity");
            TestRunner.Assert(!field.ResolvePosition(float.NaN, 0f, 0.5f, out _, out _, out _), "NaN world resolve false");
            TestRunner.Assert(!field.ResolvePosition(0f, float.PositiveInfinity, 0.5f, out _, out _, out _), "infinite world resolve false");

            field.SetWave(0, float.NaN, float.PositiveInfinity, double.NaN, 0.0, double.PositiveInfinity,
                float.NaN, -2f, float.NaN, -1f);
            field.SampleDisplacement(3f, 4f, 0.5f, out dx, out dy, out dz);
            TestRunner.AssertNear(0f, dx + dy + dz, 1e-6f, "bad wave inputs sanitize to still water");
            field.SetWave(0, 1f, 0f, 0.2, 31.4, 0.5, 1f, 2f, 0.4f, 0.8f);
            field.SetAnchor(double.NaN, double.PositiveInfinity);
            field.SampleDisplacement(3f, 4f, float.NaN, out dx, out dy, out dz);
            TestRunner.AssertFinite(dx + dy + dz, "bad anchor/blend remains finite");

            field.Clear();
            field.SampleDisplacement(3f, 4f, 1f, out dx, out dy, out dz);
            TestRunner.AssertNear(0f, dx + dy + dz, 1e-6f, "clear zeros sampling");
            field.SetActiveWaves(-10);
            field.SampleDisplacement(3f, 4f, 1f, out dx, out dy, out dz);
            TestRunner.AssertNear(0f, dx + dy + dz, 1e-6f, "negative active count clamped to zero");
            for (int i = 0; i < OceanWaveField.MaxWaves; i++)
                field.SetWave(i, 1f, 0f, 0.1, 62.8, i, 0.5f, 0.5f, 0.2f, 0.2f);
            field.SetActiveWaves(999);
            field.SampleDisplacement(3f, 4f, 0f, out _, out dy, out _);
            TestRunner.AssertFinite(dy, "oversized active count clamps safely");
            field.SetWave(-1, 1f, 0f, 1.0, 1.0, 0.0, 1f, 1f, 1f, 1f);
            field.SetWave(OceanWaveField.MaxWaves, 1f, 0f, 1.0, 1.0, 0.0, 1f, 1f, 1f, 1f);
            field.SampleDisplacement(3f, 4f, 0f, out float dxOut, out float dyOut, out float dzOut);
            TestRunner.AssertNear(dy, dyOut, 1e-5f, "out-of-range wave indices are ignored");
            TestRunner.AssertFinite(dxOut + dyOut + dzOut, "out-of-range wave write keeps finite output");
        });

        TestRunner.Run("OceanWaveField.ShiftPhaseForAnchor keeps crests pinned across anchor jumps", () =>
        {
            const double length = 80.0;
            double k = 2.0 * Math.PI / length;
            float dirX = 0.6f, dirZ = 0.8f;
            double phase0 = 0.7;
            const double dx = 2048.0, dz = -4096.0;
            const double worldX = 2315.4, worldZ = -3980.2;
            double thetaBefore = k * (dirX * worldX + dirZ * worldZ) + phase0;
            double phase1 = OceanWaveField.ShiftPhaseForAnchor(phase0, k, dirX, dirZ, dx, dz);
            double thetaAfter = k * (dirX * (worldX - dx) + dirZ * (worldZ - dz)) + phase1;
            double diff = Math.IEEERemainder(thetaAfter - thetaBefore, 2.0 * Math.PI);
            TestRunner.AssertNear(0f, (float)diff, 1e-6f, "world-space wave phase unchanged across anchor jump");
            TestRunner.AssertEqual(0.0, OceanWaveField.ShiftPhaseForAnchor(double.NaN, k, dirX, dirZ, dx, dz), "NaN phase sanitizes");
            TestRunner.AssertEqual(0.0, OceanWaveField.ShiftPhaseForAnchor(phase0, k, float.PositiveInfinity, dirZ, dx, dz), "Inf dir sanitizes");
        });

        TestRunner.Run("OceanWakeTrail builds curved turning segments, caps slots, ages, and clears", () =>
        {
            var trail = new OceanWakeTrail();
            TestRunner.AssertEqual(0, trail.BuildSegments(), "fresh trail empty");

            // Straight + turning path exceeding segment spacing (radius=20 -> spacing=32 m).
            trail.BeginTick(0.1f);
            trail.RecordShip(101, 0.0, 0.0, 0f, 1f, 20f, 15f, 0.8f);
            TestRunner.AssertEqual(0, trail.BuildSegments(), "single point emits no segment yet");
            trail.BeginTick(2.5f);
            trail.RecordShip(101, 0.0, 40.0, 0f, 1f, 20f, 15f, 0.8f);
            trail.BeginTick(2.5f);
            trail.RecordShip(101, 35.0, 75.0, 0.707f, 0.707f, 20f, 15f, 0.8f);
            int segs = trail.BuildSegments();
            TestRunner.AssertEqual(2, segs, "three spaced nodes produce two segments");
            OceanWakeTrail.Segment newest = trail.GetSegment(0);
            OceanWakeTrail.Segment older = trail.GetSegment(1);
            TestRunner.Assert(older.HalfWidth1 >= newest.HalfWidth0, "older wake widens behind stern");
            TestRunner.Assert(newest.Strength > 0f && older.Strength > 0f, "segments carry positive strength");
            TestRunner.Assert(newest.X0 != older.X1, "turn curves wake segments off a straight line");

            // Cap at MaxShips = 4 and MaxSegments = 16.
            for (int id = 200; id < 208; id++)
            {
                trail.BeginTick(0.1f);
                trail.RecordShip(id, id * 500.0, 0.0, 1f, 0f, 20f, 15f, 0.9f);
                trail.BeginTick(0.1f);
                trail.RecordShip(id, id * 500.0 + 50.0, 0.0, 1f, 0f, 20f, 15f, 0.9f);
            }
            TestRunner.Assert(trail.BuildSegments() <= OceanWakeTrail.MaxSegments, "segment count respects MaxSegments");

            // NaN input is ignored and teleport jump restarts the track cleanly without a giant line.
            trail.Clear();
            TestRunner.AssertEqual(0, trail.BuildSegments(), "clear empties trail");
            trail.BeginTick(0.1f);
            trail.RecordShip(7, 0.0, 0.0, 1f, 0f, 20f, 15f, 0.8f);
            trail.RecordShip(7, double.NaN, 0.0, 1f, 0f, 20f, 15f, 0.8f);
            trail.RecordShip(7, 5000.0, 0.0, 1f, 0f, 20f, 15f, 0.8f);
            TestRunner.AssertEqual(0, trail.BuildSegments(), "teleport jump resets track instead of spanning 5 km");

            // Aging removes expired segments.
            trail.BeginTick(0.1f);
            trail.RecordShip(9, 0.0, 0.0, 1f, 0f, 20f, 15f, 0.8f);
            trail.BeginTick(0.1f);
            trail.RecordShip(9, 45.0, 0.0, 1f, 0f, 20f, 15f, 0.8f);
            TestRunner.AssertEqual(1, trail.BuildSegments(), "segment active before expiry");
            for (int t = 0; t < 200; t++) trail.BeginTick(0.25f);
            TestRunner.AssertEqual(0, trail.BuildSegments(), "expired nodes prune cleanly");
        });

        TestRunner.EndSuite();
    }

    private static float SignificantHeight(float[] amplitudes)
    {
        double energy = 0.0;
        for (int i = 0; i < amplitudes.Length; i++) energy += 0.5 * amplitudes[i] * amplitudes[i];
        return (float)(4.0 * Math.Sqrt(energy));
    }
}
