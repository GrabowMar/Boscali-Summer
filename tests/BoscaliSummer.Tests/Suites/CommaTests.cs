using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CommaTests
{
    private const float Tick = 0.05f;

    public static void Run()
    {
        TestRunner.BeginSuite("Comma");
        TestRunner.Run("Her weight and lift add up and balance fore and aft", () =>
        {
            TestRunner.Assert(Math.Abs(CommaLayout.Parts.Sum(p => p.Weight) - 1f) < 1e-4f, "the weights do not add up");
            TestRunner.Assert(Math.Abs(CommaLayout.Parts.Sum(p => p.Lift) - 1f) < 1e-4f, "the lift does not add up");
            TestRunner.AssertEqual((int)CommaDrive.Count, CommaLayout.Seconds.Length);
            float knots = (float)Math.Sqrt(CommaLayout.Push / CommaLayout.Drag / CommaLayout.Under) * 1.94384f;
            TestRunner.Assert(knots > 38f && knots < 42f, "she would make " + knots + " kn");
            var names = CommaLayout.Parts.Select(p => p.Name).ToList();
            foreach (var joint in CommaLayout.Joints)
            {
                TestRunner.Assert(names.Contains(joint.On), joint.Name + " hangs on " + joint.On + ", which comes later or not at all");
                names.Add(joint.Name);
            }
        });
        TestRunner.Run("Lids open only with the tubes out, and nothing opens on the slip", () =>
        {
            var works = new CommaWorks { Torpedo = true, Shoot = true };
            for (float t = 0f; t < 10f; t += Tick) works.Step(Tick);
            TestRunner.Assert(works.At.All(a => a == 0f), "something moved on the slip");
            works.Clear = true;
            float ready = 0f;
            while (!works.TorpedoReady && ready < 10f) { Step(works); ready += Tick; }
            TestRunner.Assert(ready > 2.9f && ready < 3.3f, "ready after " + ready + " s");
            TestRunner.Assert(works.GunReady, "the gun is not up");
            works.Torpedo = false;
            for (float t = 0f; t < 6f; t += Tick) Step(works);
            TestRunner.AssertEqual(0f, works[CommaDrive.Tubes]);
        });
        TestRunner.Run("The nozzles stay near the middle while the buckets are down", () =>
        {
            var works = new CommaWorks { Clear = true, Braking = true, Helm = 1f };
            for (float t = 0f; t < 3f; t += Tick) works.Step(Tick);
            TestRunner.Assert(works[CommaDrive.Steer] < 0.31f, "nozzle at " + works[CommaDrive.Steer]);
        });
        TestRunner.Run("She attacks with torpedoes left, goes home without, and fights on when there is no home", () =>
        {
            TestRunner.AssertEqual(CommaHelm.Errand.Attack, CommaHelm.Next(1, true, true));
            TestRunner.AssertEqual(CommaHelm.Errand.Home, CommaHelm.Next(0, true, true));
            TestRunner.AssertEqual(CommaHelm.Errand.Home, CommaHelm.Next(2, false, true));
            TestRunner.AssertEqual(CommaHelm.Errand.Free, CommaHelm.Next(0, true, false));
        });
        TestRunner.Run("Three boats come from three sides, all inside torpedo range", () =>
        {
            var at = Enumerable.Range(0, 3).Select(i => CommaHelm.FiringPoint(1000f, 9000f, 1000f, -3000f, i)).ToArray();
            foreach (var p in at) TestRunner.Assert(Math.Abs(Distance(p, (1000f, 9000f)) - CommaLayout.FiringRange / 2f) < 1f, "too far or too near");
            TestRunner.Assert(Math.Abs(at[1].X - 1000f) < 1f && at[1].Z < 9000f, "the middle boat does not go straight in");
            TestRunner.Assert(Distance(at[0], at[1]) > 1800f && Distance(at[1], at[2]) > 1800f, "they come from one side");
        });
        TestRunner.Run("She finds the slip from anywhere astern or abeam", () =>
        {
            foreach (float x0 in new[] { -200f, -60f, 0f, 25f, 200f })
                foreach (float z0 in new[] { -1700f, -250f, -90f, 40f })
                    foreach (float off0 in new[] { 0f, 100f, 180f, -90f })
                    {
                        float x = x0, z = z0, off = off0, v = 8f, yaw = 0f, t = 0f;
                        bool lined = false;
                        while (!CommaHelm.Docked(x, z, off, v) && t < 300f)
                        {
                            var (throttle, rudder) = CommaHelm.Dock(x, z, off, v, ref lined);
                            // Her answer to the helm: some way on, more turn with more thrust or speed, and a second's delay.
                            v += (throttle * CommaLayout.Push - 0.0036f * v * Math.Abs(v)) * Tick;
                            yaw += (-rudder * 25f * Math.Min(1f, 0.35f + Math.Abs(v) / 8f) - yaw) * Tick;
                            off += yaw * Tick;
                            x += v * (float)Math.Sin(off * Math.PI / 180.0) * Tick;
                            z += v * (float)Math.Cos(off * Math.PI / 180.0) * Tick;
                            t += Tick;
                        }
                        TestRunner.Assert(t < 300f, $"lost from {x0}, {z0} heading {off0}: ends at {x:F0}, {z:F0} heading {off:F0} at {v:F1} m/s");
                    }
        });
        RunHoist();
    }

    private static void RunHoist()
    {
        TestRunner.Run("The hoist sends one drone and stows itself", () =>
        {
            var hoist = new CommaHoist { Send = true, GateUp = true, Still = true };
            float t = 0f, sent = 0f;
            do
            {
                Step(hoist);
                t += Tick;
                if (!hoist.Released) continue;
                sent = t;
                hoist.Send = false;
                TestRunner.AssertEqual(1f, hoist[CommaHoist.Drive.Lower]);
                TestRunner.AssertEqual(1f, hoist[CommaHoist.Drive.Out]);
            } while (hoist.Busy && t < 200f);
            TestRunner.Assert(sent > 30f && sent < 60f, "sent after " + sent + " s");
            TestRunner.AssertEqual(2, hoist.Held);
            TestRunner.AssertEqual(0f, hoist[CommaHoist.Drive.Out]);
        });
        TestRunner.Run("It brings each drone back to the empty slip", () =>
        {
            foreach (int empty in new[] { 0, 1, 2 })
            {
                var hoist = new CommaHoist { Fetch = true, GateUp = true, Still = true };
                hoist.Aboard[empty] = false;
                float t = 0f;
                do
                {
                    Step(hoist);
                    t += Tick;
                    if (!hoist.Ready || t < 60f) continue;
                    hoist.Take();
                    hoist.Fetch = false;
                    TestRunner.AssertEqual(3, hoist.Held);
                } while (hoist.Busy && t < 200f);
                TestRunner.Assert(hoist.Aboard[empty] && hoist.Held == 3 && !hoist.Hanging && t < 130f, "slip " + empty + " after " + t + " s");
            }
        });
        TestRunner.Run("It waits behind the gate, and comes in alone when the drone it waits for is lost", () =>
        {
            var hoist = new CommaHoist { Fetch = true, Still = true };
            hoist.Aboard[0] = false;
            for (float t = 0f; t < 30f; t += Tick) Step(hoist);
            TestRunner.AssertEqual(0f, hoist[CommaHoist.Drive.Out]);
            hoist.GateUp = true;
            for (float t = 0f; t < 30f; t += Tick) Step(hoist);
            TestRunner.Assert(hoist.Ready, "it does not wait at the water");
            hoist.Fetch = false;
            for (float t = 0f; t < 30f; t += Tick) Step(hoist);
            TestRunner.Assert(!hoist.Busy && hoist.Held == 2 && hoist[CommaHoist.Drive.Out] == 0f, "it did not come in empty");
        });
        TestRunner.Run("With all slips full or empty it does nothing it cannot do", () =>
        {
            var hoist = new CommaHoist { Fetch = true, GateUp = true, Still = true };
            Step(hoist);
            TestRunner.Assert(!hoist.Busy, "it fetches with no slip free");
            hoist.Stock(0);
            hoist.Fetch = false;
            hoist.Send = true;
            Step(hoist);
            TestRunner.Assert(!hoist.Busy && hoist.Held == 0, "it sends from empty slips");
            hoist.Stock(2);
            TestRunner.AssertEqual(2, hoist.Held);
        });
        TestRunner.Run("The whole flight goes down the ramps, one or two go by the hoist", () =>
        {
            TestRunner.AssertEqual(6, CommaOrders.Wanted(5.2f, 0));
            TestRunner.AssertEqual(0, CommaOrders.Wanted(1.5f, 2));
            TestRunner.Assert(CommaOrders.ByRamp(6, 3) && !CommaOrders.ByRamp(6, 2) && !CommaOrders.ByRamp(2, 3), "the wrong way out");
        });
    }

    // One step of the hoist, and what must hold at every moment of it.
    private static void Step(CommaHoist hoist)
    {
        float lane = hoist[CommaHoist.Drive.Lane], beam = hoist[CommaHoist.Drive.Out], lower = hoist[CommaHoist.Drive.Lower], open = hoist[CommaHoist.Drive.Open];
        bool hung = hoist.Hanging;
        hoist.Step(Tick);
        if (hoist[CommaHoist.Drive.Lane] != lane) TestRunner.Assert(beam == 0f && lower == 0f && !hung, "it moves across with the beam out, the head down or a load");
        if (hoist[CommaHoist.Drive.Out] != beam) TestRunner.Assert(lower == 0f && (hoist.GateUp || hoist[CommaHoist.Drive.Out] < beam), "the beam moves with the head down or the gate shut");
        if (hoist[CommaHoist.Drive.Lower] != lower) TestRunner.Assert(beam == 0f || beam == 1f, "the head goes down on the way");
        if (hung && hoist[CommaHoist.Drive.Open] > open) TestRunner.Assert(lower == 1f || beam == 0f && Math.Abs(lower - CommaHoist.Lift / CommaHoist.Drop) < 1e-4f, "it lets the drone fall");
    }

    private static void Step(CommaWorks works)
    {
        works.Step(Tick);
        if (works[CommaDrive.Caps] > 0f) TestRunner.AssertEqual(1f, works[CommaDrive.Tubes]);
    }

    private static float Distance((float X, float Z) a, (float X, float Z) b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
