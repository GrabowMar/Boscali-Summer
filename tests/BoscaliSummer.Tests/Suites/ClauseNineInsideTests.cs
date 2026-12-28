using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BoscaliSummer.Features.World.Domain;
using Motor = BoscaliSummer.Features.World.Domain.ClauseNinePlant.Motor;

namespace BoscaliSummer.Tests.Suites;

// Her inside: what is seen from where, where one can go, the machinery, the ways of the tow robot, the games and the screens.
internal static class ClauseNineInsideTests
{
    private const float Frame = 1f / 60f;

    private static void Assert(bool right, string what) => TestRunner.Assert(right, what);

    private static void Run(ClauseNinePlant plant, float seconds)
    {
        for (float t = 0f; t < seconds; t += .1f) plant.Step(.1f);
    }

    private static void On(ClauseNinePlant plant, params Motor[] motors)
    {
        foreach (Motor motor in motors)
            if (!plant.Wanted(motor)) plant.Switch(motor);
    }

    // Everything her main engine asks for, on two generators.
    private static ClauseNinePlant Ready()
    {
        var plant = new ClauseNinePlant();
        plant.Sets[1].Wanted = true;
        Run(plant, 6f);
        On(plant, Motor.Priming, Motor.FreshWater, Motor.SeaWater, Motor.Methanol);
        plant.TurningGearIn = false;
        Run(plant, 6f);
        return plant;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Inside Clause Nine");
        Sight();
        Ship();
        Plant();
        Games();
        Kitchen();
        Screens();
        TestRunner.EndSuite();
    }

    private static void Sight()
    {
        TestRunner.Run("The table of what is seen is read as it was written", () =>
        {
            byte[] Table(ushort last)
            {
                using var file = new MemoryStream();
                using var w = new BinaryWriter(file);
                foreach (float f in new[] { 10f, -4f, 2f, 5f, 4f, 3f }) w.Write(f);
                foreach (int i in new[] { 2, 2, 1, 3 }) w.Write(i);
                foreach (ulong mask in new[] { 0b01ul, 0b10ul, 1ul << 40 }) w.Write(mask);
                foreach (ushort set in new ushort[] { 0, 1, 1, last }) w.Write(set);
                w.Flush();
                return file.ToArray();
            }
            var sight = new ClauseNineSight(Table(0));
            Assert(sight.From(10.1f, -3.9f, 2.1f) == 0b01ul && sight.From(16f, -3.9f, 4.9f) == 0b10ul && sight.From(10.1f, .1f, 2.1f) == 0b10ul && sight.From(19.9f, 3.9f, 2.1f) == 0b01ul, "x runs first, then y");
            Assert(sight.From(9.9f, 0f, 2.1f) == 1ul << 40 && sight.From(12f, 0f, 5.1f) == 1ul << 40 && sight.From(12f, -900f, 3f) == 1ul << 40, "eyes that are not aboard have a set of their own");
            foreach (byte[] bad in new[] { null, new byte[12], Table(0).Take(60).ToArray(), Table(7) })
            {
                bool refused = false;
                try { _ = new ClauseNineSight(bad); }
                catch (InvalidDataException) { refused = true; }
                Assert(refused, "a broken table is refused");
            }
        });
    }

