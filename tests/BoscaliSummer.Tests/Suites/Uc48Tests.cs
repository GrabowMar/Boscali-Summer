using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Uc48Tests
{
    private const float G = 9.81f, Rho = 1.225f;

    // Loaded mass of the mounts the presets use, kg, from the game's encyclopedia.
    private static readonly Dictionary<string, float> MountKg = new()
    {
        ["AB_Paratroopers_x8"] = 960f, ["AB_Paratroopers_x16"] = 1920f, ["Turret_12.7mm_door"] = 400f, ["RocketPod1_single"] = 127f,
        ["Rocket2_4Pod"] = 292f, ["IRMS1_single"] = 20f, ["IRMS1_double"] = 40f, ["AGM1_double_compact"] = 100f, ["ECMPod1"] = 200f,
        ["MunitionsPallet2"] = 1500f, ["FuelContainer1"] = 1500f, ["UGV1_SAM"] = 3500f, ["UGV1_grenade"] = 3000f,
    };

    public static void Run()
    {
        TestRunner.BeginSuite("UC-48 Bustard");
        TestRunner.Run("Parts form one tree with the design mass and balance", () =>
        {
            var seen = new HashSet<string>();
            float kg = 0f, moment = 0f, side = 0f;
            foreach (Uc48Domain.PartSpec part in Uc48Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
                kg += part.Kg; moment += part.Kg * part.X; side += part.Kg * part.Y;
            }
            TestRunner.AssertEqual(27, seen.Count, "parts");
            TestRunner.AssertNear(Uc48Domain.EmptyKg, kg, .5f, "empty mass");
            TestRunner.AssertNear(5.6f, moment / kg, .1f, "empty balance");
            TestRunner.AssertNear(0f, side / kg, 1e-4f, "sideways balance");
            TestRunner.AssertNear(36.2f, Uc48Domain.Parts.Where(p => p.WingFoil).Sum(p => p.WingArea), .1f, "wing area");
            TestRunner.Assert(Uc48Domain.Tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
            TestRunner.AssertNear(Uc48Domain.FuelKg, Uc48Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
        });
        TestRunner.Run("Presets stay inside the weight limit and the store lists", () =>
        {
            foreach (Uc48Domain.Preset preset in Uc48Domain.Presets)
            {
                float kg = Uc48Domain.EmptyKg + preset.Fuel * Uc48Domain.FuelKg + preset.Cargo.Sum(key => MountKg[key]);
                TestRunner.Assert(preset.Cargo.Sum(key => MountKg[key]) <= Uc48Domain.HoldKg, preset.Name + " overloads the hold");
                TestRunner.AssertEqual(preset.Hold == Uc48Domain.CargoMount, preset.Cargo.Length > 0, preset.Name + " cargo");
                void Load(string mount, int set, int count)
                {
                    if (mount == null) return;
                    TestRunner.Assert(Array.IndexOf(Uc48Domain.StoreSets[set].Mounts, mount) >= 0, preset.Name + " cannot carry " + mount);
                    if (mount != Uc48Domain.CargoMount) kg += count * MountKg[mount];
                }
                Load(preset.Hold, Uc48Domain.HoldSet, 1);
                Load(preset.Doors, Uc48Domain.DoorSet, 2);
                Load(preset.Inner, Uc48Domain.InnerSet, 2);
                Load(preset.Outer, Uc48Domain.OuterLeftSet, 2);
                TestRunner.Assert(kg <= Uc48Domain.MaxKg, $"{preset.Name} weighs {kg:F0} kg");
            }
            TestRunner.Assert(Uc48Domain.Presets.Any(p => p.FlownByAi), "the AI has nothing to fly");
        });
        TestRunner.Run("Flaps and wash carry the loaded plane at its landing speed", () =>
        {
            float idle = Slowest(Uc48Domain.MaxKg, 1f, 0f, true), asleep = Slowest(Uc48Domain.MaxKg, 1f, 0f, false);
            float power = Slowest(Uc48Domain.EmptyKg + 700f, Uc48Domain.FlapTakeoff, 19000f, true);
            TestRunner.Assert(idle < Uc48Domain.LandingSpeed, $"stalls at {idle:F1} m/s with idle engines");
            TestRunner.Assert(asleep > idle + 2f, $"lift propellers only buy {asleep - idle:F1} m/s");
            TestRunner.Assert(power is > 15f and < 28f, $"light take-off at {power:F1} m/s");
            float clean = Slowest(Uc48Domain.MaxKg, 0f, 0f, false);
            TestRunner.Assert(clean > 50f && clean < Uc48Domain.WakeSpeed, $"clean stall at {clean:F1} m/s must lie below the wake-up speed");
        });
        TestRunner.Run("Extra lift is continuous and vanishes with the flaps", () =>
        {
            TestRunner.AssertEqual(0f, Uc48Domain.ExtraLift(8f, 1f, 0f), "flaps up");
            foreach (float flap in new[] { .2f, Uc48Domain.FlapTakeoff, .8f, 1f })
                foreach (float tc in new[] { 0f, .7f, 2.6f })
                {
                    float last = Uc48Domain.ExtraLift(-30f, tc, flap);
                    for (float a = -29.5f; a <= 40f; a += .5f)
                    {
                        float now = Uc48Domain.ExtraLift(a, tc, flap);
                        TestRunner.Assert(Math.Abs(now - last) < .25f, $"jump at {a} deg, tc {tc}, flap {flap}");
                        TestRunner.Assert(now >= 0f, "negative extra lift");
                        last = now;
                    }
                }
            TestRunner.AssertNear(3.79f, Uc48Domain.CleanLift(0f) + Uc48Domain.ExtraLift(0f, 1f, 1f), .02f, "landing flaps, level, full wash");
        });
        TestRunner.Run("Flap schedule follows speed, throttle and the ground", () =>
        {
            TestRunner.AssertEqual(0f, Uc48Domain.FlapTarget(90f, .8f, false), "cruise");
            TestRunner.AssertEqual(1f, Uc48Domain.FlapTarget(40f, .5f, false), "approach");
            TestRunner.AssertNear(Uc48Domain.FlapTakeoff, Uc48Domain.FlapTarget(30f, 1f, false), 1e-5f, "climb-out");
            TestRunner.AssertNear(Uc48Domain.FlapTakeoff, Uc48Domain.FlapTarget(0f, 1f, true), 1e-5f, "line-up");
            TestRunner.AssertEqual(0f, Uc48Domain.FlapTarget(5f, .1f, true), "taxi");
            TestRunner.AssertEqual(1f, Uc48Domain.FlapTarget(25f, 0f, true), "landing roll");
        });
        TestRunner.Run("Lift propellers wake for slow flight and take-off only", () =>
        {
            TestRunner.Assert(!Uc48Domain.LiftPropsWanted(true, 0f, .5f, false), "taxi");
            TestRunner.Assert(Uc48Domain.LiftPropsWanted(true, 0f, 1f, false), "take-off");
            TestRunner.Assert(Uc48Domain.LiftPropsWanted(false, 50f, 0f, false), "approach at idle");
            TestRunner.Assert(!Uc48Domain.LiftPropsWanted(false, 90f, 1f, true), "cruise");
            TestRunner.Assert(Uc48Domain.LiftPropsWanted(false, 72f, .5f, true) && !Uc48Domain.LiftPropsWanted(false, 72f, .5f, false), "no flicker at the limit");
            TestRunner.AssertNear(1700f, Uc48Domain.LiftPropThrust(0f), .1f, "static");
            TestRunner.Assert(Uc48Domain.LiftPropThrust(70f) < 700f, "thrust falls with speed");
        });
        TestRunner.Run("Tail opens door first and holds the ramp level in flight", () =>
        {
            (float door, float legs, float ramp) = Uc48Domain.TailDoors(.3f, true);
            TestRunner.Assert(door > .7f && ramp <= 0f, "ramp moves before the door is clear");
            (door, legs, ramp) = Uc48Domain.TailDoors(1f, true);
            TestRunner.Assert(door == 1f && legs == 1f && ramp == 1f, "parked, open");
            (_, legs, ramp) = Uc48Domain.TailDoors(1f, false);
            TestRunner.AssertEqual(0f, legs, "legs stay up in flight");
            TestRunner.AssertNear(14.5f, ramp * 27.7f, .1f, "ramp level with the floor");
            (_, legs, _) = Uc48Domain.TailDoors(.34f, true);
            TestRunner.Assert(legs > .9f, "legs must carry before the ramp comes down");
        });
        TestRunner.Run("Every joint of the rig has a drive of its own", () =>
        {
            TestRunner.AssertEqual(-1, Uc48Domain.DriveFor("prop", "PropHub_R"), "stock propeller");
            TestRunner.Assert(Uc48Domain.DriveFor("aileron", "Flap_Out_Aft_L") != Uc48Domain.DriveFor("aileron", "Flap_Out_Aft_R"), "ailerons share a drive");
            TestRunner.AssertEqual(Uc48Domain.Needles.Length, Uc48Domain.Needles.Select(n => Uc48Domain.DriveFor("needle", n)).Distinct().Count(), "needles");
            TestRunner.Assert(Uc48Domain.Needles.All(n => Uc48Domain.DriveFor("needle", n) < Uc48Domain.DriveCount), "drive count");
            bool threw = false;
            try { Uc48Domain.DriveFor("wings", "x"); } catch (ArgumentException) { threw = true; }
            TestRunner.Assert(threw, "an unknown drive must not pass");
        });
        TestRunner.Run("Gear carries the full load inside its travel", () =>
        {
            float main = Uc48Domain.MaxKg * .9f * G / 2f / Uc48Domain.MainGear.Spring, nose = Uc48Domain.MaxKg * .15f * G / Uc48Domain.NoseGear.Spring;
            TestRunner.Assert(main < Uc48Domain.MainGear.MaxCompression * .6f, $"main leg sinks {main:F2} m");
            TestRunner.Assert(nose < Uc48Domain.NoseGear.MaxCompression * .6f, $"nose leg sinks {nose:F2} m");
            TestRunner.AssertNear(0f, Uc48Domain.LinkAngle(.30f), .01f, "straight link");
            TestRunner.AssertNear(60f, Uc48Domain.LinkAngle(.15f), .01f, "folded link");
            TestRunner.AssertNear(120f, Uc48Domain.LinkAngle(-.15f), .01f, "link folded past the middle");
            TestRunner.Assert(Uc48Domain.NoseSteerLock(1f) > 39f && Uc48Domain.NoseSteerLock(30f) < 5f, "steering lock");
        });
        TestRunner.EndSuite();
    }

    // Lowest speed at which the wing still carries the plane, over all angles of attack. thrust: one main propeller.
    private static float Slowest(float kg, float flap, float thrust, bool liftProps)
    {
        for (float v = 10f; v < 90f; v += .25f)
        {
            float q = .5f * Rho * v * v, best = 0f;
            float tcIn = thrust / (q * Uc48Domain.InnerPanel);
            float tcOut = liftProps ? 4f * Uc48Domain.LiftPropThrust(v) / (q * Uc48Domain.OuterPanel) : 0f;
            for (float a = 0f; a <= 20f; a += .5f)
                best = Math.Max(best, 2f * q * ((Uc48Domain.InnerPanel + Uc48Domain.OuterPanel) * Uc48Domain.CleanLift(a)
                    + Uc48Domain.InnerPanel * Uc48Domain.ExtraLift(a, tcIn, flap) + Uc48Domain.OuterPanel * Uc48Domain.ExtraLift(a, tcOut, flap)));
            if (best >= kg * G) return v;
        }
        return 90f;
    }
}
