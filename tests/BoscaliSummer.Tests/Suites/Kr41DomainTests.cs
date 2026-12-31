using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Kr41DomainTests
{
    private const float G = 9.81f, MeanChord = 4.22f, Rho = 1.225f;

    // Weight and place of what hangs on it: nothing, eight missiles inside, the same with tanks and missiles on the pylons.
    private static readonly (float kg, float z)[] Loads = { (0f, 0f), (1160f, .95f), (4120f, -.49f) };

    public static void Run()
    {
        TestRunner.BeginSuite("KR-41 Koshchei-II");
        TestRunner.Run("Parts form one tree with the design mass and balance, tanks sit on parts", () =>
        {
            var seen = new HashSet<string>();
            foreach (Kr41Domain.PartSpec part in Kr41Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
            }
            TestRunner.AssertEqual(17, seen.Count, "parts");
            TestRunner.AssertNear(Kr41Domain.EmptyKg, Kr41Domain.Parts.Sum(p => p.Kg), .5f, "empty mass");
            TestRunner.AssertNear(0f, Kr41Domain.Parts.Sum(p => p.Kg * p.X), .01f, "sideways balance");
            TestRunner.AssertNear(Kr41Domain.FuelKg, Kr41Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
            TestRunner.Assert(Kr41Domain.Tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
        });
        TestRunner.Run("The nose stays ahead of the lift at every fuel state, and the nose wheel stays on the ground", () =>
        {
            foreach (float fuel in new[] { 0f, .15f, .5f, 1f })
            foreach ((float kg, float z) stores in Loads)
            {
                float margin = (Balance(fuel, stores) - Neutral()) / MeanChord * 100f;
                TestRunner.Assert(margin > .3f && margin < 7f, $"margin {margin:F1} % with fuel {fuel}, stores {stores}");
                float nose = (Balance(fuel, stores) - Kr41Domain.MainAxleZ) / Kr41Domain.Wheelbase;
                TestRunner.Assert(nose > .10f && nose < .22f, $"the nose wheel carries {nose:P0}");
            }
        });
        TestRunner.Run("The legs carry every weight with travel left and survive a hard landing", () =>
        {
            foreach ((float fuel, (float kg, float z) stores) in new[] { (0f, Loads[0]), (1f, Loads[0]), (1f, Loads[2]) })
            {
                float kg = Kr41Domain.EmptyKg + fuel * Kr41Domain.FuelKg + stores.kg, nose = (Balance(fuel, stores) - Kr41Domain.MainAxleZ) / Kr41Domain.Wheelbase;
                Check(Kr41Domain.NoseGear, kg * nose, "nose");
                Check(Kr41Domain.MainGear, kg * (1f - nose) / 2f, "main");
            }
            static void Check(Kr41Domain.GearSpec leg, float kg, string name)
            {
                float sink = kg * G / leg.Spring;
                TestRunner.Assert(Math.Abs(sink - leg.Sag) < .06f && sink < .6f * leg.MaxCompression, $"{name} leg sinks {sink:F3} m");
            }
            float x = 0f, v = 6.5f, k = 2f * Kr41Domain.MainGear.Spring, c = 2f * Kr41Domain.MainGear.Damping;
            for (; v > 0f; x += v * .001f) v -= (k * x + c * v) / Kr41Domain.MaxKg * .001f;
            TestRunner.Assert(x < Kr41Domain.MainGear.MaxCompression, $"6.5 m/s of sink presses them {x:F2} m");
        });
        TestRunner.Run("It flies at its landing and take-off speeds without striking the tail", () =>
        {
            float area = Kr41Domain.Parts.Sum(p => p.WingArea * Share(p));
            float Needs(float kg, float speed) => kg * G / (.5f * Rho * speed * speed * area);
            float down = Needs(12000f, Kr41Domain.LandingSpeed), up = Needs(16000f, Kr41Domain.TakeoffSpeed);
            TestRunner.Assert(down < Lift(13.5f), $"landing needs a lift coefficient of {down:F2}");
            TestRunner.Assert(up < Lift(13.5f), $"take-off needs {up:F2}");
            float stall = (float)Math.Sqrt(16000f * G / (.5f * Rho * area * Kr41Domain.FoilLift.Max())) * 3.6f;
            TestRunner.AssertNear(Kr41Domain.StallKmh, stall, 12f, "stall speed at the normal weight");
        });
        TestRunner.Run("The tail lifts the nose wheel near take-off speed", () =>
        {
            float Moment(float speed)
            {
                float q = .5f * Rho * speed * speed, up = 0f;
                foreach (Kr41Domain.PartSpec p in Kr41Domain.Parts)
                {
                    if (p.Name.StartsWith("Stab", StringComparison.Ordinal)) up += Lift(Kr41Domain.StabPitch) * p.WingArea * q * (Kr41Domain.MainAxleZ - p.Z);
                    if (p.Name.StartsWith("VTail", StringComparison.Ordinal))
                        up += Lift(Kr41Domain.FinPitch) * p.WingArea * q * (Kr41Domain.MainAxleZ - p.Z) * (float)Math.Cos(Kr41Domain.FinCant * Math.PI / 180.0);
                }
                return up;
            }
            float Holds((float kg, float z) stores) => (Kr41Domain.EmptyKg + Kr41Domain.FuelKg + stores.kg) * G * (Balance(1f, stores) - Kr41Domain.MainAxleZ);
            TestRunner.Assert(Moment(1.08f * Kr41Domain.TakeoffSpeed) > Holds(Loads[1]), "with missiles inside");
            TestRunner.Assert(Moment(1.25f * Kr41Domain.TakeoffSpeed) > Holds(Loads[2]), "at the heaviest load");
        });
        TestRunner.Run("Radar size follows the pylons and the bays", () =>
        {
            TestRunner.AssertNear(.002f, Kr41Domain.RadarSize(0, false), 1e-6f, "clean");
            TestRunner.Assert(Kr41Domain.RadarSize(1, false) > 20f * Kr41Domain.RadarSize(0, false), "one pair of pylons gives it away");
            TestRunner.Assert(Kr41Domain.RadarSize(0, true) > 20f * Kr41Domain.RadarSize(0, false), "an open bay shows");
        });
        TestRunner.Run("Stations are in order, only air-to-air fits inside, presets fit the stations", () =>
        {
            for (int i = 0; i < Kr41Domain.Stations.Length; i++) TestRunner.AssertEqual(i, Kr41Domain.Stations[i].Index, "station order");
            foreach (int bay in new[] { Kr41Domain.BaySet, Kr41Domain.SideSet })
                TestRunner.Assert(Kr41Domain.Stations[bay].MountKeys.All(k => k.StartsWith("AAM", StringComparison.Ordinal)), "a bay takes something against the ground");
            Fs76Domain.Store pair = Fs76Domain.BayStores.Single(s => s.Key == "AAM4_double_internal_compact"); // the box of the game's own mount
            TestRunner.Assert(Kr41Domain.RailX >= pair.W / 2f && Kr41Domain.RailX + pair.W / 2f <= Kr41Domain.BayHalfWidth, "the pairs are too wide");
            TestRunner.Assert(pair.H <= Kr41Domain.BayDepth && pair.L <= Kr41Domain.BayLength, "the pairs are too big");
            foreach (Kr41Domain.Preset preset in Kr41Domain.Presets)
            {
                TestRunner.AssertEqual(Kr41Domain.Stations.Length, preset.Keys.Length, preset.Name + " stations");
                for (int i = 0; i < preset.Keys.Length; i++)
                    TestRunner.Assert(preset.Keys[i] == null || Kr41Domain.Stations[i].MountKeys.Contains(preset.Keys[i]), preset.Name + ": " + preset.Keys[i]);
            }
        });
        TestRunner.Run("It is a rank 3 fighter, and the nose wheel turns less the faster it rolls", () =>
        {
            TestRunner.AssertEqual(3, Kr41Domain.Rank, "rank");
            TestRunner.AssertEqual(HangarRole.Fighter, HangarRoles.Of(Kr41Domain.JsonKey, 0f, 0f, 0f, false), "hangar group");
            TestRunner.AssertNear(50f, Kr41Domain.NoseSteerLock(0f), .01f, "standing");
            TestRunner.Assert(Kr41Domain.NoseSteerLock(60f) < 2f, "fast");
        });
    }

    // The fins lean outwards: a panel tilted by an angle meets the flow at its cosine and lifts upwards with its cosine again.
    private static float Share(Kr41Domain.PartSpec p) =>
        p.Name.StartsWith("VTail", StringComparison.Ordinal) ? (float)Math.Pow(Math.Cos(Kr41Domain.FinCant * Math.PI / 180.0), 2) : 1f;

    private static float Lift(float deg)
    {
        int i = Array.FindIndex(Kr41Domain.FoilDeg, d => d >= deg);
        if (i <= 0) return Kr41Domain.FoilLift[0];
        float t = (deg - Kr41Domain.FoilDeg[i - 1]) / (Kr41Domain.FoilDeg[i] - Kr41Domain.FoilDeg[i - 1]);
        return Kr41Domain.FoilLift[i - 1] + (Kr41Domain.FoilLift[i] - Kr41Domain.FoilLift[i - 1]) * t;
    }

    private static float Balance(float fuel, (float kg, float z) stores)
    {
        float kg = stores.kg, moment = stores.kg * stores.z;
        foreach (Kr41Domain.PartSpec p in Kr41Domain.Parts) { kg += p.Kg; moment += p.Kg * p.Z; }
        foreach ((string part, float mass) in Kr41Domain.Tanks)
        {
            kg += fuel * mass;
            moment += fuel * mass * Kr41Domain.Parts.Single(p => p.Name == part).Z;
        }
        return moment / kg;
    }

    private static float Neutral()
    {
        float lift = 0f, moment = 0f;
        foreach (Kr41Domain.PartSpec p in Kr41Domain.Parts)
        {
            float share = p.WingArea * Share(p);
            lift += share;
            moment += share * p.Z;
        }
        return moment / lift;
    }
}
