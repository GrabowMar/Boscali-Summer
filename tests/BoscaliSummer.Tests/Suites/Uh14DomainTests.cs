using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Uh14DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("UH-14 Heron domain: masses, loads, rotors, doors, skids, dials");

        TestRunner.Run("parts add up to the empty weight, parents come first, tanks sit on parts", () =>
        {
            float sum = 0f;
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (Cb43Domain.PartSpec part in Uh14Domain.ExteriorParts)
            {
                TestRunner.Assert(part.ParentName == null || seen.Contains(part.ParentName), part.Name + " parent listed first");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " listed once");
                sum += part.MassKg;
            }
            TestRunner.Assert(Math.Abs(sum - Uh14Domain.EmptyMassKg) < 0.01f, $"empty mass {sum}");

            float fuel = 0f;
            foreach (Cb43Domain.TankSpec tank in Uh14Domain.FuelTanks)
            {
                TestRunner.Assert(seen.Contains(tank.HostPartName), "tank host " + tank.HostPartName);
                fuel += tank.CapacityKg;
            }
            TestRunner.Assert(Math.Abs(fuel - Uh14Domain.FuelInternalKg) < 0.01f, $"fuel {fuel}");
        });

        TestRunner.Run("stations are in order and every preset uses a store its station takes", () =>
        {
            TestRunner.AssertEqual(Uh14Domain.StationCount, Uh14Domain.Stations.Length, "station count");
            for (int i = 0; i < Uh14Domain.Stations.Length; i++)
                TestRunner.AssertEqual(i, Uh14Domain.Stations[i].Index, "station order");
            foreach ((string name, string[] mounts, float _) in Uh14Domain.Presets)
            {
                TestRunner.AssertEqual(Uh14Domain.StationCount, mounts.Length, name + " has one entry per station");
                for (int i = 0; i < mounts.Length; i++)
                    TestRunner.Assert(mounts[i] == null || Array.IndexOf(Uh14Domain.Stations[i].MountKeys, mounts[i]) >= 0, name + " " + mounts[i]);
            }
            // What hangs on each fit, from the design: both guns; guns, pods, missiles and their two gunners; nothing; two full tanks.
            (float stores, int people)[] loads = { (120f, Uh14Domain.TroopCount), (1000f, 0), (0f, 0), (1330f, 0) };
            TestRunner.AssertEqual(Uh14Domain.Presets.Length, loads.Length, "a load for every fit");
            for (int i = 0; i < loads.Length; i++)
            {
                float kg = Uh14Domain.TakeOffKg(loads[i].stores, Uh14Domain.Presets[i].Fuel, loads[i].people);
                TestRunner.Assert(kg <= Uh14Domain.MaxMassKg, $"{Uh14Domain.Presets[i].Name} lifts off: {kg} kg");
            }
        });

        TestRunner.Run("the tail rotor steers with its speed, and the hull spins once it is gone", () =>
        {
            float full = Uh14Domain.TailRotorThrust(1f, 1f, 1f);
            TestRunner.AssertEqual(Uh14Domain.TailRotorMaxN, full, "full order at full speed");
            TestRunner.AssertEqual(-full, Uh14Domain.TailRotorThrust(-1f, 1f, 1f), "the same both ways");
            TestRunner.Assert(Math.Abs(Uh14Domain.TailRotorThrust(1f, .5f, 1f) - full * .25f) < .01f, "fades with the square of its speed");
            TestRunner.AssertEqual(0f, Uh14Domain.TailRotorThrust(1f, 1f, 0f), "gone when shot off");
            float torque = Uh14Domain.LostTailTorque(Uh14Domain.GearboxPowerW, 1f);
            TestRunner.Assert(torque > 27000f && torque < 28500f, $"power over speed: {torque} Nm");
            TestRunner.Assert(full * Uh14Domain.TailArmM > torque * 1.5f, "the tail rotor holds the hull with a good third to spare");
            TestRunner.AssertEqual(0f, Uh14Domain.LostTailTorque(1e6f, 0f), "a standing rotor pulls at nothing");
            TestRunner.AssertEqual(-.1f, Uh14Domain.DroopCollectiveMin(-.1f, 1f), "the lever is the pilot's while the rotor turns at speed");
            TestRunner.Assert(Uh14Domain.DroopCollectiveMin(-.1f, .85f) < -.5f && Math.Abs(Uh14Domain.DroopCollectiveMin(-.1f, 0f) + .7f) < 1e-4f, "a slow rotor takes less pitch");
        });

        TestRunner.Run("doors stand open in slow flight, shut for the dash, and wait for the guns", () =>
        {
            TestRunner.Assert(Uh14Domain.DoorsWanted(20f, true, false, false), "open at low speed");
            TestRunner.Assert(!Uh14Domain.DoorsWanted(65f, false, true, false), "shut when fast");
            TestRunner.Assert(Uh14Domain.DoorsWanted(65f, true, false, false), "never shut on a gun that is still out");
            TestRunner.Assert(!Uh14Domain.DoorsWanted(65f, true, true, false), "shut once the guns are in");
            TestRunner.Assert(!Uh14Domain.DoorsWanted(0f, false, true, true), "shut when parked cold");
        });

        TestRunner.Run("skid legs give with the load and the stabilizer follows the stick", () =>
        {
            TestRunner.Assert(Math.Abs(Uh14Domain.SkidLegDeg(0f)) < 1e-4f, "at rest");
            TestRunner.Assert(Uh14Domain.SkidLegDeg(-.05f) < 0f, "hangs in the air");
            float stop = Uh14Domain.SkidLegDeg(Uh14Domain.SkidTravelM);
            TestRunner.Assert(stop > 10f && stop < 13f && Uh14Domain.SkidLegDeg(1f) == stop, $"stops at {stop} degrees");
            TestRunner.AssertEqual(12f, Uh14Domain.StabilizerDeg(3f), "stabilizer stop");
        });

        TestRunner.Run("the needles start and end where the painted faces do", () =>
        {
            TestRunner.Assert(Math.Abs(Uh14Domain.Angle(DialKind.Speed, 0f) + 135f) < .01f && Math.Abs(Uh14Domain.Angle(DialKind.Speed, 140f) - 135f) < .01f, "speed");
            TestRunner.Assert(Math.Abs(Uh14Domain.Angle(DialKind.Height, 1250f) - 90f) < .01f, "one turn is a thousand feet");
            TestRunner.Assert(Uh14Domain.Angle(DialKind.Speed, 500f) < 146f, "speed stays on its face");
        });
    }
}