    private static void Ship()
    {
        TestRunner.Run("Her rooms are dry and the sea beside her is not", () =>
        {
            foreach (var (x, y, z, what) in new[] { (140f, 0f, 2.4f, "engine room"), (170f, 1.45f, 2.4f, "shaft tunnel"), (189f, 5f, 8.1f, "steering gear"), (90f, 0f, 6.2f, "shops"), (15f, 0f, 14.2f, "mooring deck") })
                Assert(!ClauseNineLayout.Overboard(x, y, z) && ClauseNineLayout.Aboard(x, y, z + 1.6f), what);
            foreach (var (x, y, z, what) in new[] { (100f, 20f, 6.9f, "starboard"), (100f, -20f, 7f, "port"), (-3f, 0f, 7f, "ahead"), (215f, 0f, 7f, "astern"), (100f, 0f, .2f, "under her keel"), (100f, 400f, -5f, "far out") })
                Assert(ClauseNineLayout.Overboard(x, y, z), "in the sea " + what);
            Assert(!ClauseNineLayout.Overboard(212f, 0f, 8.3f), "her stern ramp over a quay is no swim");
            Assert(ClauseNineLayout.BelowDeck(140f, 0f, 4f) && ClauseNineLayout.BelowDeck(125f, 11f, 12.2f) && !ClauseNineLayout.BelowDeck(90f, 0f, 12.2f) && !ClauseNineLayout.BelowDeck(100f, 20f, 4f), "the sea's level is hidden only inside, and only low down");
        });

        TestRunner.Run("Her hull has no steps in it", () =>
        {
            for (float z = 2f; z < 18.8f; z += .5f)
                for (float x = 0f; x < 205f; x += .5f)
                {
                    float here = ClauseNineLayout.HalfBreadth(x, z);
                    Assert(here >= 0f && here <= 16.11f, "breadth at " + x + ", " + z + ": " + here);
                    Assert(Math.Abs(ClauseNineLayout.HalfBreadth(x + .5f, z) - here) < .8f, "a jump along her at " + x + ", " + z);
                    Assert(Math.Abs(ClauseNineLayout.HalfBreadth(x, z + .5f) - here) < 3f, "a jump up her side at " + x + ", " + z);
                }
        });

        TestRunner.Run("The tow robot keeps off the edge, the ski-jump and the open lift", () =>
        {
            Assert(ClauseNineLayout.Drivable(100f, 0f, false) && ClauseNineLayout.Drivable(30f, 7f, false), "the flight deck");
            Assert(!ClauseNineLayout.Drivable(100f, 15.6f, true) && !ClauseNineLayout.Drivable(203f, 0f, true), "the edge");
            Assert(!ClauseNineLayout.Drivable(30f, -6f, true), "the ski-jump");
            Assert(ClauseNineLayout.Drivable(61f, 6.5f, true) && !ClauseNineLayout.Drivable(61f, 6.5f, false), "the lift, up and down");
        });

        TestRunner.Run("A way round what stands on the deck is found, and is free", () =>
        {
            static bool Wall(float x, float z) => !(Math.Abs(z) < 1f && x > -20f && x < 20f && !(x > 12f && x < 16f));
            var way = DeckPath.Find((0f, -8f), (0f, 8f), .5f, Wall);
            Assert(way != null && way[way.Count - 1] == (0f, 8f), "it arrives");
            (float X, float Z) at = (0f, -8f);
            float length = 0f;
            foreach (var next in way)
            {
                float leg = MathF.Sqrt((next.X - at.X) * (next.X - at.X) + (next.Z - at.Z) * (next.Z - at.Z));
                for (float s = 0f; s < leg; s += .2f) Assert(Wall(at.X + (next.X - at.X) * s / leg, at.Z + (next.Z - at.Z) * s / leg), "it does not drive through the wall at leg to " + next);
                length += leg;
                at = next;
            }
            Assert(length < 34f && way.Count <= 6, "straight lines round the gap: " + length + " m, " + way.Count + " corners");
            Assert(DeckPath.Find((0f, -8f), (3f, 8f), .5f, (_, _) => true).Count == 1, "straight on where nothing stands");
            Assert(DeckPath.Find((0f, -8f), (0f, 8f), .5f, (_, z) => Math.Abs(z) > 1f) == null, "no way through a closed wall");
            Assert(DeckPath.Find((0f, 0f), (4f, 0f), .5f, (x, z) => x * x + z * z > .2f && (x - 4f) * (x - 4f) + z * z > .2f) != null, "both ends may stand where it would not fit");
        });

        TestRunner.Run("Everybody lies in a bed aboard her, and the shore lies west", () =>
        {
            foreach (var bed in ClauseNineLayout.Beds)
                Assert(ClauseNineLayout.Aboard(bed.X, bed.Y, bed.Z) && !ClauseNineLayout.Overboard(bed.X, bed.Y, bed.Z), bed.Name);
            Assert(ClauseNineLayout.Beds.Select(b => b.Name).Distinct().Count() == ClauseNineLayout.Beds.Length, "no bed twice");
            Assert(ClauseNineLayout.Shore.All(s => s.Far <= s.Near && s.Near < -4500f), "the island's near shore is nearer than its far one");
        });
    }

