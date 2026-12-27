using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Jf45DomainTests
{
    private const float G = 9.81f, MeanChord = 5.23f, Rho = 1.225f;

    public static void Run()
    {
        TestRunner.BeginSuite("JF-45 Lanner");
        TestRunner.Run("Parts form one tree with the design mass and balance, tanks sit on parts", () =>
        {
            var seen = new HashSet<string>();
            foreach (Jf45Domain.PartSpec part in Jf45Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
            }
            TestRunner.AssertEqual(18, seen.Count, "parts");
            TestRunner.AssertNear(Jf45Domain.EmptyKg, Jf45Domain.Parts.Sum(p => p.Kg), .5f, "empty mass");
            TestRunner.AssertNear(0f, Jf45Domain.Parts.Sum(p => p.Kg * p.X), .01f, "sideways balance");
            TestRunner.AssertNear(Jf45Domain.FuelKg, Jf45Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
            TestRunner.Assert(Jf45Domain.Tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
        });
        TestRunner.Run("The nose stays ahead of the lift at every fuel state, and the nose wheel stays on the ground", () =>
        {
            foreach (float fuel in new[] { 0f, .15f, .5f, 1f })
            foreach (float stores in new[] { 0f, 650f, 6000f })
            {
                float margin = (Balance(fuel, stores) - Neutral()) / MeanChord * 100f;
                TestRunner.Assert(margin > 1f && margin < 6f, $"margin {margin:F1} % with fuel {fuel}, stores {stores}");
                float nose = (Balance(fuel, stores) - Jf45Domain.MainAxleZ) / Jf45Domain.Wheelbase;
                TestRunner.Assert(nose > .08f && nose < .18f, $"the nose wheel carries {nose:P0}");
            }
        });
        TestRunner.Run("The legs carry every weight with travel left and survive a hard landing", () =>
        {
            foreach ((float fuel, float stores) in new[] { (0f, 0f), (1f, 0f), (1f, 8000f) })
            {
                float kg = Jf45Domain.EmptyKg + fuel * Jf45Domain.FuelKg + stores, nose = (Balance(fuel, stores) - Jf45Domain.MainAxleZ) / Jf45Domain.Wheelbase;
                Check(Jf45Domain.NoseGear, kg * nose, "nose");
                Check(Jf45Domain.MainGear, kg * (1f - nose) / 2f, "main");
            }
            static void Check(Jf45Domain.GearSpec leg, float kg, string name)
            {
                float sink = kg * G / leg.Spring;
                TestRunner.Assert(Math.Abs(sink - leg.Sag) < .06f && sink < .6f * leg.MaxCompression, $"{name} leg sinks {sink:F3} m");
            }
            float x = 0f, v = 6.5f, k = 2f * Jf45Domain.MainGear.Spring, c = 2f * Jf45Domain.MainGear.Damping;
            for (; v > 0f; x += v * .001f) v -= (k * x + c * v) / Jf45Domain.MaxKg * .001f;
            TestRunner.Assert(x < Jf45Domain.MainGear.MaxCompression, $"6.5 m/s of sink presses them {x:F2} m");
        });
        TestRunner.Run("It flies at its landing and take-off speeds without striking the tail", () =>
        {
            float area = Jf45Domain.Parts.Sum(p => p.WingArea * Share(p));
            float Needs(float kg, float speed) => kg * G / (.5f * Rho * speed * speed * area);
            float down = Needs(12900f, Jf45Domain.LandingSpeed), up = Needs(17800f, Jf45Domain.TakeoffSpeed);
            TestRunner.Assert(down < Lift(13.5f), $"landing needs a lift coefficient of {down:F2}");
            // two nozzles turned up at full thrust carry part of the weight
            TestRunner.Assert(up < Lift(13.5f) + .15f, $"take-off needs {up:F2}");
            float stall = (float)Math.Sqrt(17800f * G / (.5f * Rho * area * Jf45Domain.FoilLift.Max())) * 3.6f;
            TestRunner.AssertNear(Jf45Domain.StallKmh, stall, 12f, "stall speed at the normal weight");
        });
        TestRunner.Run("The elevons and the nozzles lift the nose wheel below take-off speed at full weight", () =>
        {
            float speed = .95f * Jf45Domain.TakeoffSpeed, q = .5f * Rho * speed * speed, up = 0f;
            foreach (Jf45Domain.PartSpec p in Jf45Domain.Parts)
            {
                if (p.Name.StartsWith("ElevonIn", StringComparison.Ordinal)) up += Lift(Jf45Domain.InnerPitch) * p.WingArea * q * (Jf45Domain.MainAxleZ - p.Z);
                if (p.Name.StartsWith("ElevonOut", StringComparison.Ordinal)) up += Lift(Jf45Domain.OuterPitch) * p.WingArea * q * (Jf45Domain.MainAxleZ - p.Z);
                if (p.Name.StartsWith("Canard", StringComparison.Ordinal)) up += Lift(Jf45Domain.CanardPitch) * p.WingArea * q * (p.Z - Jf45Domain.MainAxleZ);
            }
            up += 2f * Jf45Domain.WetThrustN * (float)Math.Sin(Jf45Domain.JetPitch * Math.PI / 180.0) * (Jf45Domain.MainAxleZ + 7.26f);
            float down = Jf45Domain.MaxKg * G * (Balance(1f, 8000f) - Jf45Domain.MainAxleZ);
            TestRunner.Assert(up > down, $"{up / 1000f:F0} kNm up against {down / 1000f:F0} down");
        });
        TestRunner.Run("One brake chute per landing: it opens under braking, falls off when slow or going around, and is packed in the air", () =>
        {
            const Jf45Domain.Chute packed = Jf45Domain.Chute.Packed, open = Jf45Domain.Chute.Out, cut = Jf45Domain.Chute.Cut;
            TestRunner.AssertEqual(open, Jf45Domain.NextChute(packed, true, 0f, 70f, 0f, 1f), "braking on the runway");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(packed, true, 0f, 70f, .8f, 1f), "not with power on");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(packed, true, 0f, 70f, 0f, 0f), "not without the brakes");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(packed, true, 0f, 95f, 0f, 1f), "not above 320 km/h");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(packed, true, 0f, 12f, 0f, 1f), "not while taxiing");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(packed, false, 5f, 70f, 0f, 1f), "not in the air");
            TestRunner.AssertEqual(open, Jf45Domain.NextChute(open, true, 0f, 40f, 0f, 0f), "it stays out when the brakes are let go");
            TestRunner.AssertEqual(cut, Jf45Domain.NextChute(open, true, 0f, 14f, 0f, 1f), "cut at 55 km/h");
            TestRunner.AssertEqual(cut, Jf45Domain.NextChute(open, true, 0f, 60f, 1f, 0f), "cut to go around");
            TestRunner.AssertEqual(cut, Jf45Domain.NextChute(cut, true, 0f, 60f, 0f, 1f), "only one");
            TestRunner.AssertEqual(packed, Jf45Domain.NextChute(cut, false, 100f, 90f, 1f, 0f), "ready for the next landing");
            TestRunner.Assert(Jf45Domain.CanardsBrake(true, 60f, 0f, 1f) && !Jf45Domain.CanardsBrake(false, 60f, 0f, 1f) && !Jf45Domain.CanardsBrake(true, 60f, 1f, 1f),
                "the foreplanes brake on the ground only, with the power off");
        });
        TestRunner.Run("The chute and the foreplanes shorten the landing run by a fifth or more", () =>
        {
            float Run(bool helped)
            {
                float speed = Jf45Domain.LandingSpeed, way = 0f;
                for (; speed > .5f; way += speed * .02f)
                {
                    float q = .5f * Rho * speed * speed, drag = q * Jf45Domain.FoilDrag[0] * 57f;
                    if (helped) drag += q * (Jf45Domain.CanardDragArea + (speed > Jf45Domain.ChuteCutSpeed ? Jf45Domain.ChuteDragArea : 0f));
                    speed -= (drag / 12880f + .42f * G) * .02f;
                }
                return way;
            }
            float with = Run(true), without = Run(false);
            TestRunner.Assert(with < .8f * without, $"{with:F0} m with them, {without:F0} m without");
        });
        TestRunner.Run("Radar size follows the pylons and the bay", () =>
        {
            TestRunner.AssertNear(.042f, Jf45Domain.RadarSize(0, false), 1e-6f, "clean");
            TestRunner.AssertNear(.210f, Jf45Domain.RadarSize(3, false), 1e-5f, "six bare pylons");
            TestRunner.Assert(Jf45Domain.RadarSize(1, false) > 2f * Jf45Domain.RadarSize(0, false), "one pair already doubles it");
            TestRunner.Assert(Jf45Domain.RadarSize(0, true) > .2f, "an open bay shows");
        });
        TestRunner.Run("Stations are in order, bay loads rule each other out, bombs fit the bay, presets fit the stations and the weight", () =>
        {
            for (int i = 0; i < Jf45Domain.Stations.Length; i++) TestRunner.AssertEqual(i, Jf45Domain.Stations[i].Index, "station order");
            TestRunner.AssertEqual((byte)Jf45Domain.BombSet, Jf45Domain.Stations[Jf45Domain.BaySet].PrecludedIndices.Single(), "missiles keep bombs out");
            TestRunner.AssertEqual((byte)Jf45Domain.BaySet, Jf45Domain.Stations[Jf45Domain.BombSet].PrecludedIndices.Single(), "bombs keep missiles out");
            foreach (string key in Jf45Domain.Stations[Jf45Domain.BombSet].MountKeys)
            {
                Fs76Domain.Store store = Fs76Domain.BayStores.Single(s => s.Key == key); // the boxes of the game's own mounts
                TestRunner.Assert(Jf45Domain.BombX + store.W / 2f <= Jf45Domain.BayHalfWidth && Jf45Domain.BombX >= store.W / 2f, key + " is too wide");
                TestRunner.Assert(store.H <= Jf45Domain.BayDepth && store.L <= Jf45Domain.BayLength, key + " is too big");
            }
            foreach (Jf45Domain.Preset preset in Jf45Domain.Presets)
            {
                TestRunner.AssertEqual(Jf45Domain.Stations.Length, preset.Keys.Length, preset.Name + " stations");
                for (int i = 0; i < preset.Keys.Length; i++)
                    TestRunner.Assert(preset.Keys[i] == null || Jf45Domain.Stations[i].MountKeys.Contains(preset.Keys[i]), preset.Name + ": " + preset.Keys[i]);
                TestRunner.Assert(preset.Keys[Jf45Domain.BaySet] == null || preset.Keys[Jf45Domain.BombSet] == null, preset.Name + " fills the bay twice");
                TestRunner.Assert(preset.Fuel > .5f && preset.Fuel <= 1f, preset.Name + " fuel");
            }
        });
        TestRunner.Run("The ladder slides together before it folds, and the nose wheel turns less the faster it rolls", () =>
        {
            TestRunner.AssertEqual((0f, 0f), Jf45Domain.Ladder(0f), "down");
            TestRunner.AssertEqual((1f, 1f), Jf45Domain.Ladder(1f), "stowed");
            TestRunner.Assert(Jf45Domain.Ladder(.3f) is { fold: < 1e-4f, slide: > .999f }, "slides first");
            TestRunner.AssertNear(50f, Jf45Domain.NoseSteerLock(0f), .01f, "standing");
            TestRunner.Assert(Jf45Domain.NoseSteerLock(60f) < 2f, "fast");
        });
        TestRunner.Run("It is a fighter that also attacks", () =>
            TestRunner.AssertEqual(HangarRole.Fighter | HangarRole.Attack, HangarRoles.Of(Jf45Domain.JsonKey, 0f, 0f, 0f, false), "hangar group"));
    }

    // The fins lean outwards: a panel tilted by an angle meets the flow at its cosine and lifts upwards with its cosine again.
    private static float Share(Jf45Domain.PartSpec p) =>
        p.Name.StartsWith("VTail", StringComparison.Ordinal) ? (float)Math.Pow(Math.Cos(Jf45Domain.FinCant * Math.PI / 180.0), 2) : 1f;

    private static float Lift(float deg)
    {
        int i = Array.FindIndex(Jf45Domain.FoilDeg, d => d >= deg);
        if (i <= 0) return Jf45Domain.FoilLift[0];
        float t = (deg - Jf45Domain.FoilDeg[i - 1]) / (Jf45Domain.FoilDeg[i] - Jf45Domain.FoilDeg[i - 1]);
        return Jf45Domain.FoilLift[i - 1] + (Jf45Domain.FoilLift[i] - Jf45Domain.FoilLift[i - 1]) * t;
    }

    private static float Balance(float fuel, float stores)
    {
        float kg = stores, moment = stores * Jf45Domain.BayZ;
        foreach (Jf45Domain.PartSpec p in Jf45Domain.Parts) { kg += p.Kg; moment += p.Kg * p.Z; }
        foreach ((string part, float mass) in Jf45Domain.Tanks)
        {
            kg += fuel * mass;
            moment += fuel * mass * Jf45Domain.Parts.Single(p => p.Name == part).Z;
        }
        return moment / kg;
    }

    private static float Neutral()
    {
        float lift = 0f, moment = 0f;
        foreach (Jf45Domain.PartSpec p in Jf45Domain.Parts)
        {
            float share = p.WingArea * Share(p);
            lift += share;
            moment += share * p.Z;
        }
        return moment / lift;
    }
}
