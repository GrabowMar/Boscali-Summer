using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Vx77DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("VX-77 Stargazer domain: masses, pods, tail fan, railgun");

        TestRunner.Run("parts add up to the empty weight, parents come first, tanks sit on parts", () =>
        {
            float sum = 0f;
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (Cb43Domain.PartSpec part in Vx77Domain.ExteriorParts)
            {
                TestRunner.Assert(part.ParentName == null || seen.Contains(part.ParentName), part.Name + " parent listed first");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " listed once");
                sum += part.MassKg;
            }
            TestRunner.Assert(Math.Abs(sum - Vx77Domain.EmptyMassKg) < 0.01f, $"empty mass {sum}");

            float fuel = 0f;
            foreach (Cb43Domain.TankSpec tank in Vx77Domain.FuelTanks)
            {
                TestRunner.Assert(seen.Contains(tank.HostPartName), "tank host " + tank.HostPartName);
                fuel += tank.CapacityKg;
            }
            TestRunner.Assert(Math.Abs(fuel - Vx77Domain.FuelInternalKg) < 0.01f, $"fuel {fuel}");

            TestRunner.AssertEqual(Vx77Domain.StationCount, Vx77Domain.Stations.Length, "station count");
            for (int i = 0; i < Vx77Domain.Stations.Length; i++)
                TestRunner.AssertEqual(i, Vx77Domain.Stations[i].Index, "station order");
        });

        TestRunner.Run("four guns and six pairs of stations, each with something to carry", () =>
        {
            int guns = 0, pairs = 0;
            foreach (Cb43Domain.HardpointSetSpec station in Vx77Domain.Stations)
            {
                TestRunner.Assert(station.MountKeys.Length > 0, station.Name + " carries nothing");
                TestRunner.Assert(new System.Collections.Generic.HashSet<string>(station.MountKeys).Count == station.MountKeys.Length, station.Name + " lists a store twice");
                if (Array.Exists(station.MountKeys, k => k.StartsWith("BS_VX77_", StringComparison.Ordinal))) guns++;
                else pairs++;
            }
            TestRunner.AssertEqual(4, guns, "guns");
            TestRunner.AssertEqual(6, pairs, "store stations");
            TestRunner.Assert(!Array.Exists(Vx77Domain.Stations[Vx77Domain.StubStation].MountKeys, k => k.EndsWith("_triple", StringComparison.Ordinal) || k.EndsWith("_quad", StringComparison.Ordinal)),
                "a wide rack on the stub would meet the inner pylon's load");
        });

        TestRunner.Run("pods share the shaft, vanes follow the stick, both fade out in forward flight", () =>
        {
            TestRunner.Assert(Math.Abs(Vx77Domain.Verticality(0f) - 1f) < 1e-4f && Vx77Domain.Verticality(90f) < 1e-4f, "verticality");
            Vx77Domain.MixPods(600000f, 1f, 1f, out float left, out float right);
            TestRunner.Assert(Math.Abs(left + right - 600000f) < 1f && left > right, "roll right: more lift on the left, same total");
            Vx77Domain.VaneAngles(1f, 0f, 1f, out float aftL, out float aftR);
            TestRunner.Assert(aftL > 0f && aftL == aftR, "nose down tilts both aft");
            Vx77Domain.VaneAngles(0f, 1f, 1f, out aftL, out aftR);
            TestRunner.Assert(aftL < 0f && aftR > 0f, "nose right: left forward, right aft");
            Vx77Domain.VaneAngles(1f, 1f, 0f, out aftL, out aftR);
            TestRunner.Assert(aftL == 0f && aftR == 0f, "no vane effect with the pods forward");
        });

        TestRunner.Run("the tail fan balances the pods and stops in forward flight", () =>
        {
            const float pods = 600000f, cgAft = 0.25f;
            float lift = Vx77Domain.TailFanThrust(0f, pods, cgAft, .9f, 0f, 1f);
            TestRunner.Assert(Math.Abs(lift * (Vx77Domain.TailFanAftM - cgAft) - pods * cgAft) < 100f, "moments balance");
            TestRunner.Assert(Vx77Domain.TailFanThrust(0f, pods, cgAft, .9f, 0.5f, 1f) > lift, "nose down lifts the tail");
            TestRunner.AssertEqual(0f, Vx77Domain.TailFanThrust(75f, pods, cgAft, .9f, 0f, 1f), "off with the pods forward");
            TestRunner.AssertEqual(0f, Vx77Domain.TailFanThrust(0f, pods, cgAft, .9f, 0f, 0f), "gone with the tail");
            TestRunner.Assert(Vx77Domain.TailFanThrust(15f, pods, cgAft, .9f, 0f, 1f) < lift && Vx77Domain.TailFanThrust(-10f, pods, cgAft, .9f, 0f, 1f) > lift,
                "pods leaning forward above the centre of gravity push the nose down by themselves; leaning back, the opposite");
            TestRunner.Assert(Vx77Domain.HoldsPodsUpright(3f, 5f, true) && !Vx77Domain.HoldsPodsUpright(0f, 5f, true)
                && !Vx77Domain.HoldsPodsUpright(3f, 60f, true) && !Vx77Domain.HoldsPodsUpright(3f, 5f, false),
                "pods stay upright only in the first metres off the ground, not on the roll or in flight");
            TestRunner.Assert(Math.Abs(Vx77Domain.HoverBrakeStopT(0f) - Vx77Domain.UprightStopT) < 1e-4f
                && Math.Abs(Vx77Domain.HoverBrakeStopT(60f) - Vx77Domain.AftStopT) < 1e-4f, "auto hover leans the pods back to brake");
        });

        TestRunner.Run("the railgun fires slower on fewer engines", () =>
        {
            TestRunner.AssertEqual(6f, Vx77Domain.RailInterval(4), "all four");
            TestRunner.AssertEqual(12f, Vx77Domain.RailInterval(2), "two");
            TestRunner.Assert(float.IsPositiveInfinity(Vx77Domain.RailInterval(0)), "none");
            TestRunner.Assert(Vx77Domain.AftStopT > 0f && Vx77Domain.BaysOpenStopT > Vx77Domain.AftStopT, "tilt stops");
        });
    }
}
