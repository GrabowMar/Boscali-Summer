using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Hc90DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("HC-90 Albatross domain invariants");

        TestRunner.Run("Part masses sum to the empty weight and ArmorTier is 1.0", () =>
        {
            TestRunner.AssertEqual(Hc90Domain.EmptyMassKg, Hc90Domain.TotalPartMassKg(), "TE OEW total mass kg");
            TestRunner.AssertEqual(1.0f, Hc90Domain.ArmorTier, "mandatory ArmorTier invariant");
        });

        TestRunner.Run("Every weapon mount stands on a part of its own that can be shot away", () =>
        {
            var used = new System.Collections.Generic.HashSet<string>();
            foreach (Hc90Mount mount in new[] { Hc90Domain.Ciws, Hc90Domain.Laser, Hc90Domain.SamMount, Hc90Domain.Cells })
            {
                TestRunner.Assert(System.Array.Exists(Hc90Domain.ExteriorParts, p => p.Name == mount.Part && !p.Critical), mount.Part + " is a part");
                TestRunner.Assert(used.Add(mount.Part), mount.Part + " carries one weapon");
            }
        });

        TestRunner.Run("A deck shuttle stays on its run, reaches both ends and never jumps", () =>
        {
            float low = 99f, high = -99f, last = Hc90Domain.ShuttleAt(0f, 14.5f, 2);
            for (float t = 0.1f; t < 200f; t += 0.1f)
            {
                float at = Hc90Domain.ShuttleAt(t, 14.5f, 2);
                TestRunner.Assert(System.Math.Abs(at - last) < 0.1f, "no jump at " + t);
                low = System.Math.Min(low, at); high = System.Math.Max(high, at); last = at;
            }
            TestRunner.Assert(low == 0f && high == 14.5f, "both ends reached: " + low + ".." + high);
        });

        TestRunner.Run("The deck clamps cover every pad and nothing under or beside the ship", () =>
        {
            TestRunner.Assert(Hc90Domain.OverDeck(24f, 1.5f, 70f) && Hc90Domain.OverDeck(-46f, 2f, -42f), "bow spot and outer pad");
            TestRunner.Assert(!Hc90Domain.OverDeck(0f, -6f, 0f) && !Hc90Domain.OverDeck(73f, 2f, 21f), "hangar and rotor");
            TestRunner.Assert(Hc90Domain.ClampCloseThrottle < Hc90Domain.ClampReleaseThrottle, "clamps do not chatter");
        });

        TestRunner.Run("Launchers hold fire through a rotor and nowhere else", () =>
        {
            // From the aft starboard launcher, in the frame of the pod beside it (pod 36 m outboard, 10 m ahead)
            TestRunner.Assert(Hc90Domain.CrossesRotor(-36f, -7f, -10f, 0.92f, 0.3f, 0.26f), "up through the upper disc");
            TestRunner.Assert(Hc90Domain.CrossesRotor(-36f, -7f, -10f, 0.97f, 0.03f, 0.2f), "flat through the lower disc");
            TestRunner.Assert(!Hc90Domain.CrossesRotor(-36f, -7f, -10f, 0.57f, 0.2f, -0.8f), "astern is clear");
            TestRunner.Assert(!Hc90Domain.CrossesRotor(-36f, -7f, -10f, 0f, 1f, 0f), "straight up is clear");
            TestRunner.Assert(!Hc90Domain.CrossesRotor(-36f, -7f, -10f, -0.92f, 0.3f, -0.26f), "away from the pod is clear");
        });

        TestRunner.Run("ResolveLivery strictly selects BDF or PALA", () =>
        {
            TestRunner.AssertEqual(Hc90LiveryKind.Bdf, Hc90Domain.ResolveLivery("Boscali", null), "default BDF");
            TestRunner.AssertEqual(Hc90LiveryKind.Pala, Hc90Domain.ResolveLivery("PALA", null), "faction PALA");
            TestRunner.AssertEqual(Hc90LiveryKind.Bdf, Hc90Domain.ResolveLivery("PALA", "BDF"), "explicit livery wins over faction");
            TestRunner.AssertEqual(Hc90LiveryKind.Pala, Hc90Domain.ResolveLivery("Boscali", "PALA"), "explicit PALA livery");
        });

        TestRunner.Run("Tilt schedule locks 0 deg below 30 m AGL or hover-lock and ramps 0..24 deg", () =>
        {
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeTargetTiltDeg(80f, 20f, false), "locked below 30 m AGL");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeTargetTiltDeg(80f, 200f, true), "locked in hover-lock");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeTargetTiltDeg(18f, 200f, false), "0 deg at or below 18 m/s");
            float mid = Hc90Domain.ComputeTargetTiltDeg(45f, 200f, false);
            TestRunner.Assert(mid > 11f && mid < 13f, "smoothstep midpoint near 12 deg: " + mid);
            TestRunner.AssertEqual(24f, Hc90Domain.ComputeTargetTiltDeg(72f, 200f, false), "full 24 deg at 72 m/s");
            TestRunner.AssertEqual(24f, Hc90Domain.ComputeTargetTiltDeg(92f, 500f, false), "clamped at 24 deg");
        });

        TestRunner.Run("OEI bus power fraction tracks 8 pod health values", () =>
        {
            TestRunner.AssertEqual(1f, Hc90Domain.ComputeBusPowerFraction(new[] { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f }), "all healthy");
            TestRunner.AssertEqual(0.75f, Hc90Domain.ComputeBusPowerFraction(new[] { 1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f }), "2 pods lost");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeBusPowerFraction(new[] { 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }), "all lost");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeBusPowerFraction(new[] { 0.04f, 0.04f, 0.04f, 0.04f, 0.04f, 0.04f, 0.04f, 0.04f }), "below 0.05 floor");
        });

        TestRunner.Run("Pontoon buoyancy is zero airborne and positive/clamped submerged", () =>
        {
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeBuoyancyAccel(0f, -5f), "dry");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeBuoyancyAccel(-1f, -5f), "above waterline");
            float a = Hc90Domain.ComputeBuoyancyAccel(1.5f, 0f);
            TestRunner.Assert(a > 12f && a < 13f, "static buoyancy at 1.5 m submergence: " + a);
            TestRunner.AssertEqual(22f, Hc90Domain.ComputeBuoyancyAccel(5f, -10f), "clamped at 22 m/s^2");
        });

        TestRunner.Run("Hangar host filter admits heavy airbases only", () =>
        {
            TestRunner.Assert(Hc90Domain.IsHangarHostKey("CargoJet1"), "CargoJet1 host");
            TestRunner.Assert(Hc90Domain.IsHangarHostKey("Darkreach"), "Darkreach host");
            TestRunner.Assert(Hc90Domain.IsHangarHostKey("QuadVTOL1"), "QuadVTOL1 host");
            TestRunner.Assert(!Hc90Domain.IsHangarHostKey("SmallFighter1"), "reject light fighter");
            TestRunner.Assert(!Hc90Domain.IsHangarHostKey("Fighter1"), "reject fighter");
            TestRunner.Assert(!Hc90Domain.IsHangarHostKey("AttackHelo1"), "reject attack helo");
            TestRunner.AssertEqual(120f, Hc90Domain.AirStartHeightM, "air-start height clears hangar");
            TestRunner.AssertEqual(35f, Hc90Domain.AirStartSpeedMs, "air-start forward speed");
        });

        TestRunner.Run("Fuel burn profile matches 8x58 MW turbine-electric hover, cruise, idle afloat, and starvation", () =>
        {
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeFuelBurnKgPerSec(0f, 1f, 0f, false), "zero bus MW burns 0");
            TestRunner.AssertEqual(0f, Hc90Domain.ComputeFuelBurnKgPerSec(-10f, 1f, 50f, false), "negative bus MW burns 0");

            float fullHover = Hc90Domain.ComputeFuelBurnKgPerSec(Hc90Domain.MaxBusMw, 1f, 0f, false);
            TestRunner.Assert(fullHover > 21.5f && fullHover < 22.5f, "full hover burn ~22 kg/s: " + fullHover);
            float hoverHours = Hc90Domain.TotalFuelKg / fullHover / 3600f;
            TestRunner.Assert(hoverHours > 2.8f && hoverHours < 3.1f, "full hover endurance ~2.95 hr: " + hoverHours);

            float cruise = Hc90Domain.ComputeFuelBurnKgPerSec(Hc90Domain.MaxBusMw, 1f, 72f, false);
            TestRunner.Assert(cruise > 10.5f && cruise < 11.5f, "compound cruise burn ~11 kg/s: " + cruise);
            float cruiseHours = Hc90Domain.TotalFuelKg / cruise / 3600f;
            TestRunner.Assert(cruiseHours > 5.7f && cruiseHours < 6.1f, "cruise endurance ~5.9 hr: " + cruiseHours);

            float idleAfloat = Hc90Domain.ComputeFuelBurnKgPerSec(Hc90Domain.MaxBusMw, 0f, 0f, true);
            TestRunner.Assert(idleAfloat > 2.0f && idleAfloat < 2.4f, "idle afloat burn ~2.2 kg/s: " + idleAfloat);

            float halfBusHover = Hc90Domain.ComputeFuelBurnKgPerSec(Hc90Domain.MaxBusMw * 0.5f, 1f, 0f, false);
            TestRunner.Assert(halfBusHover > 10.5f && halfBusHover < 11.5f, "half bus hover scales linearly: " + halfBusHover);

            TestRunner.Assert(idleAfloat < cruise && cruise < fullHover, "idle afloat < cruise < hover");
        });

        TestRunner.Run("Surface envelope separates ocean flotation from high-elevation terrain", () =>
        {
            Hc90Domain.ComputeSurfaceEnvelope(11.55f, 11.55f, 5f,
                out float seaGround, out bool seaOverWater, out float seaSub, out bool seaAfloat, out float seaMinAlt);
            TestRunner.AssertEqual(0f, seaGround, "sea groundY is 0");
            TestRunner.Assert(seaOverWater, "over ocean water");
            TestRunner.Assert(seaSub > 1.0f && seaSub < 1.3f, "pontoon draft submergence: " + seaSub);
            TestRunner.Assert(seaAfloat, "slow over water with draft is afloat");
            TestRunner.AssertEqual(Hc90Domain.WaterlineHeightM - 1.6f, seaMinAlt, "ocean min hold altitude");

            Hc90Domain.ComputeSurfaceEnvelope(11.55f, 11.55f, 30f,
                out _, out bool fastWater, out _, out bool fastAfloat, out _);
            TestRunner.Assert(fastWater && !fastAfloat, "fast hull over water is not afloat");

            Hc90Domain.ComputeSurfaceEnvelope(313.0f, 13.0f, 0f,
                out float landGround, out bool landOverWater, out float landSub, out bool landAfloat, out float landMinAlt);
            TestRunner.AssertEqual(300f, landGround, "high terrain groundY");
            TestRunner.Assert(!landOverWater, "300 m plateau is not over water");
            TestRunner.AssertEqual(0f, landSub, "no buoyancy submergence over land");
            TestRunner.Assert(!landAfloat, "never afloat over high terrain");
            TestRunner.AssertEqual(300f + Hc90Domain.HoverFloorM, landMinAlt, "terrain min hold altitude clears plateau");
        });

        TestRunner.Run("The legs stand the ship level on a slope, kneel onto the bow ramps and refuse broken ground", () =>
        {
            foreach (float slope in new[] { 0f, 2f, 4.3f })
            {
                TestRunner.Assert(Hc90Domain.LegsReach(100f, 100f + slope), "reaches over " + slope);
                float origin = Hc90Domain.StandAltitude(100f, 100f + slope, false) - Hc90Domain.LegStowedM;
                TestRunner.Assert(origin - 100f <= Hc90Domain.LegStrokeM && origin - 100f - slope >= 1f, "every foot down within its stroke at " + slope);
            }
            TestRunner.Assert(!Hc90Domain.LegsReach(100f, 105f), "5 m of slope is too much");
            float kneel = Hc90Domain.StandAltitude(100f, 100f, true);
            float ramp = Hc90Domain.BowRampDeg(kneel - 100f), high = Hc90Domain.BowRampDeg(Hc90Domain.SpawnOffsetY);
            TestRunner.Assert(ramp > 20f && ramp < 30f, "kneeling, a vehicle can climb the ramp: " + ramp);
            TestRunner.AssertEqual(65f, high, "standing tall the ramp hangs free");
            TestRunner.Assert(Hc90Domain.HoverFloorM > Hc90Domain.SpawnOffsetY + 0.2f, "legs up, the gear key still works at the lowest hover");
        });

        TestRunner.Run("A full-rate descent flares and touches down softly", () =>
        {
            float height = 120f, v = -14f;
            for (float t = 0f; t < 90f; t += 0.02f)
            {
                float want = Math.Max(-14f, Hc90Domain.FlareRate(height));
                v += Math.Max(-2.8f, Math.Min(2.8f, (want - v) * 0.85f)) * 0.02f;
                height += v * 0.02f;
                TestRunner.Assert(height > -0.3f, "does not go through the ground at " + t);
                if (height < 0.1f) TestRunner.Assert(v > -1f, "touches down at " + v);
            }
            TestRunner.Assert(Math.Abs(height) < 0.1f, "stands still in the end: " + height);
        });

        TestRunner.Run("A launched fighter rides the rails without a jump, clear of the rotors, and leaves fast enough to fly", () =>
        {
            foreach (float berth in new[] { 42f, 0f, -42f })
            {
                Hc90Domain.WingRide(0f, berth, out float px, out float pz, out float pyaw);
                TestRunner.Assert(px == Hc90Domain.BerthSideM && pz == berth && pyaw == -90f, "starts in its berth");
                float end = Hc90Domain.WingCycleS(berth);
                for (float t = 0.01f; t <= end; t += 0.01f)
                {
                    Hc90Domain.WingRide(t, berth, out float x, out float z, out float yaw);
                    float limit = t > Hc90Domain.WingFireS(berth) && t < Hc90Domain.WingReleaseS(berth) + 0.02f ? 0.8f : 0.2f;
                    TestRunner.Assert(Math.Abs(x - px) + Math.Abs(z - pz) < limit && Math.Abs(yaw - pyaw) < 1f, "no jump at " + t);
                    TestRunner.Assert(x + 7.05f < 53f && x >= Hc90Domain.LaneSideM - 0.01f, "stays on the rails at " + t);
                    TestRunner.Assert(Math.Abs(x - Hc90Domain.LaneSideM) < 0.01f || Math.Abs(z - berth) < 0.01f, "one track at a time at " + t);
                    px = x; pz = z; pyaw = yaw;
                }
                TestRunner.Assert(Math.Abs(px - Hc90Domain.BerthSideM) < 0.05f && Math.Abs(pz - berth) < 0.05f, "the carriage comes home");
            }
            TestRunner.Assert(Hc90Domain.CatapultSpeedMs > 70f && Hc90Domain.CatapultSpeedMs < 80f, "catapult speed " + Hc90Domain.CatapultSpeedMs);
        });
    }
}