    private static void Plant()
    {
        TestRunner.Run("At anchor one generator carries her for a day and nothing rings", () =>
        {
            var plant = new ClauseNinePlant();
            Run(plant, 24f * 60f);      // a day aboard passes in minutes
            Assert(plant.Live && plant.Running == 1 && plant.Load < .9f, "one generator, load " + plant.Load);
            Assert(plant.Alarms.Count == 0, string.Join(", ", plant.Alarms));
            Assert(plant.HotWater > 70f && plant.Bilge < .7f, "hot water, dry feet: bilge " + plant.Bilge);
        });

        TestRunner.Run("Her main engine starts only when everything it needs is there", () =>
        {
            var plant = new ClauseNinePlant();
            plant.Sets[1].Wanted = true;
            Run(plant, 6f);
            void Not(string why)
            {
                Assert(plant.Hindrance == why && !plant.Start(), "expected '" + why + "', got '" + plant.Hindrance + "'");
            }
            Not("THE TURNING GEAR IS IN");
            plant.TurningGearIn = plant.AirOpen = false;
            Not("THE START AIR IS SHUT");
            plant.AirOpen = true;
            Not("NO LUBE OIL PRESSURE");
            On(plant, Motor.Priming);
            Run(plant, 5f);
            Not("NO COOLING WATER");
            On(plant, Motor.FreshWater);
            Not("NO SEA WATER");
            On(plant, Motor.SeaWater);
            Not("NO METHANOL");
            On(plant, Motor.Methanol);
            float air = plant.Air;
            Assert(plant.Hindrance == null && plant.Start() && plant.Cranking && plant.Air < air, "it turns over on air");
            Assert(!plant.Start(), "one start at a time");
            Run(plant, 12f);
            Assert(plant.Firing && plant.Speed == ClauseNinePlant.Idle, "it runs at " + plant.Speed);
            Assert(plant.ShaftSpeed == 0f, "the shaft stands");
            plant.ShaftFree = true;
            Run(plant, 10f);
            Assert(Math.Abs(plant.ShaftSpeed - ClauseNinePlant.Idle / ClauseNinePlant.Gear) < .1f, "the shaft turns at " + plant.ShaftSpeed);
            Run(plant, 600f);
            Assert(plant.Firing && plant.Water < ClauseNinePlant.WaterHot && !plant.Alarms.Contains("MAIN ENGINE HOT"), "it stays cool: " + plant.Water);
            Assert(Enumerable.Range(0, 8).All(i => i == 2 || plant.Exhaust(i) < plant.Exhaust(2)), "the third cylinder is the hot one");
            plant.Stop();
            Run(plant, 30f);
            Assert(plant.Speed == 0f && plant.ShaftSpeed == 0f && plant.Trip == null, "it stops when asked to, without an alarm");
        });

        TestRunner.Run("Without water the engine stops by itself, and says why", () =>
        {
            var plant = Ready();
            Assert(plant.Start(), "it starts, else: " + plant.Hindrance);
            Run(plant, 10f);
            plant.Switch(Motor.SeaWater);
            float seconds = 0f;
            bool warned = false;
            while (plant.Firing && seconds < 300f)
            {
                Run(plant, 1f);
                seconds++;
                warned |= plant.Alarms.Contains("MAIN ENGINE HOT");
            }
            Assert(warned && plant.Trip != null && plant.Alarms.Contains("MAIN ENGINE TRIPPED"), "warned " + warned + ", trip " + plant.Trip);
            Assert(seconds > 15f, "there was time to do something about it: " + seconds + " s");
            var dry = Ready();
            dry.Start();
            Run(dry, 5f);
            dry.Switch(Motor.Methanol);
            Run(dry, .2f);
            Assert(!dry.Firing && dry.Trip == "NO METHANOL", "no fuel, no fire");
        });

        TestRunner.Run("Too much for one generator puts the lights out, and there is a way back", () =>
        {
            var plant = new ClauseNinePlant();
            On(plant, Motor.Fire, Motor.Compressor);
            Run(plant, 1f);
            Assert(plant.Live && plant.Alarms.Contains("GENERATORS OVERLOADED") && plant.Sounding, "it rings first, load " + plant.Load);
            plant.Silence();
            Assert(!plant.Sounding, "silenced");
            Run(plant, 8f);
            Assert(!plant.Live && plant.Blackout != null && plant.Alarms.Contains("BLACKOUT") && plant.Sounding, "then the breaker falls, and that rings anew");
            Assert(!plant.Runs(Motor.Boiler) && !plant.Wanted(Motor.Fire), "every motor has dropped out");
            plant.Breaker();
            Run(plant, 1f);
            Assert(plant.Live && plant.Blackout == null, "the generator still runs: breaker in, lights on");

            plant.Sets[0].Wanted = false;
            Run(plant, 12f);
            Assert(!plant.Live, "no generator, no light");
            plant.Breaker();
            Assert(!plant.Live, "a breaker alone makes no power");
            plant.Rescue();
            Run(plant, 7f);
            Assert(plant.Live && plant.Wanted(Motor.Boiler) && plant.Wanted(Motor.SteeringOne), "the engineers bring back what always runs");

            var two = new ClauseNinePlant();
            two.Sets[2].Wanted = true;
            Run(two, 6f);
            On(two, Motor.Fire, Motor.Compressor);
            Run(two, 20f);
            Assert(two.Live && two.Running == 2, "two generators carry the same");
        });

        TestRunner.Run("The anchor comes in and goes out by the shackle", () =>
        {
            var plant = new ClauseNinePlant();
            plant.Sets[1].Wanted = true;
            Run(plant, 6f);
            float chain = plant.Chain;
            plant.Anchor(1);
            Assert(plant.Windlass == 1, "it heaves");
            Run(plant, 80f);
            Assert(plant.Windlass == 0 && Math.Abs(chain - plant.Chain - ClauseNinePlant.Shackle) < .01f, "one shackle in: " + plant.Chain);
            plant.Anchor(-1);
            Run(plant, 1f);
            plant.Anchor(-1);
            Assert(plant.Windlass == 0 && plant.Chain < chain, "asked again it stops");
            for (int i = 0; i < 20; i++)
            {
                plant.Anchor(1);
                Run(plant, 80f);
            }
            Assert(plant.Chain >= 2.9f * ClauseNinePlant.Shackle, "she never comes off the ground: " + plant.Chain);
            for (int i = 0; i < 20; i++)
            {
                plant.Anchor(-1);
                Run(plant, 10f);
            }
            Assert(plant.Chain <= 7.1f * ClauseNinePlant.Shackle, "the chain has an end: " + plant.Chain);
            plant.Breaker();
            plant.Anchor(1);
            Assert(plant.Windlass == 0, "no power, no heaving");
        });

        TestRunner.Run("Pumps, tanks and the rudder answer their switches", () =>
        {
            var plant = new ClauseNinePlant();
            plant.Sets[1].Wanted = true;
            Run(plant, 6f);
            On(plant, Motor.Compressor, Motor.Bilge, Motor.Evaporator, Motor.Rotor);
            float fresh = plant.FreshTank;
            Run(plant, 60f);
            Assert(plant.Air > ClauseNinePlant.AirFull - .2f && !plant.Wanted(Motor.Compressor), "the compressor stops itself at full bottles");
            Assert(plant.Bilge < .05f && !plant.Wanted(Motor.Bilge), "the bilge pump stops itself when it draws air");
            Assert(plant.FreshTank > fresh && plant.RotorSpeed == 180f, "the evaporator makes water, the sail turns");
            plant.RudderOrder = 35f;
            Run(plant, 5f);
            float one = plant.Rudder;
            Assert(one > 5f && one < 35f, "one pump takes its time: " + one);
            Run(plant, 20f);
            Assert(plant.Rudder == 35f, "hard over");
            plant.Switch(Motor.SteeringOne);
            plant.RudderOrder = 0f;
            Run(plant, 5f);
            Assert(plant.Rudder == 35f, "no pump, no rudder");
            On(plant, Motor.SteeringOne, Motor.SteeringTwo);
            Run(plant, 5f);
            Assert(35f - plant.Rudder > 1.8f * one, "two pumps are twice as quick");
            Assert(plant.Shower(1f), "the shower is hot");
            plant.Switch(Motor.Boiler);
            for (int i = 0; i < 300; i++) plant.Shower(1f);
            Assert(!plant.Shower(1f), "until there is no hot water left");
        });

        TestRunner.Run("A read-out keeps its values in one column", () =>
        {
            Assert(ClauseNinePlant.Row("OIL", 4.6f, "BAR", "0.0") == "OIL" + new string(' ', 17) + "4.6 BAR", "'" + ClauseNinePlant.Row("OIL", 4.6f, "BAR", "0.0") + "'");
            Assert(ClauseNinePlant.Row(new string('A', 26), "XYZ").Length == 30, "a long name still has a gap");
        });
    }

