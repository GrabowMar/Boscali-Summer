using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Fs83DomainTests
{
    private const float G = 9.81f, Rho = 1.225f, MainAxleZ = -.92f, BayZ = .18f, FinCant = 42f;

    public static void Run()
    {
        TestRunner.BeginSuite("FS-83 Starling");
        TestRunner.Run("Parts form one tree with the design mass and balance, tanks sit on parts", () =>
        {
            var seen = new HashSet<string>();
            foreach (Jf45Domain.PartSpec part in Fs83Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
            }
            TestRunner.AssertNear(Fs83Domain.EmptyKg, Fs83Domain.Parts.Sum(p => p.Kg), .5f, "empty mass");
            TestRunner.AssertNear(0f, Fs83Domain.Parts.Sum(p => p.Kg * p.X), .01f, "sideways balance");
            TestRunner.AssertNear(Fs83Domain.FuelKg, Fs83Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
            TestRunner.Assert(Fs83Domain.Tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
        });
        TestRunner.Run("The balance stays ahead of the lift at every fuel state, and the nose wheel stays on the ground", () =>
        {
            float lift = 0f, area = 0f;
            foreach (Jf45Domain.PartSpec p in Fs83Domain.Parts) { float a = p.WingArea * Share(p); area += a; lift += a * p.Z; }
            foreach (float fuel in new[] { 0f, .3f, 1f })
            foreach (float stores in new[] { 0f, 750f })
            foreach ((int top, int tips) in new[] { (0, 0), (2, 0), (0, 2), (2, 2), (0, 1) })
            {
                string how = $"with fuel {fuel}, stores {stores}, drones {top}+{tips}";
                float ahead = Balance(fuel, stores, top, tips) - lift / area;
                TestRunner.Assert(ahead > .05f && ahead < .6f, $"the balance is {ahead:F2} m ahead {how}");
                float nose = (Balance(fuel, stores, top, tips) - MainAxleZ) / Fs83Domain.Wheelbase;
                TestRunner.Assert(nose > .08f && nose < .24f, $"the nose wheel carries {nose:P0} {how}");
            }
        });
        TestRunner.Run("The legs carry every weight with travel left", () =>
        {
            foreach (float kg in new[] { Fs83Domain.EmptyKg, Fs83Domain.MaxKg })
            {
                float nose = (Balance(1f, 0f) - MainAxleZ) / Fs83Domain.Wheelbase;
                Check(Fs83Domain.NoseGear, kg * nose, "nose");
                Check(Fs83Domain.MainGear, kg * (1f - nose) / 2f, "main");
            }
            static void Check(Jf45Domain.GearSpec leg, float kg, string name)
            {
                float sink = kg * G / leg.Spring;
                TestRunner.Assert(Math.Abs(sink - leg.Sag) < .06f && sink < .6f * leg.MaxCompression, $"{name} leg sinks {sink:F3} m");
            }
        });
        TestRunner.Run("It stalls where its papers say, and flies at its landing speed", () =>
        {
            float area = Fs83Domain.Parts.Sum(p => p.WingArea * Share(p));
            float stall = (float)Math.Sqrt(14478f * G / (.5f * Rho * area * Fs83Domain.FoilLift.Max())) * 3.6f;
            TestRunner.AssertNear(Fs83Domain.StallKmh, stall, 12f, "stall speed at the normal weight");
            TestRunner.Assert(Fs83Domain.LandingSpeed > stall / 3.6f * 1.1f, "landing speed");
        });
        TestRunner.Run("Stations are in order and the presets fit them", () =>
        {
            for (int i = 0; i < Fs83Domain.Stations.Length; i++) TestRunner.AssertEqual(i, Fs83Domain.Stations[i].Index, "station order");
            foreach (Jf45Domain.Preset preset in Fs83Domain.Presets)
            {
                TestRunner.AssertEqual(Fs83Domain.Stations.Length, preset.Keys.Length, preset.Name + " stations");
                for (int i = 0; i < preset.Keys.Length; i++)
                    TestRunner.Assert(preset.Keys[i] == null || Fs83Domain.Stations[i].MountKeys.Contains(preset.Keys[i]), preset.Name + ": " + preset.Keys[i]);
            }
            string Drones(Jf45Domain.Preset p) => (p.Keys[Fs83Domain.BackSet] != null ? "top" : "") + (p.Keys[Fs83Domain.TipSet] != null ? "tips" : "");
            foreach (string way in new[] { "", "top", "tips", "toptips" })
                TestRunner.Assert(Fs83Domain.Presets.Any(p => Drones(p) == way), "no preset for drones: " + way);
        });
        Drones();
    }

    private static void Drones()
    {
        TestRunner.Run("The heaviest load stays within the papers, and the g limit falls with every pair", () =>
        {
            TestRunner.Assert(Fs83Domain.EmptyKg + Fs83Domain.FuelKg + 4 * Fs83Domain.DroneKg + 750f <= Fs83Domain.MaxKg, "heaviest take-off");
            TestRunner.Assert(Fs83Domain.GLimitWith(true, true) < Fs83Domain.GLimitWith(true, false) && Fs83Domain.GLimitWith(false, true) < Fs83Domain.GLimitWith(false, false), "g limits");
        });
        TestRunner.Run("One key lets the drones go, calls them home and waves them off", () =>
        {
            TestRunner.AssertEqual(DroneOrder.Launch, Fs83Domain.Order(4, 0, 0), "all aboard");
            TestRunner.AssertEqual(DroneOrder.Launch, Fs83Domain.Order(2, 0, 2), "a pair aboard, a pair away");
            TestRunner.AssertEqual(DroneOrder.Recall, Fs83Domain.Order(0, 0, 2), "all away");
            TestRunner.AssertEqual(DroneOrder.WaveOff, Fs83Domain.Order(1, 1, 0), "one docked, one still coming");
            TestRunner.AssertEqual(DroneOrder.None, Fs83Domain.Order(0, 0, 0), "none left");
        });
        TestRunner.Run("Drones leave and come home only where that is safe, and slow enough for them", () =>
        {
            TestRunner.AssertEqual(null, Fs83Domain.LaunchRefusal(200f, 1000f, 1f, false), "level flight");
            TestRunner.AssertEqual(null, Fs83Domain.LaunchRefusal(200f, 1000f, 4f, false), "a 4 g turn, as flown in the split test");
            foreach (string no in new[]
                     {
                         Fs83Domain.LaunchRefusal(200f, 1000f, 1f, true), Fs83Domain.LaunchRefusal(200f, 100f, 1f, false), Fs83Domain.LaunchRefusal(60f, 1000f, 1f, false),
                         Fs83Domain.LaunchRefusal(400f, 1000f, 1f, false), Fs83Domain.LaunchRefusal(200f, 1000f, 6f, false), Fs83Domain.LaunchRefusal(200f, 1000f, -1f, false),
                         Fs83Domain.RejoinRefusal(170f, 3000f, true), Fs83Domain.RejoinRefusal(170f, 500f, false), Fs83Domain.RejoinRefusal(100f, 3000f, false),
                         Fs83Domain.RejoinRefusal(250f, 3000f, false),
                     }) TestRunner.Assert(no != null, "should have been refused");
            TestRunner.AssertEqual(null, Fs83Domain.RejoinRefusal(170f, 3000f, false), "a calm cruise");
            TestRunner.AssertEqual(null, Fs83Domain.RejoinRefusal(215f, 3000f, false, true), "one on its way home bears a drift off the speed");
            TestRunner.AssertEqual("TOO FAST", Fs83Domain.RejoinRefusal(230f, 3000f, false, true), "but not a dash");
            TestRunner.AssertEqual(0f, Fs83Domain.LoneLift(200f, 3f, true), "a pair is in balance");
            TestRunner.AssertEqual(0f, Fs83Domain.LoneLift(60f, 1f, false), "on the ground the wheels bear a lone drone");
            TestRunner.AssertEqual(55299, (int)Math.Round(Fs83Domain.LoneLift(200f, 3f, false)), "in a turn it carries itself");
            TestRunner.Assert(Fs83Domain.RejoinMaxKmh / 3.6f < Fs83dDomain.MaxSpeedMs - 40f, "a drone can still catch up");
        });
        TestRunner.Run("Joined, the drones pull in pairs at the fighter's throttle, and its nozzles can trim their push", () =>
        {
            float reheat = Fs83Domain.DryThrustN * 2f * 1.5f;
            TestRunner.AssertEqual(0f, Fs83Domain.JoinedThrust(reheat, false), "a drone without its opposite number would swing the nose");
            TestRunner.AssertEqual(0f, Fs83Domain.JoinedThrust(0f, true), "throttle shut");
            TestRunner.AssertNear(Fs83dDomain.ThrustN, Fs83Domain.JoinedThrust(Fs83Domain.DryThrustN * 2f, true), 1f, "full dry throttle");
            TestRunner.AssertNear(Fs83dDomain.ThrustN * 1.5f, Fs83Domain.JoinedThrust(reheat, true), 1f, "reheat");
            float up = Fs83Domain.Parts.Single(p => p.Name == "BackMount_R").Y, engine = -Fs83Domain.Parts.First(p => p.Name.StartsWith(Jf45Domain.EnginePart, StringComparison.Ordinal)).Z;
            double trim = Math.Asin(2f * Fs83dDomain.ThrustN * up / (2f * Fs83Domain.DryThrustN * engine)) * 180.0 / Math.PI;
            TestRunner.Assert(trim < 5.0, $"{trim:F1} degrees of nozzle hold the nose against the pair on top");
        });
        TestRunner.Run("A salvo takes one missile from every aircraft before the second of any", () =>
        {
            int[] order = Enumerable.Range(0, 10).Select(i => Fs83Domain.FiringOrder(true, i / 2, i % 2)).ToArray(); // four drones and the fighter, two each
            TestRunner.AssertEqual(10, order.Distinct().Count(), "every missile has a turn of its own");
            TestRunner.Assert(Enumerable.Range(0, 5).Max(c => order[c * 2]) < Enumerable.Range(0, 5).Min(c => order[c * 2 + 1]), "first ones first");
            TestRunner.Assert(Fs83Domain.FiringOrder(false, 0, 0) < order.Min() && Fs83Domain.FiringOrder(false, 0, 9) < order.Min(), "empty rails stand before the loaded");
        });
        TestRunner.Run("The drone has its design mass and balance, stands on its legs and stalls where its papers say", () =>
        {
            float kg = Fs83dDomain.Parts.Sum(p => p.Kg), area = Fs83dDomain.Parts.Sum(p => p.WingArea);
            TestRunner.AssertNear(Fs83dDomain.EmptyKg, kg, .5f, "empty mass");
            float full = Fs83dDomain.Parts.Sum(p => p.Kg * p.Z), ahead = full / kg - Fs83dDomain.Parts.Sum(p => p.WingArea * p.Z) / area;
            TestRunner.Assert(Math.Abs(full / kg) < .06f, $"it balances {full / kg:F2} m off its origin");
            TestRunner.Assert(ahead > .02f && ahead < .5f, $"the balance is {ahead:F2} m ahead of the lift");
            float stall = (float)Math.Sqrt(Fs83dDomain.FullKg * G / (.5f * Rho * area * Fs83Domain.FoilLift.Max())) * 3.6f;
            TestRunner.AssertNear(Fs83dDomain.StallKmh, stall, 12f, "stall speed");
            float sink = Fs83dDomain.FullKg * G / (Fs83dDomain.NoseGear.Spring + 2f * Fs83dDomain.MainGear.Spring);
            TestRunner.Assert(sink < .6f * Fs83dDomain.NoseGear.MaxCompression, $"the legs sink {sink:F3} m");
        });
    }

    // The fins lean outwards: a panel tilted by an angle meets the flow at its cosine and lifts upwards with its cosine again.
    private static float Share(Jf45Domain.PartSpec p) =>
        p.Name.StartsWith("VTail", StringComparison.Ordinal) || p.Name.StartsWith("Rudder", StringComparison.Ordinal)
            ? (float)Math.Pow(Math.Cos(FinCant * Math.PI / 180.0), 2) : 1f;

    private static float Balance(float fuel, float stores, int top = 0, int tips = 0)
    {
        float At(string part) => Fs83Domain.Parts.Single(p => p.Name == part).Z;
        float kg = stores, moment = stores * BayZ;
        kg += (top + tips) * Fs83Domain.DroneKg;
        moment += (top * At("BackMount_R") + tips * At("DockTip_R")) * Fs83Domain.DroneKg;
        foreach (Jf45Domain.PartSpec p in Fs83Domain.Parts) { kg += p.Kg; moment += p.Kg * p.Z; }
        foreach ((string part, float mass) in Fs83Domain.Tanks)
        {
            kg += mass * fuel;
            moment += mass * fuel * At(part);
        }
        return moment / kg;
    }
}
