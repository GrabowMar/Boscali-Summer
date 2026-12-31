using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Od14DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("OD-14 Redoubt Orbital Descent Domain");

        TestRunner.Run("Spec contract: Mk.II identity, hash, dimensions, zero drive, twin 30mm weapon, and 17 actuator IDs", () =>
        {
            GroundSpec spec = GroundSpecs.Od14;
            TestRunner.AssertEqual("od14", spec.Id, "Id");
            TestRunner.AssertEqual("BS_OD14Redoubt", spec.JsonKey, "JsonKey");
            TestRunner.AssertEqual("OD-14", spec.Code, "Code");
            TestRunner.AssertEqual("AFV8_IFV", spec.DonorKey, "DonorKey");
            TestRunner.AssertEqual("BoscaliSummer.Ground.Od14", spec.ArtPrefix, "ArtPrefix");
            TestRunner.AssertEqual("BoscaliSummer.Ground.Od14.model", spec.Model, "Model");
            TestRunner.AssertEqual(0x42534747, spec.PrefabHash, "PrefabHash 'BSGG'");
            TestRunner.AssertNear(78000f, spec.MassKg, 0.5f, "MassKg");
            TestRunner.AssertNear(4.20f, spec.RideHeightM, 1e-4f, "RideHeightM");
            TestRunner.AssertNear(15.3f, spec.LengthM, 1e-3f, "LengthM");
            TestRunner.AssertNear(15.3f, spec.WidthM, 1e-3f, "WidthM");
            TestRunner.AssertNear(16.8f, spec.HeightM, 1e-3f, "HeightM");
            TestRunner.AssertNear(10.8f, spec.ComputeMaxRadius(), 1e-3f, "RadiusM");
            TestRunner.AssertNear(4.5f, spec.ArmorTier, 1e-3f, "ArmorTier");
            TestRunner.AssertNear(28.0f, spec.Value, 1e-3f, "Value");
            TestRunner.AssertNear(0f, spec.RoadKph, 1e-5f, "Stationary road speed");
            TestRunner.AssertNear(0f, spec.OffroadKph, 1e-5f, "Stationary offroad speed");
            TestRunner.AssertNear(0f, spec.Acceleration, 1e-5f, "Stationary accel");
            TestRunner.Assert(spec.Gun == GroundGuns.Od14Auto30, "OD-14 uses Od14Auto30");
            TestRunner.AssertEqual("WI_BS_OD14_Auto30", spec.Gun.Key, "Gun key");
            TestRunner.AssertEqual(480, spec.Gun.Rounds, "Twin 30 mm ammo count");
            TestRunner.AssertNear(300f, spec.Gun.RateRpm, 1e-3f, "Twin 30 mm fire rate");
            TestRunner.AssertNear(835f, spec.Gun.VelocityMs, 1e-3f, "Twin 30 mm muzzle velocity");
            TestRunner.AssertNear(2800f, spec.Gun.RangeM, 1e-3f, "Twin 30 mm range");
            TestRunner.AssertEqual(17, Od14DescentDomain.ActuatorIds.Length, "17 actuators locked from spec");
            TestRunner.AssertEqual(12, Array.IndexOf(GroundSpecs.All, GroundSpecs.Od14), "OD-14 keeps fixed slot 12 in GroundSpecs.All");
        });

        TestRunner.Run("5-phase boundaries: PlasmaEntry, AeroBrake, RetroHover, TouchdownCrush, UnpackDeploy, Deployed", () =>
        {
            TestRunner.AssertEqual(Od14Phase.PlasmaEntry, Od14DescentDomain.PhaseAt(0.0f), "t=0");
            TestRunner.AssertEqual(Od14Phase.PlasmaEntry, Od14DescentDomain.PhaseAt(5.19f), "t=5.19");
            TestRunner.AssertEqual(Od14Phase.AeroBrake, Od14DescentDomain.PhaseAt(5.2f), "t=5.2");
            TestRunner.AssertEqual(Od14Phase.AeroBrake, Od14DescentDomain.PhaseAt(8.19f), "t=8.19");
            TestRunner.AssertEqual(Od14Phase.RetroHover, Od14DescentDomain.PhaseAt(8.2f), "t=8.2");
            TestRunner.AssertEqual(Od14Phase.RetroHover, Od14DescentDomain.PhaseAt(11.39f), "t=11.39");
            TestRunner.AssertEqual(Od14Phase.TouchdownCrush, Od14DescentDomain.PhaseAt(11.4f), "t=11.4");
            TestRunner.AssertEqual(Od14Phase.TouchdownCrush, Od14DescentDomain.PhaseAt(12.59f), "t=12.59");
            TestRunner.AssertEqual(Od14Phase.UnpackDeploy, Od14DescentDomain.PhaseAt(12.6f), "t=12.6");
            TestRunner.AssertEqual(Od14Phase.UnpackDeploy, Od14DescentDomain.PhaseAt(17.19f), "t=17.19");
            TestRunner.AssertEqual(Od14Phase.Deployed, Od14DescentDomain.PhaseAt(17.2f), "t=17.2");
            TestRunner.AssertEqual(Od14Phase.Deployed, Od14DescentDomain.PhaseAt(30.0f), "t=30");
        });

        TestRunner.Run("Trajectory continuity: monotonic altitude, uprange, speed, and Mk.II kinematic bounds across knots", () =>
        {
            Od14DescentState start = Od14DescentDomain.Evaluate(0f);
            TestRunner.AssertNear(6400f, start.AltitudeM, 0.01f, "Start alt 6400 m");
            TestRunner.AssertNear(2300f, start.UprangeM, 0.01f, "Start uprange 2300 m");
            TestRunner.Assert(start.SpeedMs > 1200f && start.SpeedMs < 1350f, $"Entry speed Mach ~4.1 ({start.SpeedMs:0.0} m/s)");
            TestRunner.AssertNear(34.0f, start.PitchDeg, 0.05f, "Entry pitch 34 deg");
            float entryAngleDeg = MathF.Atan2(-start.VerticalSpeedMs, start.HorizontalSpeedMs) * (180f / MathF.PI);
            TestRunner.AssertNear(69.35f, entryAngleDeg, 0.3f, "Entry flight path angle ~69.3 deg");
            TestRunner.AssertNear(22.73f, Od14DescentDomain.Evaluate(10.65f).AltitudeM, 0.5f, "Low retro altitude ~22.7 m at t=10.65 s");

            Od14DescentState prev = start;
            float peakG = 0f;
            const float dt = 0.02f;
            for (float t = dt; t <= 19.0f; t += dt)
            {
                Od14DescentState cur = Od14DescentDomain.Evaluate(t);
                TestRunner.Assert(cur.AltitudeM <= prev.AltitudeM + 1e-3f, $"Altitude non-increasing at t={t:0.00}");
                TestRunner.Assert(cur.UprangeM <= prev.UprangeM + 1e-3f, $"Uprange non-increasing at t={t:0.00}");

                if (t < Od14DescentDomain.RetroEndS)
                {
                    TestRunner.Assert(MathF.Abs(cur.SpeedMs - prev.SpeedMs) < 12.0f,
                        $"No velocity jump at t={t:0.00} ({prev.SpeedMs:0.0} -> {cur.SpeedMs:0.0})");
                    TestRunner.Assert(cur.SpeedMs <= prev.SpeedMs + 0.05f,
                        $"Speed monotonically decelerates at t={t:0.00}");
                    TestRunner.Assert(cur.DecelG >= 0.5f && cur.DecelG <= 16.5f,
                        $"Decel G bounded at t={t:0.00}: {cur.DecelG:0.00} g");
                    if (cur.DecelG > peakG) peakG = cur.DecelG;
                }
                else
                {
                    TestRunner.AssertNear(0f, cur.AltitudeM, 1e-3f, $"Grounded altitude at t={t:0.00}");
                    TestRunner.AssertNear(0f, cur.UprangeM, 1e-3f, $"Grounded uprange at t={t:0.00}");
                }

                // Exact Mk.II kinematic bounds across every timestamp.
                TestRunner.Assert(cur.CrushStrokeM >= 0f && cur.CrushStrokeM <= 1.15f + 1e-4f, "Crush stroke bounds");
                TestRunner.Assert(cur.CrushDropM >= 0f && cur.CrushDropM <= 0.62f + 1e-4f, "Crush vertical drop bounds");
                TestRunner.Assert(cur.NoseCollarDeg >= 0f && cur.NoseCollarDeg <= 148.0f + 1e-3f, "Nose collar deg bounds");
                TestRunner.Assert(cur.RwsLiftM >= 0f && cur.RwsLiftM <= 2.00f + 1e-4f, "RWS lift bounds");
                TestRunner.Assert(cur.MastExtendM >= 0f && cur.MastExtendM <= 3.20f + 1e-4f, "Mast extend bounds");
                TestRunner.Assert(cur.Plasma01 >= 0f && cur.Plasma01 <= 1f, "Plasma01 bounds");
                TestRunner.Assert(cur.RetroThrottle01 >= 0f && cur.RetroThrottle01 <= 1f, "RetroThrottle01 bounds");
                TestRunner.Assert(cur.GridFins01 >= 0f && cur.GridFins01 <= 1f, "GridFins01 bounds");
                TestRunner.Assert(cur.Speedbrakes01 >= 0f && cur.Speedbrakes01 <= 1f, "Speedbrakes01 bounds");
                TestRunner.Assert(cur.LandingLegs01 >= 0f && cur.LandingLegs01 <= 1f, "LandingLegs01 bounds");
                TestRunner.Assert(cur.SidePetals01 >= 0f && cur.SidePetals01 <= 1f, "SidePetals01 bounds");
                TestRunner.Assert(cur.Ramps01 >= 0f && cur.Ramps01 <= 1f, "Ramps01 bounds");
                prev = cur;
            }

            foreach (float knot in new[] { Od14DescentDomain.PlasmaEndS, Od14DescentDomain.AeroEndS })
            {
                Od14DescentState left = Od14DescentDomain.Evaluate(knot - 0.002f);
                Od14DescentState right = Od14DescentDomain.Evaluate(knot + 0.002f);
                TestRunner.AssertNear(left.SpeedMs, right.SpeedMs, 1.5f, $"Velocity continuous across t={knot:0.0} s");
            }
            Od14DescentState preTouch = Od14DescentDomain.Evaluate(Od14DescentDomain.RetroEndS - 0.001f);
            TestRunner.AssertNear(4.0f, preTouch.SpeedMs, 0.5f, "Touchdown speed near 4.0 m/s hard-drop design point");
            TestRunner.Assert(peakG >= 14.0f && peakG <= 16.0f, $"Peak aero decel realistic ({peakG:0.00} g)");
            TestRunner.AssertNear(0.0f, Od14DescentDomain.Evaluate(Od14DescentDomain.RetroEndS).PitchDeg, 1e-4f, "Pitch upright at touchdown");
        });

        TestRunner.Run("Retro ignition, MECO cutoff, 240 m ground blast ring, plasma fade, and N2 purge", () =>
        {
            TestRunner.AssertNear(0f, Od14DescentDomain.Evaluate(8.15f).RetroThrottle01, 1e-4f, "Retro off before AeroEndS");
            TestRunner.Assert(Od14DescentDomain.Evaluate(9.5f).RetroThrottle01 > 0.85f, "Retro roaring during hoverslam");
            TestRunner.AssertNear(0f, Od14DescentDomain.Evaluate(11.41f).RetroThrottle01, 1e-4f, "MECO sharp cutoff after RetroEndS");

            TestRunner.Assert(Od14DescentDomain.Evaluate(2.2f).Plasma01 > 0.9f, "Plasma peak in entry");
            TestRunner.AssertNear(0f, Od14DescentDomain.Evaluate(6.0f).Plasma01, 1e-4f, "Plasma gone in mid aero brake");
            TestRunner.AssertNear(240.0f, Od14DescentDomain.BlastRingStartAltM, 1e-3f, "Blast ring starts at 240 m");
            TestRunner.AssertNear(42.0f, Od14DescentDomain.ScorchDiameterM, 1e-3f, "Scorch crater 42 m");
            TestRunner.Assert(Od14DescentDomain.Evaluate(10.8f).GroundBlast01 > 0.5f, "Ground blast ring active below 240 m");
            TestRunner.Assert(Od14DescentDomain.Evaluate(11.8f).PurgeGas01 > 0.5f, "N2 purge venting after MECO");
            TestRunner.Assert(Od14DescentDomain.Evaluate(7.0f).GridFins01 > 0.99f && Od14DescentDomain.Evaluate(7.0f).Speedbrakes01 > 0.99f,
                "Fins and speedbrakes deployed during aero brake");
            TestRunner.Assert(Od14DescentDomain.Evaluate(9.6f).LandingLegs01 > 0.99f, "Legs locked prior to touchdown");
        });

        TestRunner.Run("Turret interlock boundary: RWS locked until NoseCollar01 >= 0.90", () =>
        {
            TestRunner.Assert(!Od14DescentDomain.IsTurretInterlockClear(0.0f), "0.00 locked");
            TestRunner.Assert(!Od14DescentDomain.IsTurretInterlockClear(0.899f), "0.899 locked");
            TestRunner.Assert(Od14DescentDomain.IsTurretInterlockClear(0.90f), "0.900 unlocked");
            TestRunner.Assert(Od14DescentDomain.IsTurretInterlockClear(1.0f), "1.000 unlocked");

            for (float t = 0f; t <= 17.2f; t += 0.02f)
            {
                Od14DescentState s = Od14DescentDomain.Evaluate(t);
                if (!s.TurretInterlockClear)
                    TestRunner.AssertNear(0f, s.RwsLift01, 1e-5f, $"RWS stays stowed at t={t:0.00} while collar={s.NoseCollar01:0.00}");
            }
            TestRunner.AssertNear(1f, Od14DescentDomain.Evaluate(17.2f).RwsLift01, 1e-5f, "RWS fully raised at deployed");
            TestRunner.AssertNear(2.00f, Od14DescentDomain.Evaluate(17.2f).RwsLiftM, 1e-4f, "RWS lift 2.00 m");
            TestRunner.AssertNear(3.20f, Od14DescentDomain.Evaluate(17.2f).MastExtendM, 1e-4f, "Mast extend 3.20 m");
            TestRunner.AssertNear(148.0f, Od14DescentDomain.Evaluate(17.2f).NoseCollarDeg, 1e-3f, "Nose collar 148 deg");
        });

        TestRunner.Run("A joined player's game works out the time of the fall from the pod's pose, over uneven ground too", () =>
        {
            foreach (float slope in new[] { 0f, 0.2f, -0.2f })
                foreach (float t in new[] { 0f, 0.5f, 3f, 6f, 9f, 11f })
                {
                    Od14DescentState at = Od14DescentDomain.Evaluate(t);
                    // Ground that rises or falls away from the landing point along the approach.
                    float HeightAt(float uprangeM) => at.AltitudeM - slope * (uprangeM - at.UprangeM);
                    TestRunner.AssertNear(t, Od14DescentDomain.SolveTimeS(HeightAt), 0.01f, $"slope {slope}, {t} s into the fall");
                }
            TestRunner.AssertNear(45f, Od14DescentDomain.SnapHeadingDeg(45.3f), 1e-4f, "a rounded heading comes out whole");
            TestRunner.AssertNear(-180f, Od14DescentDomain.SnapHeadingDeg(-179.8f), 1e-4f, "either side of south");
        });

        TestRunner.Run("Combined-arms rollout (2 UGVs + 4 Fenrirs + 3 infantry nests) and 12 deg slope-leveling math", () =>
        {
            TestRunner.AssertEqual(2, Od14DescentDomain.UgvReleaseTimesS.Length, "2 UGV release timestamps");
            TestRunner.AssertEqual(0, Od14DescentDomain.CountReleasedUgvs(14.29f), "0 UGVs before 14.30 s");
            TestRunner.AssertEqual(1, Od14DescentDomain.CountReleasedUgvs(14.30f), "1 UGV at 14.30 s");
            TestRunner.AssertEqual(2, Od14DescentDomain.CountReleasedUgvs(14.70f), "2 UGVs at 14.70 s");

            TestRunner.AssertEqual(4, Od14DescentDomain.FenrirReleaseTimesS.Length, "4 Fenrir release timestamps");
            TestRunner.AssertEqual(0, Od14DescentDomain.CountReleasedFenrirs(14.79f), "0 Fenrirs before 14.80 s");
            TestRunner.AssertEqual(1, Od14DescentDomain.CountReleasedFenrirs(14.80f), "1 Fenrir at 14.80 s");
            TestRunner.AssertEqual(2, Od14DescentDomain.CountReleasedFenrirs(15.20f), "2 Fenrirs at 15.20 s");
            TestRunner.AssertEqual(3, Od14DescentDomain.CountReleasedFenrirs(15.60f), "3 Fenrirs at 15.60 s");
            TestRunner.AssertEqual(4, Od14DescentDomain.CountReleasedFenrirs(16.00f), "4 Fenrirs at 16.00 s");

            TestRunner.AssertEqual(3, Od14DescentDomain.InfantryReleaseTimesS.Length, "3 infantry release timestamps");
            TestRunner.AssertEqual(0, Od14DescentDomain.CountReleasedInfantry(15.79f), "0 nests before 15.80 s");
            TestRunner.AssertEqual(1, Od14DescentDomain.CountReleasedInfantry(15.80f), "1 nest at 15.80 s");
            TestRunner.AssertEqual(2, Od14DescentDomain.CountReleasedInfantry(16.15f), "2 nests at 16.15 s");
            TestRunner.AssertEqual(3, Od14DescentDomain.CountReleasedInfantry(16.50f), "3 nests at 16.50 s");

            TestRunner.Assert(Od14DescentDomain.Evaluate(14.30f).Ramps01 >= 0.99f, "Fore/aft ramps lowered before first UGV");
            TestRunner.Assert(Od14DescentDomain.Evaluate(14.80f).SidePetals01 >= 0.99f, "Side ramps lowered before first Fenrir");

            // Differential honeycomb crush (1.15 m) across 15.3 m pad square recovers ~4.31 deg.
            TestRunner.AssertNear(0f, Od14DescentDomain.ComputeResidualTiltDeg(0f), 1e-4f, "Flat ground stays flat");
            TestRunner.AssertNear(0f, Od14DescentDomain.ComputeResidualTiltDeg(4.0f), 1e-4f, "4.0 deg slope fully leveled by 1.15 m crush");
            TestRunner.AssertNear(7.69f, Od14DescentDomain.ComputeResidualTiltDeg(12.0f), 0.02f, "12 deg slope leaves ~7.69 deg residual tilt");
        });
    }
}
