using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Fs76Tests
{
    private const float G = 9.81f, MeanChord = 7.92f, BayZ = 1.30f;

    public static void Run()
    {
        TestRunner.BeginSuite("FS-76 Black Kite");
        TestRunner.Run("Parts form one tree with the design mass, area and balance", () =>
        {
            var seen = new HashSet<string>();
            foreach (Fs76Domain.PartSpec part in Fs76Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
                TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
            }
            TestRunner.AssertEqual(13, seen.Count, "parts");
            TestRunner.AssertNear(Fs76Domain.EmptyKg, Fs76Domain.Parts.Sum(p => p.Kg), .5f, "empty mass");
            TestRunner.AssertNear(0f, Fs76Domain.Parts.Sum(p => p.Kg * p.X), .01f, "sideways balance");
            TestRunner.AssertNear(93.36f, Fs76Domain.Parts.Sum(p => p.WingArea), .1f, "lifting area");
            TestRunner.AssertNear(Fs76Domain.FuelKg, Fs76Domain.Tanks.Sum(t => t.kg), .5f, "fuel");
            TestRunner.Assert(Fs76Domain.Tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
        });
        TestRunner.Run("The nose stays ahead of the lift in both fin poses, empty and loaded", () =>
        {
            foreach (float fins in new[] { 0f, 1f })
            foreach (float fuel in new[] { 0f, .5f, 1f })
            foreach (float stores in new[] { 0f, 1180f })
            {
                float margin = (Balance(fuel, stores) - Neutral(fins)) / MeanChord * 100f;
                string where = $"margin {margin:F1} % with fins {fins}, fuel {fuel}, stores {stores}";
                TestRunner.Assert(fins == 0f ? margin > 5f && margin < 10f : margin > 1f && margin < 5f, where);
            }
        });
        TestRunner.Run("Presets stay inside the weight limit and the store lists", () =>
        {
            foreach (Fs76Domain.Preset preset in Fs76Domain.Presets)
            {
                Fs76Domain.Store bay = Fs76Domain.BayStores.Single(s => s.Key == preset.Bay), rail = Fs76Domain.RailStores.Single(s => s.Key == preset.Rail);
                float kg = Fs76Domain.EmptyKg + Fs76Domain.FuelKg + 2f * (bay.Kg + rail.Kg);
                TestRunner.Assert(kg <= Fs76Domain.MaxKg, $"{preset.Name} weighs {kg:F0} kg");
            }
        });
        TestRunner.Run("Every store turns over inside the bay", () =>
        {
            foreach (Fs76Domain.Store s in Fs76Domain.BayStores)
            {
                double reach = Math.Sqrt(Math.Pow(Fs76Domain.BayX + s.W / 2f, 2) + Math.Pow(Fs76Domain.DoorSkin + s.H, 2));
                TestRunner.Assert(reach <= Fs76Domain.BayRadius, $"{s.Key} reaches {reach:F2} m");
                TestRunner.Assert(s.L <= Fs76Domain.BayLength, s.Key + " is too long");
            }
            foreach (Fs76Domain.Store s in Fs76Domain.RailStores) // round, so its corner does not count
            {
                double reach = Math.Sqrt(Math.Pow(Fs76Domain.RailX, 2) + Math.Pow(Fs76Domain.DoorSkin + s.W / 2f, 2)) + s.W / 2f;
                TestRunner.Assert(reach <= Fs76Domain.BayRadius, $"{s.Key} reaches {reach:F2} m");
            }
        });
        TestRunner.Run("The fins rise to land, to turn hard and when slow, and fold for the cruise", () =>
        {
            TestRunner.Assert(!Fs76Domain.FinsWanted(true, false, false, 250f, 60f), "cruise folds them");
            TestRunner.Assert(Fs76Domain.FinsWanted(false, true, true, 0f, 60f), "parked");
            TestRunner.Assert(Fs76Domain.FinsWanted(false, false, true, 200f, 60f), "wheels out");
            TestRunner.Assert(Fs76Domain.FinsWanted(false, false, false, 130f, 60f), "slow");
            TestRunner.Assert(Fs76Domain.FinsWanted(false, false, false, 250f, 1f), "hard turn");
            TestRunner.Assert(Fs76Domain.FinsWanted(true, false, false, 148f, 60f), "no flutter between the two speeds, raised");
            TestRunner.Assert(!Fs76Domain.FinsWanted(false, false, false, 148f, 60f), "no flutter between the two speeds, flat");
            TestRunner.Assert(Fs76Domain.HardTurn(3f * G / 250f, 0f, 250f) && !Fs76Domain.HardTurn(1f * G / 250f, 0f, 250f), "a flat pull must be able to raise them");
            TestRunner.Assert(!Fs76Domain.HardTurn(3f * G / 250f, 2.5f, 250f), "a fast roll is no hard turn");
            TestRunner.AssertNear(-1f, Fs76Domain.TailGuard(-1f, 0f, .1f), 1e-6f, "flat on the runway the pilot may pull");
            TestRunner.AssertNear(0f, Fs76Domain.TailGuard(-1f, Fs76Domain.NoseUpMost, 1f), 1e-6f, "no more pull at the tail's limit");
        });
        TestRunner.Run("Radar size and load limit follow the pose", () =>
        {
            TestRunner.AssertNear(Fs76Domain.RadarFlat, Fs76Domain.RadarSize(0f, 0f, false), 1e-6f, "flat");
            TestRunner.AssertNear(Fs76Domain.RadarRaised, Fs76Domain.RadarSize(1f, 0f, false), 1e-6f, "raised");
            TestRunner.AssertNear(Fs76Domain.RadarDoor, Fs76Domain.RadarSize(0f, .5f, false), 1e-6f, "door turning");
            TestRunner.AssertNear(Fs76Domain.RadarFlat, Fs76Domain.RadarSize(0f, 1f, false), 1e-6f, "door turned");
            TestRunner.Assert(Fs76Domain.RadarSize(1f, 0f, true) > .05f, "reflectors show it to traffic control");
            TestRunner.AssertNear(4f, Fs76Domain.LoadLimit(0f), 1e-4f, "flat limit");
            TestRunner.AssertNear(9f, Fs76Domain.LoadLimit(1f), 1e-4f, "raised limit");
        });
        TestRunner.Run("The legs carry every weight with travel left", () =>
        {
            foreach ((float fuel, float stores) in new[] { (0f, 0f), (1f, 0f), (1f, 1180f) })
            {
                float kg = Fs76Domain.EmptyKg + fuel * Fs76Domain.FuelKg + stores, nose = (Balance(fuel, stores) + .85f) / 4.50f;
                Check(Fs76Domain.NoseGear, kg * nose, "nose");
                Check(Fs76Domain.MainGear, kg * (1f - nose) / 2f, "main");
            }
            static void Check(Fs76Domain.GearSpec leg, float kg, string name)
            {
                float sink = kg * G / leg.Spring;
                TestRunner.Assert(Math.Abs(sink - leg.Sag) < .06f && sink < .6f * leg.MaxCompression, $"{name} leg sinks {sink:F3} m");
            }
        });
        TestRunner.Run("The main legs survive a hard landing at full weight", () =>
        {
            float x = 0f, v = 6.5f, k = 2f * Fs76Domain.MainGear.Spring, c = 2f * Fs76Domain.MainGear.Damping;
            for (; v > 0f; x += v * .001f) v -= (k * x + c * v) / Fs76Domain.MaxKg * .001f;
            TestRunner.Assert(x < Fs76Domain.MainGear.MaxCompression, $"6.5 m/s of sink presses them {x:F2} m");
        });
        TestRunner.Run("The nose wheel lifts below take-off speed at full weight", () =>
        {
            const float mains = -.85f, exhaust = -5.65f;
            float speed = .95f * Fs76Domain.TakeoffSpeed, q = .5f * 1.225f * speed * speed, up = 0f;
            float tilt = (float)Math.Cos(Fs76Domain.FinAngle(1f) * Math.PI / 180.0);
            foreach (Fs76Domain.PartSpec p in Fs76Domain.Parts)
            {
                bool elevon = p.Name.StartsWith("Elevon", StringComparison.Ordinal), tail = p.Name.StartsWith("Ruddervator", StringComparison.Ordinal);
                if (elevon) up += Lift(Fs76Domain.ElevonPitch) * p.WingArea * q * (mains - p.Z);
                if (tail) up += Lift(Fs76Domain.SurfaceTravel) * p.WingArea * q * tilt * (mains - p.Z);
            }
            up += 2f * Fs76Domain.ThrustN * (float)Math.Sin(Fs76Domain.JetPitch * Math.PI / 180.0) * (mains - exhaust);
            float down = Fs76Domain.MaxKg * G * (Balance(1f, Fs76Domain.MaxKg - Fs76Domain.EmptyKg - Fs76Domain.FuelKg) - mains);
            TestRunner.Assert(up > down, $"{up / 1000f:F0} kNm up against {down / 1000f:F0} down");
        });
        TestRunner.Run("Every term of the model's rig table has a drive", () =>
        {
            var used = new HashSet<int>();
            foreach (string term in new[] { "fins", "probes", "reflect", "vanes", "elevon", "split", "ruddervator", "deck", "throttle", "pedals" })
            foreach (string node in new[] { "Node_L", "Node_R" })
                used.Add(Fs76Domain.DriveFor(term, node));
            used.Add(Fs76Domain.DriveFor("gear", "GearLever"));
            TestRunner.Assert(!used.Contains(-1) && used.Count == (int)Fs76Domain.Drive.Count, "a drive moves nothing");
            foreach (string own in new[] { "bay", "door", "canopy", "spin", "stick", "gear" })
                TestRunner.AssertEqual(-1, Fs76Domain.DriveFor(own, "NoseLeg"), own);
        });
        TestRunner.EndSuite();
    }

    private static float Lift(float degrees)
    {
        int i = Array.FindIndex(Fs76Domain.FoilDeg, d => d >= degrees);
        float share = (degrees - Fs76Domain.FoilDeg[i - 1]) / (Fs76Domain.FoilDeg[i] - Fs76Domain.FoilDeg[i - 1]);
        return Fs76Domain.FoilLift[i - 1] + share * (Fs76Domain.FoilLift[i] - Fs76Domain.FoilLift[i - 1]);
    }

    // Metres ahead of the aircraft's origin.
    private static float Balance(float fuel, float stores)
    {
        float kg = stores, moment = stores * BayZ;
        foreach (Fs76Domain.PartSpec p in Fs76Domain.Parts) { kg += p.Kg; moment += p.Kg * p.Z; }
        foreach ((string part, float mass) in Fs76Domain.Tanks)
        {
            kg += fuel * mass;
            moment += fuel * mass * Fs76Domain.Parts.Single(p => p.Name == part).Z;
        }
        return moment / kg;
    }

    // A panel tilted by an angle meets the flow at its cosine and lifts upwards with its cosine again.
    private static float Neutral(float fins)
    {
        float tilt = (float)Math.Pow(Math.Cos(Fs76Domain.FinAngle(fins) * Math.PI / 180.0), 2), lift = 0f, moment = 0f;
        foreach (Fs76Domain.PartSpec p in Fs76Domain.Parts)
        {
            bool folds = p.Name.StartsWith("Fin", StringComparison.Ordinal) || p.Name.StartsWith("Ruddervator", StringComparison.Ordinal);
            float share = p.WingArea * (folds ? tilt : 1f);
            lift += share;
            moment += share * p.Z;
        }
        return moment / lift;
    }
}
