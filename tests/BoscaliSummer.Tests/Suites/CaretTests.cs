using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CaretTests
{
    private const float Tick = 0.05f;

    public static void Run()
    {
        TestRunner.BeginSuite("Caret");
        TestRunner.Run("Her weight and her lift add up", () =>
        {
            TestRunner.Assert(Math.Abs(CaretLayout.Parts.Sum(p => p.Weight) - 1f) < 1e-4f, "the weights do not add up");
            TestRunner.Assert(Math.Abs(CaretLayout.Parts.Sum(p => p.Lift) - 1f) < 1e-4f, "the legs do not carry her");
            TestRunner.Assert(CaretLayout.Under + CaretLayout.KneelDepth / 4f < 1f, "kneeling would put the legs right under");
            TestRunner.AssertEqual((int)Drive.Count, CaretLayout.Seconds.Length);
            var names = CaretLayout.Parts.Select(p => p.Name).ToList();
            foreach (var joint in CaretLayout.Joints)
            {
                TestRunner.Assert(names.Contains(joint.On), joint.Name + " hangs on " + joint.On + ", which comes later or not at all");
                names.Add(joint.Name);
            }
        });
        TestRunner.Run("Folded Hammerheads fit side by side on the table, and turn with it inside the bay", () =>
        {
            const float half = 1.51f, wall = 7.6f;
            TestRunner.Assert(-2f * CaretLayout.Lane > 2f * half && CaretLayout.Lane - CaretLayout.OuterLane > 2f * half, "they touch each other");
            // the widest corners of the drone, from its middle: beside the nose and at the tail
            foreach (var (x, z) in new[] { (0.12f, 4.53f), (half, 3.6f), (1.38f, 2.76f), (1.18f, 4f), (0.4f, 4.52f) })
                TestRunner.Assert(Math.Sqrt(Math.Pow(x - CaretLayout.OuterLane, 2) + z * z) < wall, "a drone sweeps the wall of the bay");
        });
        TestRunner.Run("She throws all her drones, one after the other, and only over a clear deck", () =>
        {
            var works = new CaretWorks { Drones = true, Shoot = true };
            int shot = 0;
            for (float t = 0f; t < 900f && shot < 6; t += Tick)
            {
                works.Step(Tick);
                Check(works);
                if (!works.DroneReady) continue;
                works.DroneFired();
                shot++;
                TestRunner.AssertEqual(6 - shot, works.Held);
            }
            TestRunner.AssertEqual(6, shot);
            works.Drones = works.Shoot = false;
            Run(works, 60f);
            foreach (Drive drive in new[] { Drive.Flap, Drive.Shot, Drive.Deflector, Drive.Lift, Drive.Nets }) TestRunner.AssertEqual(0f, works[drive]);
        });
        TestRunner.Run("The next drone is on the rail within 45 seconds of a shot", () =>
        {
            var works = new CaretWorks { Drones = true, Shoot = true };
            float last = 0f;
            for (float t = 0f; t < 600f && works.Held > 0; t += Tick)
            {
                works.Step(Tick);
                if (!works.DroneReady) continue;
                works.DroneFired();
                TestRunner.Assert(t - last < 45f, "it took her " + (t - last) + " s");
                last = t;
            }
            TestRunner.AssertEqual(0, works.Held);
        });
        TestRunner.Run("At rest a full ship keeps one drone on the rail, any other keeps it free", () =>
        {
            var works = new CaretWorks();
            Run(works, 60f);
            TestRunner.Assert(works.OnCat && works.OnFeeder && works[Drive.Lift] <= 0f && !works.Busy, "she stirs in harbour");
            works.Drones = works.Shoot = true;
            while (!works.DroneReady) works.Step(Tick);
            works.DroneFired();
            Run(works, 60f); // the next one is up
            works.Drones = works.Shoot = false;
            Run(works, 150f);
            TestRunner.AssertEqual(5, works.Held);
            TestRunner.Assert(works.DeckClear && !works.OnCat, "the rail is not clear");
            TestRunner.Assert(!works.Busy, "her motors hum although nothing moves");
        });
        TestRunner.Run("Orders that come and go never jam the feeder", () =>
        {
            for (int seed = 0; seed < 60; seed++)
            {
                var dice = new Random(seed);
                var works = new CaretWorks();
                works.Stock(1 + seed % 6, 18);
                int held = works.Held;
                for (int turn = 0; turn < 12; turn++)
                {
                    works.Drones = works.Shoot = dice.Next(2) == 0;
                    Run(works, dice.Next(1, 25));
                    TestRunner.AssertEqual(held, works.Held);
                }
                works.Drones = works.Shoot = true;
                for (float t = 0f; t < 120f && !works.DroneReady; t += Tick) works.Step(Tick);
                TestRunner.Assert(works.DroneReady, "jammed with seed " + seed);
            }
        });
        TestRunner.Run("The arm takes a drone out of the air and it goes below", () =>
        {
            var works = new CaretWorks();
            works.Stock(4, 18);
            Run(works, 120f);
            TestRunner.Assert(works.DeckClear, "the deck is not clear");
            works.Inbound = true;
            for (float t = 0f; t < 60f && !works.CatchReady; t += Tick) { works.Step(Tick); Check(works); }
            TestRunner.Assert(works.CatchReady, "the arm never came out");
            works.Catch();
            for (float t = 0f; t < 120f; t += Tick) { works.Step(Tick); Check(works); TestRunner.AssertEqual(5, works.Held); }
            TestRunner.Assert(!works.Caught && !works.Rolling && !works.OnCat && works[Drive.Arm] <= 0f, "it is still on deck");
        });
        TestRunner.Run("Torpedoes leave from the side of the target first, and those of the drone boats stay with them", () =>
        {
            var works = new CaretWorks { Torpedoes = true, Side = -1 };
            int[] from = new int[12];
            int shot = 0;
            for (float t = 0f; t < 900f && shot < 12; t += Tick)
            {
                works.Step(Tick);
                Check(works);
                int mouth = works.TorpedoReady;
                if (mouth < 0) continue;
                from[shot++] = mouth;
                works.TorpedoFired();
                TestRunner.AssertEqual(18 - shot, works.Torpedo);
            }
            TestRunner.AssertEqual("0 0 0 0 0 0 1 1 1 1 1 1", string.Join(" ", from));
            Run(works, 120f);
            TestRunner.AssertEqual(6, works.LeftBoats);
            foreach (Drive drive in new[] { Drive.Kneel, Drive.Gate, Drive.Ramps, Drive.Boat1, Drive.Boat2, Drive.Boat3, Drive.DoorP, Drive.DoorS, Drive.TorpedoP, Drive.TorpedoS })
                TestRunner.AssertEqual(0f, works[drive]);
        });
        TestRunner.Run("No stern door opens at speed", () =>
        {
            var works = new CaretWorks { Rush = true, Hoist = true, Slow = false };
            Run(works, 120f);
            TestRunner.AssertEqual(0f, works[Drive.Gate]);
        });
        TestRunner.Run("The drone boats roll down the ramps one after another, and the gate opens alone for the hoist", () =>
        {
            var works = new CaretWorks { Hoist = true };
            Run(works, 60f);
            TestRunner.Assert(works[Drive.Gate] >= 1f && works[Drive.Kneel] <= 0f && works[Drive.Ramps] <= 0f, "the hoist needs the gate and nothing else");
            works.Hoist = false;
            works.Rush = true;
            int gone = 0;
            for (float t = 0f; t < 200f; t += Tick)
            {
                works.Step(Tick);
                Check(works);
                for (int i = 0; i < CaretLayout.Boats; i++)
                    if (works.Aboard[i] && works[Drive.Boat1 + i] >= 1f)
                    {
                        TestRunner.AssertEqual(gone++, i);
                        works.Aboard[i] = false;
                        works.Boats--;
                        works.Set(Drive.Boat1 + i, 0f);
                        works.Stock(6, 12 + 2 * works.Boats);
                        TestRunner.AssertEqual(12, works.LeftP + works.LeftS);
                        works.Rush = works.Boats > 0;
                    }
            }
            TestRunner.AssertEqual(3, gone);
            TestRunner.Assert(works[Drive.Gate] <= 0f && works[Drive.Kneel] <= 0f, "she is still open and kneeling");
            works.Boats = 3;
            works.Stock(6, 12);
            TestRunner.AssertEqual(6, works.LeftBoats);
        });
        TestRunner.Run("Any count of ammunition can be laid out on board", () =>
        {
            for (int drones = 0; drones <= 6; drones++)
                for (int torpedoes = 0; torpedoes <= 18; torpedoes++)
                {
                    var works = new CaretWorks();
                    works.Stock(drones, torpedoes);
                    TestRunner.AssertEqual(drones, works.Held);
                    TestRunner.AssertEqual(torpedoes, works.Torpedo);
                    works.Stock(6, 18);
                    TestRunner.AssertEqual(6, works.Held);
                    TestRunner.AssertEqual(18, works.Torpedo);
                }
        });
    }

    private static void Run(CaretWorks works, float seconds)
    {
        for (float t = 0f; t < seconds; t += Tick)
        {
            works.Step(Tick);
            Check(works);
        }
    }

    // What must never be out of place at the same time.
    private static void Check(CaretWorks works)
    {
        float Of(Drive drive) => works[drive];
        TestRunner.Assert(Of(Drive.Shot) <= 0f || Of(Drive.Arm) <= 0f, "a shot under the arm");
        TestRunner.Assert(Of(Drive.Shot) <= 0f || Of(Drive.Shot) >= 1f || !works.OnCat || (Of(Drive.Nets) >= 1f && Of(Drive.Flap) >= 1f), "a shot over a folded flap or net");
        TestRunner.Assert(Of(Drive.Fetch) <= 0f || Of(Drive.Carousel) == (float)Math.Round(Of(Drive.Carousel)), "the table turns over the feeder");
        TestRunner.Assert(Of(Drive.Fetch) <= 0f || Of(Drive.Lane) <= 0f || Of(Drive.Lane) >= 1f, "the feeder runs ahead between two lanes");
        TestRunner.Assert(Of(Drive.Feed) <= 0f || (Of(Drive.Lift) >= 1f && Of(Drive.Fetch) <= 0f && Of(Drive.Lane) <= 0f), "the feeder runs into the shaft");
        TestRunner.Assert(Of(Drive.Lift) <= 0f || (Of(Drive.Shot) <= 0f && Of(Drive.Spread) <= 0f && !works.Rolling), "the lift leaves without its shuttle, with wings out or under a drone coming home");
        TestRunner.Assert(Of(Drive.TorpedoP) <= 0f || Of(Drive.DoorP) >= 1f, "a drum through the port door");
        TestRunner.Assert(Of(Drive.TorpedoS) <= 0f || Of(Drive.DoorS) >= 1f, "a drum through the starboard door");
        float boats = Math.Max(Of(Drive.Boat1), Math.Max(Of(Drive.Boat2), Of(Drive.Boat3)));
        TestRunner.Assert(boats <= 0f || (Of(Drive.Ramps) >= 1f && Of(Drive.Gate) >= 1f && Of(Drive.Kneel) >= 1f), "a boat out over a raised ramp");
        TestRunner.Assert(new[] { Drive.Boat1, Drive.Boat2, Drive.Boat3 }.Count(b => Of(b) > 0f) <= 1, "two boats out");
        TestRunner.Assert(Of(Drive.Tip) <= 0f || Of(Drive.Swarm) >= 1f, "the box tips in its well");
    }
}