    private static void Games()
    {
        TestRunner.Run("The bell strikes the half hours of a watch", () =>
        {
            Assert(ClauseNineGames.Bells(8f) == 8 && ClauseNineGames.Bells(8.5f) == 1 && ClauseNineGames.Bells(11.9f) == 7 && ClauseNineGames.Bells(0f) == 8 && ClauseNineGames.Bells(23.6f) == 7, "eight bells at the end of a watch");
        });

        TestRunner.Run("Darts score where they stick, and a game of 301 ends on nought", () =>
        {
            foreach (var (x, y, points) in new[] { (0f, 0f, 50), (.01f, 0f, 25), (0f, .103f, 60), (0f, .166f, 40), (.13f, 0f, 6), (0f, -.13f, 3), (-.13f, 0f, 11), (.103f, 0f, 18), (0f, .18f, 0), (.3f, .3f, 0) })
                Assert(ClauseNineGames.Dart(x, y).Points == points, "at " + x + ", " + y + ": " + ClauseNineGames.Dart(x, y));
            var game = new ClauseNineGames.Darts();
            for (int i = 0; i < 5; i++) Assert(!game.Throw(0f, .103f), "treble twenty " + i);
            Assert(game.Left == 1, "301 less 300: " + game.Left);
            game.Throw(0f, 0f);
            Assert(game.Left == 121 && game.Last.Contains("BUST"), "a bust gives the turn back: " + game.Left);
            var over = new ClauseNineGames.Darts();
            var dice = new Random(4);
            int thrown = 0;
            while (!over.Throw((float)(dice.NextDouble() - .5) * .3f, (float)(dice.NextDouble() - .5) * .3f) && ++thrown < 2000) Assert(over.Left > 0 && over.Left <= 301, "left " + over.Left);
            Assert(over.Left == 0 && thrown < 2000, "even bad darts end it some day: " + thrown);
        });

        TestRunner.Run("A ball goes through the hoop, off the board and to rest", () =>
        {
            static ClauseNineGames.Ball Fly(float x, float y, float z, float vx, float vy, float vz, out float seconds)
            {
                var ball = new ClauseNineGames.Ball { X = x, Y = y, Z = z, Vx = vx, Vy = vy, Vz = vz };
                for (seconds = 0f; seconds < 20f && !ball.Resting; seconds += Frame) ball.Step(Frame);
                return ball;
            }
            Assert(Fly(0f, 1f, 0f, 0f, 0f, 0f, out _).In, "dropped from above");
            var board = Fly(0f, .3f, 3f, 0f, 2.4f, -8f, out float rest);
            Assert(board.Z > 0f && rest < 20f, "it comes back from the board and lies still, z " + board.Z + " after " + rest + " s");
            Assert(!Fly(3f, 1f, 3f, 0f, 0f, 0f, out _).In, "beside it does not count");
            Assert(!Fly(0f, -1f, 0f, 0f, 3.5f, 0f, out _).In, "from below does not count");
            // From four metres out, thrown well: speed for an arc of 55 degrees that comes down in the ring.
            const float away = 4f, down = 1.4f;
            double a = 55.0 * Math.PI / 180.0, v = Math.Sqrt(9.81 * away * away / (2.0 * Math.Cos(a) * Math.Cos(a) * (away * Math.Tan(a) - down)));
            Assert(Fly(0f, -down, away, 0f, (float)(v * Math.Sin(a)), (float)(-v * Math.Cos(a)), out _).In, "a good throw goes in");
        });

        TestRunner.Run("Table tennis for one lasts as long as the bat is in time", () =>
        {
            var rally = new ClauseNineGames.Rally();
            Assert(rally.Strike() && rally.On, "the first stroke starts it");
            for (int n = 1; n <= 30; n++)
            {
                float highest = 0f, t = 0f;
                while (!(t > .2f && rally.Height <= 0f) && t < 3f)      // when it is down again
                {
                    Assert(!rally.Step(Frame), "not lost in the air at " + n);
                    highest = Math.Max(highest, rally.Height);
                    t += Frame;
                }
                Assert(highest > .1f && rally.Strike() && rally.Count == n, "stroke " + n + ", " + highest + " m high");
            }
            rally.Step(Frame);
            Assert(!rally.Strike() && !rally.On && rally.Best == 30, "too early ends it, and the best stays");
            rally.Strike();
            bool lost = false;
            for (int i = 0; i < 200 && !lost; i++) lost = rally.Step(Frame);
            Assert(lost && !rally.On && rally.Count == 0, "a ball nobody meets is lost, once");
        });

        TestRunner.Run("Football on rods goes to ten and then starts again", () =>
        {
            var table = new ClauseNineGames.Table(new Random(2));
            bool red = table.RedShoots;
            int most = 0;
            for (int i = 0; i < 400; i++)
            {
                string said = table.Shoot();
                Assert(table.RedShoots != red && said.Contains('\n') && !said.Contains("  "), said);
                red = table.RedShoots;
                most = Math.Max(most, Math.Max(table.Red, table.Blue));
                Assert(table.Red + table.Blue < 20, "nobody plays on after ten");
            }
            Assert(most == ClauseNineGames.Table.Full, "somebody wins");
        });

        TestRunner.Run("Fish bite now and then, and only a quick hand brings one up", () =>
        {
            var line = new ClauseNineGames.Line(new Random(7));
            Assert(line.Haul().Name == null, "nothing without a line in the water");
            var caught = new HashSet<string>();
            for (int n = 0; n < 200; n++)
            {
                line.Cast();
                float t = 0f;
                while (!line.Step(Frame)) Assert((t += Frame) < 25f, "a bite within 25 s");
                Assert(line.Out && line.Biting && t > 4f, "after " + t + " s");
                if (n % 4 == 0)
                {
                    for (float s = 0f; s < ClauseNineGames.Line.BiteSeconds + .1f; s += Frame) line.Step(Frame);
                    Assert(!line.Biting && line.Out && line.Haul().Name == null, "too late, it has gone");
                    continue;
                }
                caught.Add(line.Haul().Name);
                Assert(!line.Out, "the line is in");
            }
            Assert(caught.Count > 6 && !caught.Contains(null), "the sea has more than one thing in it: " + caught.Count);
        });

        TestRunner.Run("Boscali Ace can be played, lost and played again", () =>
        {
            var game = new ClauseNineArcade(new Random(5));
            var board = new PixelBoard();
            game.Press();
            for (float t = 0f; t < 90f && game.Playing; t += Frame)
            {
                if (game.Wants()) game.Press();
                game.Step(Frame);
                if (t < 2f) game.Paint(board);
            }
            Assert(game.Score > 8 || game.Best > 8, "somebody who can fly gets somewhere: " + game.Score);
            while (game.Playing) game.Step(Frame);
            int best = game.Best;
            game.Press();
            Assert(!game.Playing, "the last press of a lost game does not start the next");
            for (float t = 0f; t < 1f; t += Frame) game.Step(Frame);
            game.Press();
            Assert(game.Playing && game.Score == 0, "a second later it does");
            float alone = 0f;
            while (!game.Step(Frame)) Assert((alone += Frame) < 4f, "without a throttle she falls");
            Assert(game.Best == best, "the best stays: " + game.Best);
            game.Paint(board);
        });
    }

