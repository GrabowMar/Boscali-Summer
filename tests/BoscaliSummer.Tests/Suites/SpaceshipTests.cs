using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class SpaceshipTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Spaceships: SF-92 Dagger and FF-12 Lance");
        TestRunner.Run("Parts form one tree with the design mass, level from side to side, and tanks sit on parts", () =>
        {
            Tree(Sf92Domain.Parts, Sf92Domain.Tanks, Sf92Domain.EmptyKg, Sf92Domain.FuelKg);
            Tree(Ff12Domain.Parts, Ff12Domain.Tanks, 340000f, Ff12Domain.FuelKg);
        });
        TestRunner.Run("The Lance balances near its middle, full and empty", () =>
        {
            float dry = Ff12Domain.Parts.Sum(p => p.Kg * p.Z), tanks = Ff12Domain.Parts.First(p => p.Name == "Tanks").Z * Ff12Domain.FuelKg;
            TestRunner.Assert(Math.Abs(dry / Ff12Domain.DryKg) < 4f, "dry");
            TestRunner.Assert(Math.Abs((dry + tanks) / (Ff12Domain.DryKg + Ff12Domain.FuelKg)) < 4f, "full");
        });
        TestRunner.Run("Flight assist reaches the asked speed and holds it, forwards and after the lever comes back", () =>
        {
            foreach ((SpaceHull hull, float kg) in new[] { (Sf92Domain.Hull, 28000f), (Ff12Domain.Hull, 580000f) })
            {
                float v = 0f;
                for (int i = 0; i < 9000; i++) v = Step(hull, true, 1f, 0f, v, kg);
                TestRunner.AssertNear(hull.TopMs, v, hull.TopMs * .05f, "full lever");
                for (int i = 0; i < 9000; i++) v = Step(hull, true, .4f, 0f, v, kg);
                TestRunner.AssertNear(hull.TopMs * .4f, v, hull.TopMs * .05f, "lever back");
                for (int i = 0; i < 9000; i++) v = Step(hull, true, .4f, 1f, v, kg);
                TestRunner.AssertNear(0f, v, 2f, "brake");
            }
        });
        TestRunner.Run("Drift keeps its speed with the lever shut, and pushes past the assisted top speed", () =>
        {
            TestRunner.AssertNear(120f, Step(Sf92Domain.Hull, false, 0f, 0f, 120f, 28000f), .001f, "lever shut");
            TestRunner.Assert(Step(Sf92Domain.Hull, false, 1f, 0f, 400f, 28000f) > 400f, "no top speed");
        });
        TestRunner.Run("A turn settles at the stick's rate without swinging past it", () =>
        {
            foreach (SpaceHull hull in new[] { Sf92Domain.Hull, Ff12Domain.Hull })
            {
                float rate = 0f, most = 0f;
                for (int i = 0; i < 1000; i++) most = Math.Max(most, rate += SpaceflightLaw.Turn(1f, hull.PitchRate, rate, hull.TurnMs2) * .02f);
                TestRunner.AssertNear(hull.PitchRate, rate, .001f, "rate");
                TestRunner.Assert(most < hull.PitchRate * 1.02f, "overshoot");
            }
            TestRunner.AssertNear(29f, (float)Math.PI / Ff12Domain.Hull.PitchRate + 2f, 4f, "the Lance's half circle");
        });
        TestRunner.Run("The Dagger leaves the ground on a pull or an order and comes to rest on its legs; the Lance never rests", () =>
        {
            SpaceHull d = Sf92Domain.Hull;
            TestRunner.Assert(SpaceflightLaw.Next(SpacePhase.Rest, d, true, true, 10f, 0f, 1f, false) == SpacePhase.Rest, "too slow to lift");
            TestRunner.Assert(SpaceflightLaw.Next(SpacePhase.Rest, d, true, true, 45f, 0f, .5f, false) == SpacePhase.Flight, "pull at speed");
            TestRunner.Assert(SpaceflightLaw.Next(SpacePhase.Rest, d, true, true, 0f, 0f, 0f, true) == SpacePhase.Flight, "ordered");
            TestRunner.Assert(SpaceflightLaw.Next(SpacePhase.Flight, d, true, true, 5f, -1f, 0f, false) == SpacePhase.Rest, "touch-down");
            TestRunner.Assert(SpaceflightLaw.Next(SpacePhase.Flight, Ff12Domain.Hull, false, false, 0f, 0f, 0f, false) == SpacePhase.Flight, "Lance");
        });
        TestRunner.Run("Every cell belongs to one station, fires by turns and has its lid open outboard", () =>
        {
            int[] fore = Ff12Domain.Cells(Ff12Domain.CellsFore), aft = Ff12Domain.Cells(Ff12Domain.CellsAft);
            TestRunner.Assert(fore.Concat(aft).OrderBy(c => c).SequenceEqual(Enumerable.Range(1, 24)), "cells");
            for (int i = 0; i < fore.Length; i++) TestRunner.Assert(Ff12Domain.Starboard(fore[i]) == (i % 2 == 0), "sides take turns");
            foreach (int cell in fore.Concat(aft))
            {
                // The free edge hangs below an upper hinge and stands above a lower one; it must swing away from the ship.
                double turn = Ff12Domain.DoorTurn(cell) * Math.PI / 180.0, hangs = Ff12Domain.Upper(cell) ? -1.0 : 1.0;
                TestRunner.Assert(Math.Sign(-hangs * Math.Sin(turn)) == (Ff12Domain.Starboard(cell) ? 1 : -1), "lid " + cell);
            }
        });
        TestRunner.Run("The steering jets can push and turn the Lance every way", () =>
        {
            foreach (int axis in new[] { 0, 1, 2 })
            foreach (int sign in new[] { 1, -1 })
            {
                TestRunner.Assert(Ff12Domain.Jets().Any(j => sign * Torque(j)[axis] > .5f), $"turn {axis} {sign}");
                if (axis != 2) TestRunner.Assert(Ff12Domain.Jets().Any(j => sign * (axis == 0 ? j.dx : j.dy) > .5f), $"push {axis} {sign}");
            }
        });
        TestRunner.Run("Flight assist stops a drift backwards at rest and uses all the thrust to reach the speed asked for", () =>
        {
            SpaceHull hull = Sf92Domain.Hull;
            float v = -20f;
            for (int i = 0; i < 1000; i++) v = Step(hull, true, 0f, 0f, v, 29000f);
            TestRunner.AssertNear(0f, v, .1f, "drift");
            TestRunner.AssertNear(1f, SpaceflightLaw.Drive(hull, true, .5f, 0f, 0f, 29000f).main, .001f, "thrust");
        });
        TestRunner.Run("Presets fit the stations, and only the two ships fly without air", () =>
        {
            foreach (Jf45Domain.Preset p in Sf92Domain.Presets) TestRunner.AssertEqual(Sf92Domain.Stations.Length, p.Keys.Length, p.Name);
            foreach (Jf45Domain.Preset p in Ff12Domain.Presets)
            {
                TestRunner.AssertEqual(Ff12Domain.Stations.Length, p.Keys.Length, p.Name);
                for (int i = 0; i < p.Keys.Length; i++)
                    TestRunner.Assert(p.Keys[i] == null || Ff12Domain.Stations[i].MountKeys.Contains(p.Keys[i]), p.Name + " station " + i);
            }
            TestRunner.AssertEqual(2, HangarRoles.Keys.Count(SpaceflightLaw.IsSpacecraft), "spacecraft");
        });
    }

    private static float Step(in SpaceHull hull, bool assist, float lever, float brake, float v, float kg)
    {
        (float main, float retro) = SpaceflightLaw.Drive(hull, assist, lever, brake, v, kg);
        return v + (main * hull.MainN / kg - retro) * .02f;
    }

    private static float[] Torque((float x, float y, float z, float dx, float dy, float dz) j) =>
        new[] { j.y * j.dz - j.z * j.dy, j.z * j.dx - j.x * j.dz, j.x * j.dy - j.y * j.dx };

    private static void Tree(Jf45Domain.PartSpec[] parts, (string part, float kg)[] tanks, float dry, float fuel)
    {
        var seen = new HashSet<string>();
        foreach (Jf45Domain.PartSpec part in parts)
        {
            TestRunner.Assert(part.Parent == null ? seen.Count == 0 : seen.Contains(part.Parent), part.Name + " comes before its parent");
            TestRunner.Assert(seen.Add(part.Name), "duplicate part " + part.Name);
        }
        TestRunner.AssertNear(dry, parts.Sum(p => p.Kg), .5f, "empty mass");
        TestRunner.AssertNear(0f, parts.Sum(p => p.Kg * p.X), .01f, "sideways balance");
        TestRunner.AssertNear(fuel, tanks.Sum(t => t.kg), .5f, "fuel");
        TestRunner.Assert(tanks.All(t => seen.Contains(t.part)), "a tank sits on a missing part");
    }
}
