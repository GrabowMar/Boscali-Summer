using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Rh68DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("RH-68 Sparrowhawk: compound helicopter, parts, torque, gear, signature");

        TestRunner.Run("Identity stays what saves and the network know", () =>
        {
            TestRunner.AssertEqual("BS_RH68Sparrowhawk", Rh68Specs.JsonKey, "key");
            TestRunner.AssertEqual(0x42535238, Rh68Specs.PrefabHash, "prefab hash");
            TestRunner.AssertEqual(1.0f, Rh68Specs.ArmorTier, "armour tier");
            TestRunner.AssertEqual("UtilityHelo1", Rh68Specs.DonorKey, "donor");
            TestRunner.AssertEqual("AttackHelo1", Rh68Specs.HangarReferenceKey, "hangars");
            TestRunner.AssertEqual(3, Rh68Specs.SupplyLimit, "supply");
        });

        TestRunner.Run("Parts: 22, parents first, masses add up", () =>
        {
            TestRunner.AssertEqual(22, Rh68Parts.All.Length, "parts");
            var seen = new HashSet<string>();
            float mass = 0f, wing = 0f;
            foreach (Rh68PartSpec part in Rh68Parts.All)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " hangs on a part before it");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " only once");
                TestRunner.Assert(part.MassKg > 0f && part.Toughness > 0f, part.Name + " has mass and strength");
                if (part.Name.EndsWith("_L", StringComparison.Ordinal))
                {
                    Rh68PartSpec twin = Array.Find(Rh68Parts.All, p => p.Name == part.Name.Substring(0, part.Name.Length - 1) + "R");
                    TestRunner.Assert(twin.MassKg == part.MassKg && twin.WingArea == part.WingArea && twin.DragArea == part.DragArea, part.Name + " like its twin");
                }
                mass += part.MassKg;
                wing += part.WingArea;
            }
            TestRunner.Assert(Math.Abs(mass - Rh68Specs.EmptyMassKg) < .5f, "sum " + mass);
            TestRunner.Assert(wing > 10f && wing < 13f, "wing area " + wing);
            TestRunner.Assert(Rh68Specs.EmptyMassKg + Rh68Specs.CrewKg + Rh68Specs.FuelCapacityKg < Rh68Specs.MaxMassKg, "room for weapons");
        });

        TestRunner.Run("The propellers hold the rotor's torque", () =>
        {
            TestRunner.Assert(Rh68Math.TorqueHeld(1f, 1f, 0f) > .999f, "hover, whole: nothing turns");
            TestRunner.Assert(Math.Abs(Rh68Math.TorqueHeld(1f, 0f, 0f) - .5f) < .001f, "one gone: half is left");
            TestRunner.AssertEqual(0f, Rh68Math.TorqueHeld(0f, 0f, 0f), "both gone: nothing holds");
            TestRunner.Assert(Rh68Math.TorqueHeld(0f, 0f, 60f) > .999f, "fast: the tail holds");
            float last = 0f;
            for (float v = 0f; v <= 80f; v += 5f)
            {
                float held = Rh68Math.TorqueHeld(1f, 0f, v);
                TestRunner.Assert(held >= last && held <= 1f, "more with speed, never too much");
                last = held;
            }
            float share = Rh68Math.HoldingThrust(18500f, Rh68Specs.PropArmM, 12000f);
            TestRunner.Assert(share > .28f && share < .36f, "about a third of their thrust in the hover: " + share);
        });

        TestRunner.Run("The propellers drive it to its top speed and no further", () =>
        {
            float drag = 0f;
            foreach (Rh68PartSpec part in Rh68Parts.All) drag += part.DragArea;
            float Need(float v) => .5f * 1.225f * v * v * drag;
            float Both(float v) => 2f * Rh68Math.PropThrust(1f, 1f, 1f, 1f, v);
            TestRunner.Assert(Both(100f) > Need(100f) * .8f, "near top speed: " + Both(100f) + " N against " + Need(100f));
            TestRunner.Assert(Both(140f) < Need(140f), "never 500 km/h");
            TestRunner.AssertEqual(0f, Rh68Math.PropThrust(0f, 1f, 1f, 1f, 50f), "flat blades");
            TestRunner.AssertEqual(0f, Rh68Math.PropThrust(1f, 1f, 0f, 1f, 50f), "shot away");
            TestRunner.AssertEqual(0f, Rh68Math.PropThrust(1f, 0f, 1f, 1f, 50f), "rotor stopped");
            TestRunner.AssertEqual(-3500f, Rh68Math.PropThrust(-1f, 1f, 1f, 1f, 0f), "half as much backwards");
            TestRunner.Assert(Rh68Math.PropThrust(1f, 1f, 1f, .5f, 100f) < .51f * Rh68Specs.PropThrustN, "one engine");
        });

        TestRunner.Run("Lift of the donor's rotor carried over", () =>
        {
            float tip = Rh68Specs.RotorRpm * (float)Math.PI / 30f * Rh68Specs.RotorRadiusM;
            TestRunner.Assert(Math.Abs(tip - 195f) < 1f, "tip speed " + tip);
            TestRunner.Assert(Math.Abs(Rh68Math.LiftScale(Rh68Specs.MaxMassKg, tip) - 1.1f) < .001f, "same load, same tip: a tenth in reserve");
            TestRunner.Assert(Rh68Math.LiftScale(3650f, 215f) > Rh68Math.LiftScale(3650f, 195f), "a faster donor needs more blade here");
            TestRunner.AssertEqual(1f, Rh68Math.LiftScale(0f, 0f), "unknown donor: unchanged");
        });

        TestRunner.Run("Presets stay under the greatest weight by taking less fuel", () =>
        {
            TestRunner.AssertEqual(1f, Rh68Math.FuelThatFits(1f, 400f), "light stores: full tank");
            TestRunner.AssertEqual(.8f, Rh68Math.FuelThatFits(.8f, 300f), "never more than asked");
            for (float stores = 0f; stores <= 1000f; stores += 50f)
            {
                float fuel = Rh68Math.FuelThatFits(1f, stores);
                TestRunner.Assert(Rh68Math.TakeoffMass(fuel, stores) <= Rh68Specs.MaxMassKg + .5f, stores + " kg of stores: " + Rh68Math.TakeoffMass(fuel, stores));
            }
            TestRunner.Assert(Rh68Math.FuelThatFits(1f, 700f) > .55f, "700 kg of stores still leave half a tank");
        });

        TestRunner.Run("Trailing arm follows the spring", () =>
        {
            TestRunner.Assert(Math.Abs(Rh68Math.ArmTurnDeg(0f)) < .001f, "as modelled");
            float ten = Rh68Math.ArmTurnDeg(.10f);
            TestRunner.Assert(ten > 8.5f && ten < 9.6f, "10 cm are about 9 degrees: " + ten);
            TestRunner.Assert(Rh68Math.ArmTurnDeg(-.07f) < -4f, "it hangs in the air");
            TestRunner.Assert(Rh68Math.ArmTurnDeg(5f) < 120f, "never out of range");
        });

        TestRunner.Run("Terrain following steers the climb", () =>
        {
            const float target = Rh68StealthSuiteState.TfrTargetAglM;
            TestRunner.Assert(Math.Abs(Rh68Math.TerrainCollective(target, 200f, 0f, target)) < .001f, "at its height it adds nothing");
            TestRunner.Assert(Rh68Math.TerrainCollective(60f, 10f, 0f, target) > .2f, "a ridge ahead: climb");
            TestRunner.Assert(Rh68Math.TerrainCollective(90f, 90f, 0f, target) < -.1f, "too high: sink");
            TestRunner.Assert(Rh68Math.TerrainCollective(90f, 90f, -30f, target) > .2f, "never a dive it cannot catch");
        });

        TestRunner.Run("Signature adds up", () =>
        {
            TestRunner.AssertEqual(Rh68StealthSuiteState.RcsCleanCruise, Rh68StealthSuiteState.ComputeRcs(false, false, 0), "clean");
            float all = Rh68StealthSuiteState.ComputeRcs(true, true, 2);
            TestRunner.Assert(Math.Abs(all - .062f) < .0001f, "lids, gear, two pylons: " + all);
        });

        TestRunner.Run("Transmitter, light strip and laser", () =>
        {
            var suite = new Rh68StealthSuiteState();
            TestRunner.Assert(!suite.RadarAllowed, "silent at the start");
            suite.FollowRadar(true);
            TestRunner.AssertEqual(Rh68EmconMode.ActiveAesa, suite.EmconMode, "the game's radar key counts");
            suite.SetEmcon(Rh68EmconMode.EmconSilent);
            suite.Step(.02f, true, false, false, 0, false);
            TestRunner.Assert(!suite.ChineLedsLit, "strip out when silent");
            for (int i = 0; i < 500; i++) suite.Step(.02f, true, false, false, 0, true);
            TestRunner.Assert(suite.DircmCharge < .5f, "the laser runs down");
            bool cooled = false;
            for (int i = 0; i < 1000; i++) { suite.Step(.02f, true, false, false, 0, false); cooled |= !suite.DircmOverheated; }
            TestRunner.Assert(cooled && suite.DircmCharge > .99f, "and recovers");
        });

        TestRunner.Run("Two skins; anything unknown is BDF", () =>
        {
            TestRunner.AssertEqual(2, Enum.GetValues(typeof(Rh68LiveryKind)).Length, "kinds");
            TestRunner.AssertEqual(Rh68LiveryKind.Bdf, Rh68Liveries.Resolve("Primeva", "BDF"), "the chosen one wins");
            TestRunner.AssertEqual(Rh68LiveryKind.Pala, Rh68Liveries.Resolve("Boscali", "PALA"), "also the other way");
            TestRunner.AssertEqual(Rh68LiveryKind.Pala, Rh68Liveries.Resolve("Primeva", null), "side of the pilot");
            TestRunner.AssertEqual(Rh68LiveryKind.Bdf, Rh68Liveries.Resolve("Boscali", ""), "side of the pilot");
            TestRunner.AssertEqual(Rh68LiveryKind.Bdf, Rh68Liveries.Resolve(null, "Halyard Two-Tone Ghost & Charcoal"), "a paint that is gone");
        });

        TestRunner.EndSuite();
    }
}