    private static void Kitchen()
    {
        TestRunner.Run("The curry gets done, and forgotten it burns", () =>
        {
            var pot = new ClauseNineGalley();
            int tomatoes = 3, fish = 1;
            Assert(pot.Next(tomatoes, fish) == "LIGHT THE STOVE FIRST", "cold stove");
            pot.Work(ref tomatoes, ref fish);
            Assert(pot.Now == ClauseNineGalley.Stage.Empty, "nothing happens on a cold stove");
            pot.Light();
            var said = new List<string>();
            for (float t = 0f; t < 120f && pot.Now != ClauseNineGalley.Stage.Served; t += .5f)
            {
                string next = pot.Next(tomatoes, fish);
                if (said.Count == 0 || said[said.Count - 1] != next) said.Add(next);
                pot.Work(ref tomatoes, ref fish);
                pot.Step(.5f);
            }
            Assert(pot.Now == ClauseNineGalley.Stage.Served && tomatoes == 0 && fish == 0, "served, by way of: " + string.Join(" / ", said));
            Assert(pot.Verdict.StartsWith("FISH CURRY WITH TOMATOES", StringComparison.Ordinal), pot.Verdict);
            for (float t = 0f; t < 100f; t++) pot.Step(1f);
            Assert(pot.Now == ClauseNineGalley.Stage.Empty && pot.Tomatoes == 0, "the pot is washed up");
            pot.Work(ref tomatoes, ref fish);
            for (float t = 0f; t < 60f; t++) pot.Step(1f);
            Assert(pot.Now == ClauseNineGalley.Stage.Burnt && pot.Next(0, 0) == "SCRAPE THE POT", "forgotten onions");
            pot.Work(ref tomatoes, ref fish);
            Assert(pot.Now == ClauseNineGalley.Stage.Empty, "scraped");
        });

        TestRunner.Run("The grill does what it says it will", () =>
        {
            var grill = new ClauseNineGames.Grill();
            int fish = 1;
            Assert(grill.Next(fish) == "LIGHT THE GRILL" && grill.Work(ref fish) == null && grill.Lit, "lit");
            Assert(grill.Next(fish) == "PUT YOUR FISH ON" && grill.Work(ref fish) == null && fish == 0 && grill.Hissing, "on");
            Assert(grill.Next(fish) == "WAIT FOR IT" && grill.Work(ref fish) != null && grill.Sides == 0, "too early");
            grill.Step(10f);
            Assert(grill.Next(fish) == "TURN IT" && grill.Work(ref fish) == null && grill.Sides == 1, "turned");
            grill.Step(10f);
            Assert(grill.Next(fish) == "TAKE IT OFF" && grill.Work(ref fish).Contains("Fish") && !grill.Hissing, "done");
            Assert(grill.Next(fish) == "PUT A SAUSAGE ON", "no fish left");
            grill.Work(ref fish);
            grill.Step(60f);
            Assert(fish == 0 && grill.Coal && grill.Next(fish) == "TAKE THE COAL OFF" && grill.Work(ref fish).Contains("gulls"), "coal");
        });
    }

