using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Sa74DomainTests
{
    private static float TopOf(Sa74CloudSample c) => c.CapAltitude + c.CapHeight * 0.5f;

    public static void Run()
    {
        TestRunner.BeginSuite("15. SA-74N ICBM & H-Bomb Domain Math");

        TestRunner.Run("Sa74BlastShape legacy compat and BurstHeightMeters presets", () =>
        {
            float r = Sa74BlastShape.Radius(163840f, 81920f);
            TestRunner.Assert(Math.Abs(r - 90112f) < 0.1f, "Map radius must exceed half longest side");
            TestRunner.AssertEqual(4000f, Sa74BlastShape.BurstHeightMeters(0), "Airburst height");
            TestRunner.AssertEqual(1200f, Sa74BlastShape.BurstHeightMeters(1), "LowAirburst height");
            TestRunner.AssertEqual(0f, Sa74BlastShape.BurstHeightMeters(2), "Surface height");
            TestRunner.Assert(Math.Abs(Sa74BlastShape.FrontRadius(Sa74BlastShape.ArrivalSeconds(r), r) - r) < 0.1f, "Legacy arrival inverse");
        });

        TestRunner.Run("Sa74BlastShape yield-scaled FrontRadius is monotonic and ArrivalSeconds is accurate inverse", () =>
        {
            float[] yields = { 15000f, 50000f, 74000f };
            foreach (float y in yields)
            {
                float prev = 0f;
                for (float t = 0f; t <= 200f; t += 2f)
                {
                    float r = Sa74BlastShape.FrontRadius(t, y, 120000f);
                    TestRunner.Assert(r >= prev, $"FrontRadius monotonic at y={y}, t={t}");
                    prev = r;
                }
                foreach (float d in new[] { 2000f, 12000f, 35000f, 75000f })
                {
                    float arrival = Sa74BlastShape.ArrivalSeconds(d, y);
                    float back = Sa74BlastShape.FrontRadius(arrival, y, 200000f);
                    TestRunner.Assert(Math.Abs(back - d) < 1f, $"Arrival inverse mismatch at y={y}, d={d}: got {back}");
                }
            }
            TestRunner.Assert(Sa74BlastShape.FrontRadius(10f, 74000f, 200000f) > Sa74BlastShape.FrontRadius(10f, 15000f, 200000f),
                "Higher yield expands shock faster");
        });

        TestRunner.Run("Sa74BlastShape OverpressurePsi Mach-stem enhancement and ZoneRadii consistency", () =>
        {
            float air15 = Sa74BlastShape.OverpressurePsi(15000f, 74000f, 4000f);
            float surf15 = Sa74BlastShape.OverpressurePsi(15000f, 74000f, 0f);
            TestRunner.Assert(air15 > surf15 * 1.4f, $"Optimal airburst should exhibit Mach stem enhancement ({air15} vs {surf15})");

            Sa74BlastZones zones = Sa74BlastShape.ZoneRadii(74000f, 4000f);
            TestRunner.Assert(zones.FireballMax > 4000f && zones.FireballMax < 6000f, "74 Mt fireball ~4.9 km");
            TestRunner.Assert(zones.Severe20Psi < zones.Moderate5Psi && zones.Moderate5Psi < zones.Light1Psi,
                "Overpressure zone radii ordered 20psi < 5psi < 1psi");
            TestRunner.Assert(Math.Abs(Sa74BlastShape.OverpressurePsi(zones.Moderate5Psi, 74000f, 4000f) - 5f) < 0.05f,
                "ZoneRadii.Moderate5Psi matches OverpressurePsi == 5");
            TestRunner.Assert(zones.MachTriplePoint > 2000f, "Airburst has Mach triple point");
            TestRunner.AssertEqual(0f, Sa74BlastShape.ZoneRadii(74000f, 0f).MachTriplePoint, "Surface burst has no Mach triple point");
        });

        TestRunner.Run("Sa74Flash DoubleFlash Bhangmeter curve and IonHalo timing", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Flash.DoubleFlash(-1f, 74000f), "Negative age gives 0");
            TestRunner.Assert(Sa74Flash.DoubleFlash(0.01f, 74000f) > 0.78f, "Prompt peak 1");
            TestRunner.Assert(Sa74Flash.DoubleFlash(0.18f, 74000f) < 0.15f, "Shock-opaque dip");
            TestRunner.Assert(Sa74Flash.DoubleFlash(8.7f, 74000f) > 0.8f, "74 Mt Peak 2 around 8.7s");
            TestRunner.Assert(Sa74Flash.DoubleFlash(2.9f, 15000f) > Sa74Flash.DoubleFlash(2.9f, 74000f),
                "15 Mt reaches Peak 2 earlier than 74 Mt");
            float peak74 = Sa74Flash.ThermalPeakSeconds(74000f);
            TestRunner.Assert(peak74 > 8.4f && peak74 < 9.0f, $"Tsar-class second maximum near 7-9 s (got {peak74})");
            float peak10 = Sa74Flash.ThermalPeakSeconds(10000f);
            TestRunner.Assert(peak10 > 2.9f && peak10 < 3.5f, $"Ivy Mike's second maximum came at 3-3.5 s (got {peak10})");
            float peak20 = Sa74Flash.ThermalPeakSeconds(20f);
            TestRunner.Assert(peak20 > 0.13f && peak20 < 0.17f, $"A 20 kt burst keeps Glasstone and Dolan's 0.15 s (got {peak20})");
            TestRunner.Assert(Sa74Flash.FireballRadiance(8.7f, 74000f) > 11f && Sa74Flash.FireballRadiance(8.7f, 74000f) < 20f,
                "The fireball is many times brighter than a sunlit cloud at its second maximum");
            TestRunner.Assert(Sa74Flash.FireballRadiance(90f, 74000f) < 2f, "The fireball is a dull glow by 90 s");
            TestRunner.Assert(Sa74Flash.DoubleFlash(120f, 74000f) < 0.005f, "Radiative cooling decay");
            TestRunner.Assert(Sa74Flash.IonHalo(0.05f) > 0.5f && Sa74Flash.IonHalo(0.45f) == 0f, "N2 IonHalo 0..0.45s");
            TestRunner.Assert(Sa74Flash.ThermalPulse(0.01f, 74000f) < 0.1f, "ThermalPulse leaves the prompt spike to Dazzle");
        });

        TestRunner.Run("Sa74Flash screen exposure: white-out, recovery, thermal glare, range", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Flash.ExposureStops(-1f, 74000f, 40000f, 1f), "Negative age gives 0");
            TestRunner.AssertEqual(0f, Sa74Flash.ExposureStops(0.1f, 74000f, float.NaN, 1f), "Non-finite distance gives 0");
            TestRunner.AssertEqual(1f, Sa74Flash.Dazzle(0.1f), "Display stays pegged through the first 0.15 s");
            TestRunner.Assert(Math.Abs(Sa74Flash.Dazzle(0.70f) - (float)Math.Exp(-1.0)) < 1e-4f, "Dazzle recovers with a 0.55 s time constant");

            float whiteout = Sa74Flash.ExposureStops(0.05f, 74000f, 40000f, 1f);
            TestRunner.Assert(whiteout >= 6f, $"First pulse pegs the display at 40 km (got {whiteout} stops)");
            float away = Sa74Flash.ExposureStops(0.05f, 74000f, 40000f, -1f);
            TestRunner.Assert(away > 1f && away < whiteout * 0.4f, $"Looking away dims the flash but never hides it (got {away})");
            TestRunner.Assert(Sa74Flash.ExposureStops(2.0f, 74000f, 40000f, 1f) < whiteout * 0.2f, "Eye has recovered two seconds on");

            float glare = Sa74Flash.ExposureStops(8.7f, 74000f, 40000f, 1f);
            TestRunner.Assert(glare >= 0.6f && glare <= 1.2f, $"74 Mt thermal maximum glares about a stop at 40 km, not enough to hide the ball (got {glare})");
            TestRunner.Assert(Sa74Flash.ExposureStops(0.05f, 74000f, 150000f, 1f) > 0.8f, "First pulse still dazzles at 150 km");
            TestRunner.Assert(Sa74Flash.ExposureStops(120f, 74000f, 5000f, 1f) < 0.01f, "Flash is gone after two minutes");
        });

        TestRunner.Run("Sa74CloudKinematics 74 Mt stratospheric cap/anvil, Wilson dome, and Mach stem", () =>
        {
            Sa74CloudSample airEarly = Sa74CloudKinematics.Evaluate(8f, 74000f, 4000f);
            TestRunner.Assert(airEarly.WilsonAlpha > 0.3f && airEarly.WilsonRadius > 4000f, "Wilson dome active early");
            TestRunner.Assert(airEarly.MachAlpha > 0.1f && airEarly.MachHeight > 0f, "Airburst produces Mach stem");
            TestRunner.Assert(airEarly.StemBaseGap > 100f, "Early airburst has stem base gap");

            // Glasstone and Dolan's rise table scaled to 74 Mt: ~26 km at 1 min, ~40 km at 2 min, ~57 km at ~4 min.
            float oneMinTop = TopOf(Sa74CloudKinematics.Evaluate(60f, 74000f, 0f));
            float twoMinTop = TopOf(Sa74CloudKinematics.Evaluate(120f, 74000f, 0f));
            float fourMinTop = TopOf(Sa74CloudKinematics.Evaluate(240f, 74000f, 0f));
            TestRunner.Assert(oneMinTop >= 22000f && oneMinTop <= 30000f, $"74 Mt cloud top at 1 min, 22-30 km (got {oneMinTop})");
            TestRunner.Assert(twoMinTop >= 36000f && twoMinTop <= 46000f, $"74 Mt cloud top at 2 min, 36-46 km (got {twoMinTop})");
            TestRunner.Assert(fourMinTop >= 50000f && fourMinTop <= 62000f, $"74 Mt cloud top at 4 min, 50-62 km (got {fourMinTop})");

            // Open record: Tsar Bomba (50 Mt) topped out near 64 km under a ~95 km cap; Ivy Mike and Bravo (10-15 Mt) near 40 km.
            Sa74CloudSample mature = Sa74CloudKinematics.Evaluate(900f, 74000f, 0f);
            float capTop = TopOf(mature);
            TestRunner.Assert(capTop >= 62000f && capTop <= 72000f, $"74 Mt settled cap top should be 62-72 km (got {capTop})");
            TestRunner.Assert(mature.AnvilRadius >= 44000f && mature.AnvilRadius <= 56000f, $"74 Mt anvil spans about 100 km, radius 44-56 km (got {mature.AnvilRadius})");
            TestRunner.Assert(mature.CapHeight >= 24000f && mature.CapHeight <= 34000f, $"74 Mt head is ~26 km thick (got {mature.CapHeight})");
            TestRunner.Assert(mature.StemRadius >= 4500f && mature.StemRadius <= 6000f, $"74 Mt stem radius 4.5-6 km (got {mature.StemRadius})");
            float anvilRatio = mature.AnvilRadius / mature.StemRadius;
            TestRunner.Assert(anvilRatio >= 7.5f && anvilRatio <= 12f, $"74 Mt anvil-to-stem ratio 7.5-12x (got {anvilRatio})");
            Sa74CloudSample twoMin = Sa74CloudKinematics.Evaluate(120f, 74000f, 0f);
            TestRunner.Assert(twoMin.CapHeight / (2f * twoMin.CapRadius) > 0.45f, "The head is still a tall bulb at 2 min, not a pancake");
            Sa74CloudSample breakaway = Sa74CloudKinematics.Evaluate(0.4f, 74000f, 0f);
            TestRunner.Assert(breakaway.FireballRadius > 2400f && breakaway.FireballRadius < 3000f,
                $"74 Mt fireball breaks away at 2.7 km after 0.4 s (got {breakaway.FireballRadius})");
            TestRunner.Assert(Sa74CloudKinematics.Evaluate(20f, 74000f, 0f).FireballRadius > 3800f, "The fireball is ~4 km by 20 s");
            Sa74CloudSample bravo = Sa74CloudKinematics.Evaluate(900f, 15000f, 0f);
            float bravoTop = bravo.CapAltitude + bravo.CapHeight * 0.5f;
            TestRunner.Assert(bravoTop >= 36000f && bravoTop <= 46000f, $"15 Mt top follows Bravo's ~40 km (got {bravoTop})");
            TestRunner.Assert(mature.PedestalHeight >= 2200f && mature.PedestalHeight <= 3400f, $"74 Mt base-surge pedestal height 2.2-3.4 km (got {mature.PedestalHeight})");
            TestRunner.Assert(mature.PedestalRadius >= 6500f && mature.PedestalRadius <= 10000f, $"74 Mt base-surge pedestal radius 6.5-10 km (got {mature.PedestalRadius})");
            TestRunner.Assert(mature.OvershootHeight > 3500f && mature.OvershootRadius > 3000f && mature.OvershootRadius < mature.CapRadius,
                "Distinct central overshooting dome atop cap");
            TestRunner.AssertEqual(0f, mature.StemBaseGap, "Surface burst has zero stem gap");
            TestRunner.AssertEqual(0f, mature.MachAlpha, "Surface burst has zero Mach stem wall");
            TestRunner.Assert(mature.RollTurns > airEarly.RollTurns, "Toroidal RollTurns advances over time");

            Sa74CloudSample surf25 = Sa74CloudKinematics.Evaluate(25f, 74000f, 0f);
            TestRunner.Assert(surf25.CapRadius > surf25.FireballRadius * 1.15f,
                $"At t=25s CapRadius must widen well past FireballRadius ({surf25.CapRadius} vs {surf25.FireballRadius})");
            TestRunner.Assert(surf25.PedestalHeight >= 2200f, $"At t=25s pedestal already bridges base ({surf25.PedestalHeight})");

            Sa74CloudSample air15 = Sa74CloudKinematics.Evaluate(15f, 74000f, 4000f);
            TestRunner.Assert(air15.CapRadius > air15.FireballRadius && air15.StemBaseGap < 1000f && air15.PedestalHeight >= 2000f,
                $"Airburst t=15s cap/stem/pedestal bridge ground to cap (cap={air15.CapRadius}, fb={air15.FireballRadius}, gap={air15.StemBaseGap}, ped={air15.PedestalHeight})");

            Sa74CloudSample airMid = Sa74CloudKinematics.Evaluate(50f, 74000f, 4000f);
            Sa74CloudSample airLate = Sa74CloudKinematics.Evaluate(240f, 74000f, 4000f);
            TestRunner.Assert(airMid.StemBaseGap < 50f && airLate.StemBaseGap > 200f,
                $"Airburst stem connects early then lifts late (mid={airMid.StemBaseGap}, late={airLate.StemBaseGap})");
        });

        TestRunner.Run("Sa74CraterMath excavation, central rebound, seabed and high-airburst preservation", () =>
        {
            float seabed = Sa74CraterMath.SurfaceHeight(-25f, 10f, 0f, 0.2f, 0.5f, 74000f, 0f, 42u);
            TestRunner.AssertEqual(-25f, seabed, "Seabed stays untouched");

            float highAir = Sa74CraterMath.SurfaceHeight(50f, 50f, 0f, 0.2f, 0.5f, 74000f, 10000f, 42u);
            TestRunner.AssertEqual(50f, highAir, "High airburst (>1.8*fireballMax) leaves terrain untouched");

            float center = Sa74CraterMath.SurfaceHeight(150f, 150f, 0f, 0f, 0f, 74000f, 0f, 42u);
            float inner = Sa74CraterMath.SurfaceHeight(150f, 150f, 0f, 0.22f, 0f, 74000f, 0f, 42u);
            float rimA = Sa74CraterMath.SurfaceHeight(150f, 150f, 0f, 0.83f, 0.1f, 74000f, 0f, 42u);
            float rimB = Sa74CraterMath.SurfaceHeight(150f, 150f, 0f, 0.83f, 1.3f, 74000f, 0f, 42u);
            TestRunner.Assert(inner < 150f && center > inner, "Parabolic bowl with subtle central rebound peak");
            TestRunner.Assert(rimA > 150f && Math.Abs(rimA - rimB) > 0.1f, "Angular harmonic rim uplift and roughness");
        });

        TestRunner.Run("Sa74Plume Exposure01 aligns downwind and attenuates crosswind/upwind", () =>
        {
            float downwind = Sa74Plume.Exposure01(18000f, 0f, 1f, 0f, 74000f, 300f);
            float upwind = Sa74Plume.Exposure01(-18000f, 0f, 1f, 0f, 74000f, 300f);
            float crosswind = Sa74Plume.Exposure01(18000f, 18000f, 1f, 0f, 74000f, 300f);
            TestRunner.Assert(downwind > 0.3f, $"Downwind exposure should be high (got {downwind})");
            TestRunner.Assert(downwind > upwind * 5f, "Downwind far exceeds upwind");
            TestRunner.Assert(downwind > crosswind * 3f, "Downwind far exceeds crosswind");
        });

        TestRunner.Run("Sa74Trajectory FullArc, Terminal, and Instant phases, apogee, and staging", () =>
        {
            var fullSpec = new Sa74TrajectorySpec(new Vec3(-75000f, 50f, 0f), new Vec3(0f, 20f, 0f), 0, 4000f, 74000f);
            Sa74TrajectorySample s0 = Sa74Trajectory.Evaluate(fullSpec, 0.5f);
            Sa74TrajectorySample s1 = Sa74Trajectory.Evaluate(fullSpec, 10f);
            Sa74TrajectorySample s2 = Sa74Trajectory.Evaluate(fullSpec, 36f);
            Sa74TrajectorySample sApogee = Sa74Trajectory.Evaluate(fullSpec, 52.5f);
            Sa74TrajectorySample sReentry = Sa74Trajectory.Evaluate(fullSpec, 76f);
            Sa74TrajectorySample sEnd = Sa74Trajectory.Evaluate(fullSpec, 85f);

            TestRunner.AssertEqual(Sa74IcbmPhase.ColdLaunch, s0.Phase, "ColdLaunch phase");
            TestRunner.Assert(!s0.Stage1Detached && s0.PlumeThrust01 == 0f, "Cold launch unlit before 1.1s");
            TestRunner.AssertEqual(Sa74IcbmPhase.Stage1Boost, s1.Phase, "Stage1Boost phase");
            TestRunner.AssertEqual(Sa74IcbmPhase.Stage2Ascent, s2.Phase, "Stage2Ascent phase");
            TestRunner.Assert(s2.Stage1Detached && s2.FairingDetached && !s2.Stage2Detached, "Stage 1 & fairing detached at 36s");
            TestRunner.Assert(sApogee.AltitudeM > 34000f && sApogee.AltitudeM < 38000f, $"Apogee ~36 km (got {sApogee.AltitudeM})");
            TestRunner.AssertEqual(Sa74IcbmPhase.TerminalReentry, sReentry.Phase, "TerminalReentry phase");
            TestRunner.Assert(sReentry.Stage3Detached && sReentry.PlasmaHeat01 > 0.2f, "Reentry plasma active");
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, sEnd.Phase, "Impact at 85s");
            TestRunner.Assert(Math.Abs(sEnd.Pos.Y - 4020f) < 1f && Math.Abs(sEnd.TimeToImpactS) < 0.01f, "Hits burst target");

            var termSpec = new Sa74TrajectorySpec(new Vec3(-32000f, 38000f, 0f), new Vec3(0f, 10f, 0f), 1, 0f, 74000f);
            Sa74TrajectorySample tStart = Sa74Trajectory.Evaluate(termSpec, 0f);
            Sa74TrajectorySample tEnd = Sa74Trajectory.Evaluate(termSpec, 22f);
            TestRunner.AssertEqual(Sa74IcbmPhase.TerminalReentry, tStart.Phase, "Terminal starts in reentry");
            TestRunner.Assert(Math.Abs(tStart.AltitudeM - 38000f) < 1f, "Terminal starts at 38 km");
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, tEnd.Phase, "Terminal impacts at 22s");

            var instSpec = new Sa74TrajectorySpec(new Vec3(0f, 0f, 0f), new Vec3(100f, 5f, 200f), 2, 1200f, 50000f);
            Sa74TrajectorySample inst = Sa74Trajectory.Evaluate(instSpec, 0f);
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, inst.Phase, "Instant mode impacts immediately");
            TestRunner.Assert(Math.Abs(inst.Pos.Y - 1205f) < 0.1f, "Instant mode preserves burst height");
        });

        TestRunner.Run("Sa74Trajectory Orbital climbs to orbit with staging and never reenters or impacts", () =>
        {
            const byte orbital = (byte)Sa74LaunchMode.Orbital;
            var spec = new Sa74TrajectorySpec(new Vec3(0f, 120f, 0f), new Vec3(Sa74Trajectory.OrbitalDownrangeM, 0f, 0f), orbital, 0f, 0f);
            TestRunner.AssertEqual(Sa74Trajectory.OrbitalDurationS, Sa74Trajectory.DurationSeconds(orbital), "Orbital duration");
            float prevAlt = float.MinValue, prevRange = float.MinValue;
            for (float t = 0f; t <= Sa74Trajectory.OrbitalDurationS + 5f; t += 0.25f)
            {
                Sa74TrajectorySample s = Sa74Trajectory.Evaluate(spec, t);
                TestRunner.Assert(s.AltitudeM >= prevAlt - 0.01f && s.Pos.X >= prevRange - 0.01f, $"Climbs and moves downrange monotonically (t={t})");
                TestRunner.Assert(s.PlasmaHeat01 == 0f && s.Phase != Sa74IcbmPhase.TerminalReentry && s.Phase != Sa74IcbmPhase.Impact, $"No reentry or impact (t={t})");
                TestRunner.Assert(s.Forward.Y > 0f, $"Always nose up (t={t})");
                prevAlt = s.AltitudeM; prevRange = s.Pos.X;
            }

            Sa74TrajectorySample pop = Sa74Trajectory.Evaluate(spec, 0.5f);
            Sa74TrajectorySample boost = Sa74Trajectory.Evaluate(spec, 30f);
            Sa74TrajectorySample staging = Sa74Trajectory.Evaluate(spec, Sa74Trajectory.OrbitalStage1SepS + 0.3f);
            Sa74TrajectorySample stage2 = Sa74Trajectory.Evaluate(spec, 80f);
            Sa74TrajectorySample upper = Sa74Trajectory.Evaluate(spec, 120f);
            Sa74TrajectorySample deployed = Sa74Trajectory.Evaluate(spec, 140f);
            Sa74TrajectorySample end = Sa74Trajectory.Evaluate(spec, Sa74Trajectory.OrbitalDurationS);

            TestRunner.AssertEqual(Sa74IcbmPhase.ColdLaunch, pop.Phase, "Silo ejection first");
            TestRunner.Assert(pop.PlumeThrust01 == 0f && pop.AltitudeM < 200f, "Unlit and low during ejection");
            TestRunner.Assert(boost.Phase == Sa74IcbmPhase.Stage1Boost && boost.PlumeThrust01 == 1f && !boost.Stage1Detached, "Stage 1 burning at 30 s");
            TestRunner.Assert(staging.Stage1Detached && staging.PlumeThrust01 == 0f && !staging.FairingDetached, "Coast gap at stage 1 separation");
            TestRunner.Assert(stage2.Phase == Sa74IcbmPhase.Stage2Ascent && stage2.FairingDetached && !stage2.Stage2Detached, "Stage 2 burning, fairing gone");
            TestRunner.Assert(upper.Phase == Sa74IcbmPhase.UpperStage && upper.Stage2Detached && upper.PlumeThrust01 == 1f && !upper.Stage3Detached, "Upper stage burning");
            TestRunner.Assert(deployed.Stage3Detached && deployed.PlumeThrust01 == 0f, "Payload separated after burnout");
            TestRunner.AssertEqual(Sa74IcbmPhase.Orbit, end.Phase, "Orbit at the end of the ascent");
            TestRunner.Assert(Math.Abs(end.AltitudeM - 118120f) < 1f && Math.Abs(end.Pos.X - Sa74Trajectory.OrbitalDownrangeM) < 1f, $"Insertion at 118 km over the target point (got {end.AltitudeM}, {end.Pos.X})");
            TestRunner.Assert(boost.AltitudeM > 6000f && boost.AltitudeM < 16000f, $"Gravity turn altitude at 30 s (got {boost.AltitudeM})");
        });

        TestRunner.Run("Sa74Look aftermath light: identity at rest, dimmer and redder with dust, eased at night", () =>
        {
            Sa74LookSample none = Sa74Look.Evaluate(0f, 0f, 0f);
            TestRunner.AssertEqual(1f, none.SunDim, "No aftermath leaves the sun alone");
            TestRunner.AssertEqual(1f, none.SunTintG, "No sun tint (green)");
            TestRunner.AssertEqual(1f, none.SunTintB, "No sun tint (blue)");
            TestRunner.AssertEqual(1f, none.AmbientScale, "No ambient change");
            TestRunner.AssertEqual(1f, none.FogScale, "No fog change");
            TestRunner.AssertEqual(0f, none.Saturation, "No saturation change");
            TestRunner.AssertEqual(0f, none.Contrast, "No contrast change");
            TestRunner.AssertEqual(0f, none.Temperature, "No white-balance shift");

            Sa74LookSample firestorm = Sa74Look.Evaluate(0.55f, 1f, 0f);
            Sa74LookSample winter = Sa74Look.Evaluate(1f, 0f, 0f);
            TestRunner.Assert(firestorm.SunDim > 0.3f && firestorm.SunDim < 0.6f, $"The firestorm dims the sun by about half (got {firestorm.SunDim})");
            TestRunner.Assert(winter.SunDim > 0.3f && winter.SunDim < 0.6f, $"Ash winter dims it about as much (got {winter.SunDim})");
            TestRunner.Assert(winter.SunTintB < winter.SunTintG && winter.SunTintG < 1f, "Dust takes the blue out of the sun before the green");
            TestRunner.Assert(firestorm.Temperature > 0f && winter.Temperature < 0f, "The firestorm grades warm, ash winter cool");
            TestRunner.Assert(winter.Saturation < firestorm.Saturation && winter.Saturation < -40f, "Ash winter is the most desaturated");
            TestRunner.Assert(firestorm.FogWarmth > winter.FogWarmth, "Only the firestorm warms the fog");
            TestRunner.Assert(winter.FogScale > 2.5f && firestorm.FogScale > 2.5f, "Both thicken the fog several times over");

            Sa74LookSample day = Sa74Look.Evaluate(1f, 1f, 0f);
            Sa74LookSample night = Sa74Look.Evaluate(1f, 1f, 1f);
            TestRunner.Assert(night.AmbientScale > day.AmbientScale && night.Contrast < day.Contrast, "A night mission stays playable: the grade eases");

            Sa74LookSample bad = Sa74Look.Evaluate(float.NaN, float.PositiveInfinity, float.NaN);
            TestRunner.AssertEqual(1f, bad.SunDim, "Non-finite input reads as no aftermath");

            for (float d = 0f; d <= 1.001f; d += 0.125f)
            {
                for (float f = 0f; f <= 1.001f; f += 0.125f)
                {
                    foreach (float n in new[] { 0f, 1f })
                    {
                        Sa74LookSample s = Sa74Look.Evaluate(d, f, n);
                        TestRunner.Assert(s.SunDim >= 0.2f && s.SunDim <= 1f, $"Sun dimming stays in 0.2..1 (d={d}, f={f})");
                        TestRunner.Assert(s.AmbientScale >= 0.499f && s.AmbientScale <= 1f, $"Ambient stays in 0.5..1 (d={d}, f={f}, n={n})");
                        TestRunner.Assert(s.SunTintB >= 0.4f && s.SunTintB <= s.SunTintG && s.SunTintG <= 1f, $"Sun tint stays ordered (d={d}, f={f})");
                        TestRunner.Assert(s.FogScale >= 1f && s.FogBlend >= 0f && s.FogBlend <= 1f, $"Fog only thickens (d={d}, f={f})");
                        TestRunner.Assert(s.ShadowCool >= 0f && s.ShadowCool <= 1f && s.HighlightWarm >= 0f && s.HighlightWarm <= 1f,
                            $"Split-tone strengths stay 0..1 (d={d}, f={f})");
                    }
                }
            }
        });

        TestRunner.Run("Sa74Ash fallout intensity, gusts and forward scatter", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Ash.Intensity(0f, 1f, 0f), "Nothing falls before the ramp starts");
            TestRunner.Assert(Math.Abs(Sa74Ash.Intensity(1f, 1f, 0f) - 1f) < 1e-4f, "Full fall in the plume at ground zero");
            float thin = Sa74Ash.Intensity(1f, 0f, 400000f);
            TestRunner.Assert(thin > 0.29f && thin < 0.33f, $"Far from the plume it is a thin dusting that never quite stops (got {thin})");
            TestRunner.Assert(Sa74Ash.Intensity(1f, 0.8f, 50000f) > Sa74Ash.Intensity(1f, 0.2f, 50000f), "Heavier inside the plume");
            TestRunner.Assert(Sa74Ash.Intensity(1f, 0f, 5000f) > Sa74Ash.Intensity(1f, 0f, 90000f), "Heavier near ground zero");
            TestRunner.Assert(Sa74Ash.Intensity(0.5f, 0.5f, 30000f) < Sa74Ash.Intensity(1f, 0.5f, 30000f), "Follows the shared ramp");
            TestRunner.AssertEqual(0f, Sa74Ash.Intensity(float.NaN, 1f, 0f), "Non-finite input gives nothing");
            for (float t = 0f; t < 600f; t += 0.7f)
            {
                float gust = Sa74Ash.Gust(t);
                TestRunner.Assert(gust >= 0.8f - 1e-4f && gust <= 1f + 1e-4f, $"Gusts stay within 0.8..1 (t={t}, got {gust})");
            }
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(-1f, 1f) - 1f) < 1e-4f, "No glow looking away from the sun");
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(1f, 1f) - 2.8f) < 1e-3f, "Flakes glow 2.8x straight into the sun");
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(1f, 0f) - 1f) < 1e-4f, "No glow when the sun is hidden");
        });

        TestRunner.Run("Sa74Ash flake sprites are soft shapes with a core, empty at the cell border", () =>
        {
            const int n = 48;
            for (int shape = 0; shape < Sa74Ash.FlakeShapes; shape++)
            {
                float sum = 0f, sumSq = 0f, peak = 0f, border = 0f, ring = 0f;
                int ringCount = 0;
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                        float a = Sa74Ash.FlakeAlpha(shape, u, v);
                        TestRunner.Assert(a >= 0f && a <= 1f, $"Alpha stays 0..1 (shape {shape}, u={u}, v={v}, got {a})");
                        sum += a;
                        sumSq += a * a;
                        peak = Math.Max(peak, a);
                        if (x == 0 || y == 0 || x == n - 1 || y == n - 1) border = Math.Max(border, a);
                        if (u * u + v * v > 0.85f * 0.85f) { ring += a; ringCount++; }
                    }
                }
                float mean = sum / (n * n);
                float spread = (float)Math.Sqrt(Math.Max(0f, sumSq / (n * n) - mean * mean));
                // A shape that leaves any alpha on the border draws its quad's edge, and a flat one draws a square: both were what a
                // Mathf.SmoothStep misused as a shader smoothstep gave (every cell a near-uniform 0.3..0.7).
                TestRunner.Assert(border < 0.003f, $"Shape {shape} is empty at the cell border (got {border})");
                TestRunner.Assert(ringCount > 0 && ring / ringCount < 0.03f, $"Shape {shape} is nearly empty in its outer ring (got {ring / Math.Max(1, ringCount)})");
                TestRunner.Assert(peak > 0.45f, $"Shape {shape} has a visible core (peak {peak})");
                TestRunner.Assert(mean > 0.06f && mean < 0.40f, $"Shape {shape} covers part of its cell, not all of it (mean {mean})");
                TestRunner.Assert(spread > 0.12f, $"Shape {shape} varies across its cell (spread {spread})");
            }
            TestRunner.AssertEqual(0f, Sa74Ash.FlakeAlpha(0, float.NaN, 0f), "Non-finite input gives nothing");
        });

        TestRunner.Run("NuclearCloudPlumes Publish, Clear, MaxPlumes cap, and HasYoungPlume", () =>
        {
            NuclearCloudPlumes.Clear();
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Current.Length, "Cleared plumes empty");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Cleared plumes have no young plume");

            VolumetricMushroomPlume MakePlume(float age) => new VolumetricMushroomPlume(
                100f, 10f, -200f, age,
                22000f, 9500f, 7000f, 14000f,
                5000f, 4200f, 1950f, 0f,
                3000f, 8600f, 1.5f, 0.7f,
                6000f, 4500f, 4.0f, 1.0f,
                1f, 0f, 0f, 0f,
                0.5f, 0.2f, 1.0f);

            NuclearCloudPlumes.Publish(new[] { MakePlume(12f), MakePlume(80f) }, 7);
            TestRunner.AssertEqual(2, NuclearCloudPlumes.Current.Length, "Publish preserves active plume count");
            TestRunner.AssertEqual(7, NuclearCloudPlumes.Revision, "Publish records revision");
            TestRunner.Assert(NuclearCloudPlumes.HasYoungPlume, "Age 12s < 35s marks HasYoungPlume");

            NuclearCloudPlumes.Publish(new[] { MakePlume(35f), MakePlume(50f), MakePlume(90f), MakePlume(120f), MakePlume(150f) }, 8);
            TestRunner.AssertEqual(NuclearCloudPlumes.MaxPlumes, NuclearCloudPlumes.Current.Length, "Publish clamps to MaxPlumes = 4");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Ages >= 35s clear HasYoungPlume");

            NuclearCloudPlumes.Clear();
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Current.Length, "Clear empties snapshot");
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Revision, "Clear resets revision");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Clear resets HasYoungPlume");
        });

        TestRunner.Run("WeatherState.CloudVolume.IsActive delegate lifecycle", () =>
        {
            WeatherState.CloudVolume.Unbind();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive false when unbound");

            bool flag = false;
            WeatherState.CloudVolume.Bind(null, null, null, () => flag);
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive reflects false predicate");
            flag = true;
            TestRunner.Assert(WeatherState.CloudVolume.IsActive, "IsActive reflects true predicate");

            WeatherState.CloudVolume.UnbindActive();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive false after UnbindActive");

            WeatherState.CloudVolume.BindActive(() => true);
            TestRunner.Assert(WeatherState.CloudVolume.IsActive, "BindActive activates check");
            WeatherState.CloudVolume.Unbind();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "Unbind clears active check");
        });

        TestRunner.EndSuite();
    }
}
