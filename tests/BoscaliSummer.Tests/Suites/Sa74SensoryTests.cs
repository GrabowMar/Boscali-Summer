using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Sa74SensoryTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("15b. SA-74N Sensory, Audio Vacuum, Camera Trauma & EMP Domain");

        TestRunner.Run("Sa74AudioVacuumMath ducks world audio between flash and shock arrival, then releases before impact", () =>
        {
            float arrival = Sa74BlastShape.ArrivalSeconds(25000f, 74000f);
            TestRunner.Assert(arrival > 10f, $"25 km arrival > 10 s (got {arrival})");

            TestRunner.AssertEqual(1f, Sa74AudioVacuumMath.PreShockDuckGain(-1f, arrival, 25000f, 74000f), "Negative age returns 1");
            TestRunner.AssertEqual(1f, Sa74AudioVacuumMath.PreShockDuckGain(0.5f, 0.8f, 400f, 74000f), "Point-blank arrival skips vacuum duck");
            TestRunner.AssertEqual(1f, Sa74AudioVacuumMath.PreShockDuckGain(float.NaN, arrival, 25000f, 74000f), "Non-finite returns 1");

            float midGap = Sa74AudioVacuumMath.PreShockDuckGain(3f, arrival, 25000f, 74000f);
            TestRunner.Assert(midGap >= 0.20f && midGap <= 0.45f, $"Mid-gap ducks substantially ({midGap})");

            float nearGap = Sa74AudioVacuumMath.PreShockDuckGain(3f, arrival, 10000f, 74000f);
            float farGap = Sa74AudioVacuumMath.PreShockDuckGain(3f, arrival, 95000f, 74000f);
            TestRunner.Assert(nearGap < farGap, $"Nearer blasts duck deeper ({nearGap} vs {farGap})");

            float rightBefore = Sa74AudioVacuumMath.PreShockDuckGain(arrival - 0.05f, arrival, 25000f, 74000f);
            float afterShock = Sa74AudioVacuumMath.PreShockDuckGain(arrival + 1f, arrival, 25000f, 74000f);
            TestRunner.AssertEqual(1f, rightBefore, "Duck releases completely 0.08 s before shock arrival");
            TestRunner.AssertEqual(1f, afterShock, "No duck after shock arrival");

            // Close low-altitude ground P-wave seismic precursor arrives before air shock.
            float seismic = Sa74AudioVacuumMath.SeismicPrecursorGain(4f, 15000f, arrival, 150f, 74000f);
            float seismicHigh = Sa74AudioVacuumMath.SeismicPrecursorGain(4f, 15000f, arrival, 4000f, 74000f);
            TestRunner.Assert(seismic > 0.05f, $"Close low-alt seismic precursor active ({seismic})");
            TestRunner.AssertEqual(0f, seismicHigh, "High altitude receives zero ground seismic precursor");
        });

        TestRunner.Run("Sa74CameraTrauma decays cleanly on unscaled dt, responds directionally, and respects comfort caps", () =>
        {
            var rig = new Sa74CameraTrauma();
            TestRunner.Assert(!rig.IsActive, "Starts at rest");

            // Shock arriving from the right (+1) rolls camera left (< 0) and decays smoothly to zero.
            rig.AddShockImpact(overpressurePsi: 8f, distGain: 1f, rightDot: 1f, forwardDot: 0.2f, upDot: 0f);
            TestRunner.Assert(rig.Trauma > 0.5f && rig.Trauma <= 1f, $"Shock sets bounded trauma ({rig.Trauma})");

            rig.Step(0.02f, strength: 1f, comfortMode: false, out float p1, out float y1, out float r1);
            TestRunner.Assert(r1 < 0f, $"Right-side shock rolls camera left initially (got {r1})");
            TestRunner.Assert(Math.Abs(p1) <= Sa74CameraTrauma.MaxPitchDeg && Math.Abs(r1) <= Sa74CameraTrauma.MaxRollDeg, "Bounded normal angles");

            // Comfort mode dramatically reduces angles and roll to prevent motion sickness.
            var comfortRig = new Sa74CameraTrauma();
            comfortRig.AddShockImpact(overpressurePsi: 20f, distGain: 1f, rightDot: 1f, forwardDot: 1f, upDot: 0f);
            float maxComfortRoll = 0f, maxComfortPitch = 0f;
            for (int i = 0; i < 600; i++)
            {
                comfortRig.Step(1f / 60f, strength: 1f, comfortMode: true, out float cp, out float cy, out float cr);
                maxComfortPitch = Math.Max(maxComfortPitch, Math.Abs(cp));
                maxComfortRoll = Math.Max(maxComfortRoll, Math.Abs(cr));
                TestRunner.Assert(float.IsFinite(cp) && float.IsFinite(cy) && float.IsFinite(cr), "Angles stay finite");
            }
            TestRunner.Assert(maxComfortPitch <= 1.0f, $"Comfort pitch stays <= 1 deg (got {maxComfortPitch})");
            TestRunner.Assert(maxComfortRoll <= 0.4f, $"Comfort roll stays <= 0.4 deg (got {maxComfortRoll})");
            TestRunner.Assert(!comfortRig.IsActive && comfortRig.Trauma == 0f, "Trauma and springs settle completely to rest");

            // Strength = 0 produces exact zero output even when trauma is active.
            rig.AddShockImpact(12f, 1f, -1f, 0f, 0f);
            rig.Step(0.016f, strength: 0f, comfortMode: false, out float zp, out float zy, out float zr);
            TestRunner.AssertEqual(0f, zp, "Zero strength pitch");
            TestRunner.AssertEqual(0f, zy, "Zero strength yaw");
            TestRunner.AssertEqual(0f, zr, "Zero strength roll");

            rig.Reset();
            TestRunner.Assert(!rig.IsActive && rig.Trauma == 0f, "Reset zeroes state immediately");
        });

        TestRunner.Run("Sa74RetinalAfterimageMath shifts glare to complementary afterimage and enforces reduced-flash cap", () =>
        {
            Sa74RetinalSample prompt = Sa74RetinalAfterimageMath.Evaluate(0.05f, 74000f, 20000f, 0.95f, 8500f, reducedFlashes: false);
            TestRunner.Assert(prompt.GlareAlpha > 0.35f, $"Prompt glare strong facing burst ({prompt.GlareAlpha})");
            TestRunner.Assert(prompt.GlareB > 0.85f, "Prompt flash carries actinic blue-white");

            Sa74RetinalSample mid = Sa74RetinalAfterimageMath.Evaluate(5.0f, 74000f, 20000f, 0.95f, 6500f, reducedFlashes: false);
            TestRunner.Assert(mid.AfterimageAlpha > 0.04f && mid.AfterimageAlpha <= Sa74RetinalAfterimageMath.MaxAfterimageAlpha + 1e-4f,
                $"Afterimage subtle and capped <= 0.16 ({mid.AfterimageAlpha})");
            TestRunner.Assert(mid.AfterimageScale >= 0.08f && mid.AfterimageScale <= 0.28f, $"Afterimage scale bounded ({mid.AfterimageScale})");
            TestRunner.Assert(mid.AfterimageB > mid.AfterimageR, "Mid/post-flash afterimage already shifts toward cool complementary cyan-violet");

            Sa74RetinalSample late = Sa74RetinalAfterimageMath.Evaluate(18.0f, 74000f, 20000f, 0.95f, 2500f, reducedFlashes: false);
            TestRunner.Assert(late.AfterimageB > late.AfterimageR, "Late afterimage shifts toward complementary cool cyan-violet");
            TestRunner.Assert(late.AfterimageAlpha < mid.AfterimageAlpha, "Afterimage decays naturally over time");

            // Cockpit canopy horizon mask keeps optical flare/afterimage off the metal glare shield & MFD bezel.
            TestRunner.AssertEqual(0f, Sa74RetinalAfterimageMath.CockpitCanopyMask(0.28f, cockpit: true), "Below glare shield masked off in cockpit");
            TestRunner.AssertEqual(1f, Sa74RetinalAfterimageMath.CockpitCanopyMask(0.52f, cockpit: true), "Above canopy horizon fully visible in cockpit");
            TestRunner.AssertEqual(1f, Sa74RetinalAfterimageMath.CockpitCanopyMask(0.20f, cockpit: false), "Exterior camera unmasked");

            Sa74RetinalSample away = Sa74RetinalAfterimageMath.Evaluate(5.0f, 74000f, 20000f, -0.8f, 6500f, reducedFlashes: false);
            TestRunner.AssertEqual(0f, away.AfterimageAlpha, "Looking away prevents retinal cone-bleach spot");

            // WCAG reduced-flash compliance: calm amber <= 0.15, zero afterimage burn-in.
            Sa74RetinalSample reduced = Sa74RetinalAfterimageMath.Evaluate(0.05f, 74000f, 5000f, 1.0f, 9000f, reducedFlashes: true);
            TestRunner.Assert(reduced.GlareAlpha <= Sa74RetinalAfterimageMath.ReducedFlashMaxAlpha + 1e-4f,
                $"Reduced flashes capped <= 0.15 (got {reduced.GlareAlpha})");
            TestRunner.AssertEqual(0f, reduced.AfterimageAlpha, "Reduced flashes disables retinal afterimage");
        });

        TestRunner.Run("Sa74EmpUpsetMath scales by distance/yield and produces deterministic flicker", () =>
        {
            Sa74EmpSample close = Sa74EmpUpsetMath.Evaluate(12000f, 74000f);
            Sa74EmpSample mid = Sa74EmpUpsetMath.Evaluate(55000f, 74000f);
            Sa74EmpSample far = Sa74EmpUpsetMath.Evaluate(130000f, 74000f);

            TestRunner.Assert(close.DurationSeconds >= 2.5f && close.DurationSeconds <= 4.3f, $"Close EMP 2.5..4.3s ({close.DurationSeconds})");
            TestRunner.Assert(mid.DurationSeconds > 1.0f && mid.DurationSeconds < close.DurationSeconds, $"Mid EMP weaker ({mid.DurationSeconds})");
            TestRunner.AssertEqual(0f, far.DurationSeconds, "Far outside local EMP reach gives 0");

            float drop = Sa74EmpUpsetMath.FlickerMultiplier(0.1f, 3.0f, 42u);
            float fA = Sa74EmpUpsetMath.FlickerMultiplier(1.2f, 3.0f, 42u);
            float fB = Sa74EmpUpsetMath.FlickerMultiplier(1.2f, 3.0f, 42u);
            float done = Sa74EmpUpsetMath.FlickerMultiplier(3.1f, 3.0f, 42u);
            TestRunner.Assert(drop < 0.15f, "Initial brownout dip");
            TestRunner.AssertEqual(fA, fB, "EMP flicker is deterministic");
            TestRunner.AssertEqual(1f, done, "EMP flicker returns cleanly to 1");
        });

        TestRunner.Run("Sa74AftermathAudioMath scales Poisson Geiger, directional firestorm, winter wind, and dead-air static", () =>
        {
            Sa74GeigerMix fringe = Sa74AftermathAudioMath.EvaluateGeiger(0.08f, 0.05f, 300f, cockpit: false);
            Sa74GeigerMix hot = Sa74AftermathAudioMath.EvaluateGeiger(0.85f, 0.80f, 300f, cockpit: false);
            Sa74GeigerMix highAlt = Sa74AftermathAudioMath.EvaluateGeiger(0.40f, 0.0f, 12000f, cockpit: false);
            Sa74GeigerMix hotCockpit = Sa74AftermathAudioMath.EvaluateGeiger(0.85f, 0.80f, 300f, cockpit: true);

            TestRunner.Assert(fringe.ClicksPerSecond > 0.5f && fringe.ClicksPerSecond < 5f, $"Sparse fringe ticks ({fringe.ClicksPerSecond} cps)");
            TestRunner.AssertEqual(0f, fringe.SaturationBedGain, "Fringe rads have zero continuous saturation bed");
            TestRunner.Assert(hot.ClicksPerSecond > 35f && hot.SaturationBedGain > 0.1f, $"Hot zone drives frantic clicks + saturation ({hot.ClicksPerSecond} cps)");
            TestRunner.Assert(highAlt.ClicksPerSecond < hot.ClicksPerSecond * 0.4f, "High altitude attenuates ground radiation");
            TestRunner.Assert(hotCockpit.ClickGain < hot.ClickGain, "Cockpit shields Geiger click volume slightly");

            // Non-repeating take selection + +-6% pitch / +-2 dB gain variation.
            int last = 0;
            for (uint i = 1; i <= 40; i++)
            {
                int next = Sa74AftermathAudioMath.NextGeigerTake(last, 4, i);
                TestRunner.Assert(next >= 0 && next < 4 && next != last, $"Take {next} never repeats {last}");
                Sa74AftermathAudioMath.NextGeigerJitter(i, out float pMul, out float gMul);
                TestRunner.Assert(pMul >= 0.939f && pMul <= 1.061f, $"Pitch jitter within +-6% ({pMul})");
                TestRunner.Assert(gMul >= 0.793f && gMul <= 1.260f, $"Gain jitter within +-2 dB ({gMul})");
                last = next;
            }

            // Directional firestorm + altitude/airspeed winter wind separation.
            Sa74AmbienceMix lowExt = Sa74AftermathAudioMath.EvaluateAmbience(0.9f, 0.6f, 0.8f, 0.5f, 8000f, 200f, 0.8f, cockpit: false, airspeedMps: 0f);
            Sa74AmbienceMix highJet = Sa74AftermathAudioMath.EvaluateAmbience(0.9f, 0.6f, 0.8f, 0.5f, 8000f, 11000f, 0.8f, cockpit: true, airspeedMps: 240f);
            TestRunner.Assert(lowExt.FirestormGain > 0.25f && lowExt.FirestormPan > 0.35f, "Low exterior near GZ hears panned firestorm");
            TestRunner.AssertEqual(0f, highJet.FirestormGain, "11 km stratosphere silences ground firestorm");
            TestRunner.Assert(highJet.WinterWindGain < lowExt.WinterWindGain * 0.25f, "High-speed stratosphere cockpit ducks winter wind");
            TestRunner.Assert(highJet.FirestormCutoffHz <= 1350f, "Cockpit low-passes firestorm cutoff");

            for (float t = 0f; t < 600f; t += 7.3f)
            {
                float mod = Sa74AftermathAudioMath.DeadAirStaticModulation(t);
                TestRunner.Assert(mod >= 0.20f && mod <= 0.78f, $"Dead-air modulation bounded ({mod})");
            }
        });

        TestRunner.EndSuite();
    }
}