    private static void Screens()
    {
        TestRunner.Run("Every screen can be drawn in every state she can be in", () =>
        {
            var running = Ready();
            running.ShaftFree = true;
            running.Start();
            Run(running, 20f);
            var dark = new ClauseNinePlant();
            dark.Breaker();
            Run(dark, 1f);
            var still = new float[60];
            var planes = Enumerable.Range(0, 9).Select(i => ("AN AIRCRAFT WITH A LONG NAME " + i, i % 2 == 0 ? "READY" : "FLYING", i / 8f)).ToList();
            var contacts = new List<(float, float, ClauseNinePages.Blip)> { (0f, 0f, ClauseNinePages.Blip.Plane), (90000f, -90000f, ClauseNinePages.Blip.Ship), (-3000f, 200f, ClauseNinePages.Blip.Buoy) };
            var board = new PixelBoard();
            foreach (ClauseNinePlant plant in new[] { new ClauseNinePlant(), running, dark })
                foreach (float hour in new[] { 0f, 13.37f, 23.99f })
                    foreach (var (name, whole, draw) in new (string, bool, Action)[]
                             {
                                 ("radar", true, () => ClauseNinePages.Radar(board, hour * 15f, contacts)), ("plotter", false, () => ClauseNinePages.Plotter(board, plant, hour)),
                                 ("weather", true, () => ClauseNinePages.Weather(board, hour, hour > 1f ? "Broken congestus line that is far too long to fit" : null, 9f, 271f, 13f, 1004f)),
                                 ("flights", true, () => ClauseNinePages.Flights(board, hour, planes, true, false)), ("cameras", false, () => ClauseNinePages.Cameras(board, hour, hour * 9f)),
                                 ("radio", true, () => ClauseNinePages.Radio(board, hour, hour * 3f, hour > 1f)), ("engine", true, () => ClauseNinePages.Engine(board, plant, hour)),
                                 ("mimic", true, () => ClauseNinePages.Mimic(board, plant, hour)), ("power", true, () => ClauseNinePages.Power(board, plant, hour)), ("tanks", true, () => ClauseNinePages.Tanks(board, plant, hour)),
                                 ("steering", true, () => ClauseNinePages.Steering(board, plant, hour)), ("test stand", true, () => ClauseNinePages.TestStand(board, hour, still, still, still, 59)),
                                 ("waterfall", true, () => ClauseNinePages.Waterfall(board, hour, hour * 40f)), ("film poster", true, () => ClauseNinePages.Screenless(board, hour)),
                             })
                    {
                        board.Clear();
                        draw();
                        int lit = board.Dots.Count(d => d >> 24 == 255);
                        Assert(whole ? lit == board.Dots.Length : lit > 300 && lit < board.Dots.Length / 2, name + " covers " + lit + " dots at " + hour);
                        Assert(board.Dots.Distinct().Count() > 2, name + " shows something");
                    }
            for (float t = 0f; t < ClauseNinePages.FilmSeconds; t += .5f)
            {
                ClauseNinePages.Film(board, t);
                Assert(board.Dots.All(d => d >> 24 == 255) && board.Dots.Distinct().Count() > 2, "the film at " + t);
            }
        });

        TestRunner.Run("Letters stand where they are put, and nothing is drawn beside the board", () =>
        {
            var board = new PixelBoard();
            uint white = PixelBoard.Rgb(0xFFFFFF);
            board.Text(10, 20, "I", white);
            var lit = Enumerable.Range(0, board.Dots.Length).Where(i => board.Dots[i] == white).Select(i => (X: i % PixelBoard.Width, Y: PixelBoard.Height - 1 - i / PixelBoard.Width)).ToArray();
            Assert(lit.Length > 8 && lit.All(d => d.X >= 10 && d.X < 15 && d.Y >= 20 && d.Y < 27), "five by seven dots");
            board.Clear();
            board.Box(-50, -50, 40, 40, white);
            board.Text(315, 176, "WWW", white, 3);
            board.Text(-20, -20, "WWW", white, 3);
            board.Stroke(-900, -900, 1200, 1100, white);
            board.Disc(0, 0, 9, white);
            board.Ring(320, 180, 30, white);
            Assert(PixelBoard.Rgb(0x112233) == 0xFF332211 && PixelBoard.Mix(PixelBoard.Rgb(0), white, .5f) == 0xFF808080, "red is the lowest byte");
        });

        TestRunner.Run("What can be read, done and overheard fits its page", () =>
        {
            static void Fits(string where, string page) => Assert(page.Contains('\n') && page.Length < 420 && page.All(c => c == '\n' || (c >= ' ' && c < 127)), where + ": " + page);
            foreach (var doing in ClauseNineTexts.Doings)
            {
                Assert(doing.Value.Prompt == doing.Value.Prompt.ToUpperInvariant() && doing.Value.Clip.StartsWith("clause-", StringComparison.Ordinal) && doing.Value.Lines.Length > 1, doing.Key);
                foreach (string line in doing.Value.Lines) Fits(doing.Key, line);
                Assert(!ClauseNineTexts.Reading.ContainsKey(doing.Key), doing.Key + " is offered twice");
            }
            foreach (var text in ClauseNineTexts.Reading) Assert(text.Value.Prompt == text.Value.Prompt.ToUpperInvariant() && !text.Value.Prompt.Contains('\n'), text.Key + ": a prompt is one line of capitals");
            foreach (string page in ClauseNineTexts.InTheSafe.Concat(ClauseNineTexts.Cat).Concat(ClauseNineTexts.Stations).Concat(new[]
                     { ClauseNineTexts.Fed, ClauseNineTexts.Washed, ClauseNineTexts.Hot, ClauseNineTexts.Cold, ClauseNineTexts.Unlocked, ClauseNineTexts.Locked, ClauseNineTexts.TenReps, new ClauseNineGalley().Verdict }))
                Fits("small things", page);
        });
    }
}
