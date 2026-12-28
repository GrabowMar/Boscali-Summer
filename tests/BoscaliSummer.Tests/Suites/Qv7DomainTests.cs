using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Qv7DomainTests
{
    private static readonly bool[] AllAlive = { true, true, true, true };

    public static void Run()
    {
        TestRunner.BeginSuite("QV-7 Lancehead domain: masses, phases, propeller mixer, legs, eyes, bay");

        TestRunner.Run("parts add up to the empty weight, parents come first, tanks sit on parts", () =>
        {
            float sum = 0f, fuel = 0f;
            var seen = new HashSet<string>();
            foreach (Cb43Domain.PartSpec part in Qv7Domain.ExteriorParts)
            {
                TestRunner.Assert(part.ParentName == null || seen.Contains(part.ParentName), part.Name + " parent listed first");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " listed once");
                sum += part.MassKg;
            }
            TestRunner.Assert(Math.Abs(sum - Qv7Domain.EmptyMassKg) < .01f, $"empty mass {sum}");
            foreach (Cb43Domain.TankSpec tank in Qv7Domain.FuelTanks)
            {
                TestRunner.Assert(seen.Contains(tank.HostPartName), "tank host " + tank.HostPartName);
                fuel += tank.CapacityKg;
            }
            TestRunner.Assert(Math.Abs(fuel - Qv7Domain.FuelInternalKg) < .01f, $"fuel {fuel}");
            foreach (string corner in Qv7Domain.Corners)
                foreach (string kind in new[] { "Pylon", "Pod", "Elevon" })
                    TestRunner.Assert(seen.Contains(kind + corner), kind + corner);
        });

        TestRunner.Run("it lifts its greatest weight with a reserve and every step of the tip-over is carried", () =>
        {
            float weight = Qv7Domain.MaxMassKg * 9.81f;
            TestRunner.Assert(Qv7Domain.PropThrust(0f) > 1.25f * weight, "hover reserve at full weight");
            float mission = (Qv7Domain.EmptyMassKg + Qv7Domain.FuelInternalKg + 180f) * 9.81f;
            for (float v = 0f; v <= Qv7Domain.CruiseMs; v += 5f)
            {
                double nose = Qv7Domain.NoseFor(Qv7Phase.TipOver, v) * Math.PI / 180.0;
                float wings = .5f * 1.225f * v * v * (4f * Qv7Domain.PylonWingArea * .5f + Qv7Domain.BodyWingArea) * .8f;
                double up = Math.Sin(nose) * (Qv7Domain.PropThrust(v) + Qv7Domain.ExhaustN) + wings;
                TestRunner.Assert(up > mission, $"{v} m/s: {up / mission:0.00} of the weight");
            }
            float seconds = 0f;
            for (float v = Qv7Domain.MaxSpeedMs; v > Qv7Domain.PitchUpMs; v -= Qv7Domain.PropBrake(v) * 1.8519e-4f * .1f) seconds += .1f;
            TestRunner.Assert(seconds < 60f, $"slows from top speed to standing up within a minute: {seconds:0} s");
            TestRunner.Assert(Qv7Domain.PropThrust(250f) < Qv7Domain.PropThrust(100f), "the shaft power limits it at speed");
        });

        TestRunner.Run("phases come in order, nothing tips over near the ground", () =>
        {
            Qv7Phase Step(Qv7Phase p, bool cruise, bool landed, float h, float v, float nose, float climb = 0f) => Qv7Domain.Next(p, cruise, landed, h, climb, v, nose);
            TestRunner.AssertEqual(Qv7Phase.Stand, Step(Qv7Phase.Stand, true, true, 0f, 0f, 90f), "stays on the pad");
            TestRunner.AssertEqual(Qv7Phase.Rise, Step(Qv7Phase.Stand, false, false, 2f, 2f, 90f), "rises");
            TestRunner.AssertEqual(Qv7Phase.Rise, Step(Qv7Phase.Rise, true, false, 20f, 5f, 90f), "too low to tip over");
            TestRunner.AssertEqual(Qv7Phase.Rise, Step(Qv7Phase.Rise, true, false, 60f, 5f, 90f, -8f), "not while it falls");
            TestRunner.AssertEqual(Qv7Phase.TipOver, Step(Qv7Phase.Rise, true, false, 40f, 5f, 90f), "tips over");
            TestRunner.AssertEqual(Qv7Phase.TipOver, Step(Qv7Phase.TipOver, true, false, 40f, 60f, 30f), "not fast enough yet");
            TestRunner.AssertEqual(Qv7Phase.Cruise, Step(Qv7Phase.TipOver, true, false, 40f, 100f, 9f), "the wings carry it");
            TestRunner.AssertEqual(Qv7Phase.PitchUp, Step(Qv7Phase.TipOver, true, false, 10f, 60f, 30f), "sinks: breaks off");
            TestRunner.AssertEqual(Qv7Phase.Cruise, Step(Qv7Phase.Cruise, false, false, 300f, 180f, 2f), "too fast to stand up: waits");
            TestRunner.AssertEqual(Qv7Phase.Cruise, Step(Qv7Phase.Cruise, false, false, 90f, 100f, 5f), "too low to stand up: waits");
            TestRunner.AssertEqual(Qv7Phase.PitchUp, Step(Qv7Phase.Cruise, false, false, 300f, 100f, 5f), "stands up");
            TestRunner.AssertEqual(90f, Qv7Domain.NoseFor(Qv7Phase.PitchUp, 75f, 10f), "the nose reaches the vertical whatever the speed");
            TestRunner.Assert(Qv7Domain.Brakes(Qv7Phase.Cruise, false, 200f) && !Qv7Domain.Brakes(Qv7Phase.Cruise, true, 200f) &&
                Qv7Domain.Brakes(Qv7Phase.PitchUp, false, 100f) && !Qv7Domain.Brakes(Qv7Phase.PitchUp, false, 50f), "brakes only on the way down to the hover");
            TestRunner.AssertEqual(Qv7Phase.PitchUp, Step(Qv7Phase.PitchUp, false, false, 300f, 60f, 45f), "still braking");
            TestRunner.AssertEqual(Qv7Phase.Descend, Step(Qv7Phase.PitchUp, false, false, 300f, 15f, 88f), "comes down");
            TestRunner.AssertEqual(Qv7Phase.Stand, Step(Qv7Phase.Descend, false, true, 0f, 0f, 90f), "stands");
            float last = 91f;
            for (float v = 0f; v < 120f; v += 1f)
            {
                float nose = Qv7Domain.NoseFor(Qv7Phase.TipOver, v), back = Qv7Domain.NoseFor(Qv7Phase.PitchUp, v);
                TestRunner.Assert(nose <= last && last - nose < 3f && back >= nose && back <= 90f, "nose comes down steadily at " + v);
                last = nose;
            }
        });

        TestRunner.Run("the mixer keeps the lift, gives the moments asked for and no others", () =>
        {
            var t = new float[4];
            (float restRight, float restUp) = Qv7Domain.Mix(54000f, 12000f, -6000f, AllAlive, t);
            float sum = t[0] + t[1] + t[2] + t[3], right = 0f, up = 0f, torque = 0f;
            for (int i = 0; i < 4; i++) { right += Qv7Domain.Y(i) * t[i]; up -= Qv7Domain.X(i) * t[i]; torque += Qv7Domain.SpinSense(i) * t[i]; }
            TestRunner.Assert(Math.Abs(sum - 54000f) < 1f, "same lift");
            TestRunner.Assert(Math.Abs(right - 12000f) < 1f && Math.Abs(up + 6000f) < 1f && Math.Abs(restRight) < 1f && Math.Abs(restUp) < 1f, "both moments");
            TestRunner.Assert(Math.Abs(torque) < 1f, "a pure tilt turns no heading");
            (restRight, _) = Qv7Domain.Mix(54000f, 500000f, 0f, AllAlive, t);
            TestRunner.Assert(restRight > 0f, "what the propellers cannot give is left for the exhaust");
            foreach (float one in t) TestRunner.Assert(one >= -.01f && one <= Qv7Domain.PropStaticN / 4f + .01f, "thrust within the propeller's limits");
            for (int i = 0; i < 4; i++)
                TestRunner.Assert(Qv7Domain.SpinSense(i) != Qv7Domain.SpinSense(i ^ 1) && Qv7Domain.SpinSense(i) != Qv7Domain.SpinSense(i ^ 2), "neighbours turn against each other");
        });

        TestRunner.Run("one propeller lost: its opposite stops, the others carry on without tumbling", () =>
        {
            var t = new float[4];
            Qv7Domain.Mix(54000f, 0f, 0f, new[] { true, false, true, true }, t);
            TestRunner.Assert(t[1] == 0f && t[2] == 0f && t[0] > 20000f && Math.Abs(t[0] - t[3]) < 1f, "balanced pair");
            Qv7Domain.Mix(54000f, 0f, 0f, new[] { false, false, true, true }, t);
            TestRunner.Assert(t[0] + t[1] + t[2] + t[3] == 0f, "no pair left");
        });

        TestRunner.Run("legs never move on the ground, the foot goes in first", () =>
        {
            foreach (Qv7Phase phase in (Qv7Phase[])Enum.GetValues(typeof(Qv7Phase)))
                TestRunner.Assert(Qv7Domain.LegsOut(phase, true, 0f, true), phase + " landed");
            TestRunner.Assert(!Qv7Domain.LegsOut(Qv7Phase.Cruise, false, 200f, true) && Qv7Domain.LegsOut(Qv7Phase.Descend, false, 5f, false), "in for the flight, out for the landing");
            (float foot, float leg) = Qv7Domain.LegPose(Qv7Domain.FootSlideShare);
            TestRunner.Assert(foot == 1f && leg == 0f, "foot in before the leg starts");
            TestRunner.Assert(Qv7Domain.LegPose(0f) == (0f, 0f) && Qv7Domain.LegPose(1f) == (1f, 1f), "ends");
        });

        TestRunner.Run("the belly eye takes over upright, without flicker; the bay opens in level flight only", () =>
        {
            TestRunner.Assert(Qv7Domain.HoverEye(90f, false) && !Qv7Domain.HoverEye(5f, true), "which eye");
            TestRunner.Assert(Qv7Domain.HoverEye(38f, true) && !Qv7Domain.HoverEye(38f, false), "keeps the eye it has in between");
            TestRunner.Assert(Qv7Domain.MayRelease(Qv7Phase.Cruise, 5f, 20f) && !Qv7Domain.MayRelease(Qv7Phase.Rise, 90f, 0f) &&
                !Qv7Domain.MayRelease(Qv7Phase.Cruise, 5f, 170f), "release");
        });

        TestRunner.Run("every store fits the bay and every preset names stores that exist", () =>
        {
            foreach (Fs76Domain.Store s in Qv7Domain.RailStores) TestRunner.Assert(Qv7Domain.Fits(s, false), s.Key);
            foreach (Fs76Domain.Store s in Qv7Domain.CentreStores) TestRunner.Assert(Qv7Domain.Fits(s, true), s.Key);
            foreach (Qv7Domain.Preset p in Qv7Domain.Presets)
            {
                TestRunner.Assert((p.Rail == null) != (p.Centre == null), p.Name + " uses one of the two");
                TestRunner.Assert(p.Rail == null || Array.Exists(Qv7Domain.RailStores, s => s.Key == p.Rail), p.Name);
                TestRunner.Assert(p.Centre == null || Array.Exists(Qv7Domain.CentreStores, s => s.Key == p.Centre), p.Name);
            }
        });

        TestRunner.Run("elevons: pitch moves all alike, yaw and roll cancel in each other", () =>
        {
            float yaw = 0f, roll = 0f;
            for (int i = 0; i < 4; i++)
            {
                (float p, float y, float r) = Qv7Domain.ElevonRanges(i);
                TestRunner.Assert(p < 0f, "pitch");
                yaw += y;
                roll += r;
            }
            TestRunner.Assert(yaw == 0f && roll == 0f, "no side effect");
            TestRunner.AssertEqual(HangarRole.Fighter, HangarRoles.Of(Qv7Domain.JsonKey, 0f, 0f, 0f, false), "sorted as a fighter");
        });
    }
}
