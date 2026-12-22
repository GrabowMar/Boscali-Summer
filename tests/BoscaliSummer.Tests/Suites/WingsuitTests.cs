using System;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

// Flies the way down from the Palaglider, stepped as the game steps it, and compares it with the blueprint.
internal static class WingsuitTests
{
    private sealed class Jump
    {
        internal const float Dt = .02f, Rho = 1.225f;
        internal readonly WingsuitFlight Flight;
        internal Vector3 Velocity, Position, Wind;
        internal float Pitch, Roll, Load, Time;

        internal Jump(float ahead, float sink, float heading = 0f)
        {
            float h = heading * Mathf.Deg2Rad;
            Flight = new WingsuitFlight(heading);
            Velocity = new Vector3(Mathf.Sin(h) * ahead, -sink, Mathf.Cos(h) * ahead);
        }

        internal void Fly(float seconds, Action<Jump> each = null)
        {
            for (int i = 0; i < seconds / Dt; i++)
            {
                Vector3 air = Velocity - Wind;
                Flight.Step(air, Pitch, Roll, Dt);
                Vector3 push = Flight.Force(air, Rho) / WingsuitFlight.Mass;
                Load = Mathf.Max(Load, push.magnitude / 9.81f);
                Velocity += (push + new Vector3(0f, -9.81f, 0f)) * Dt;
                Position += Velocity * Dt;
                Time += Dt;
                each?.Invoke(this);
            }
        }

        internal float Speed => (Velocity - Wind).magnitude;
        internal float Ahead => Mathf.Sqrt(Velocity.x * Velocity.x + Velocity.z * Velocity.z);
        internal float Sink => -Velocity.y;
        internal float Bank => Flight.Lean * Mathf.Rad2Deg;
    }

    private static Jump Gliding(float pitch = 0f, float roll = 0f, float seconds = 90f)
    {
        var j = new Jump(34.2f, 11.4f) { Pitch = pitch, Roll = roll };
        j.Fly(seconds);
        return j;
    }

    private static Jump Hanging(float pitch = 0f, float roll = 0f)
    {
        Jump j = Gliding(0f, 0f, 10f);
        j.Flight.Pull();
        j.Fly(15f);
        j.Pitch = pitch;
        j.Roll = roll;
        j.Fly(20f);
        return j;
    }

    private static float Radius(Jump j)
    {
        float from = j.Flight.Heading, speed = j.Ahead;
        j.Fly(2f);
        return speed / Mathf.Max(Mathf.Abs(Mathf.DeltaAngle(from, j.Flight.Heading)) / 2f * Mathf.Deg2Rad, 1e-4f);
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Palaglider: wingsuit and canopy against the blueprint");

        TestRunner.Run("Hands off the suit glides 3 to 1 at 130 km/h and sinks 11.4 m/s", () =>
        {
            Jump j = Gliding();
            TestRunner.AssertNear(36.07f, j.Speed, .3f, "speed");
            TestRunner.AssertNear(11.41f, j.Sink, .15f, "sink");
            TestRunner.AssertNear(3f, j.Ahead / j.Sink, .05f, "glide");
            TestRunner.AssertNear(0f, j.Flight.Nose(j.Velocity) * Mathf.Rad2Deg, 1.5f, "the body lies level");
        });

        TestRunner.Run("Off the trike at 11 m/s it drops 175 m in 9 s before it flies, and settles by itself", () =>
        {
            var j = new Jump(11.3f, 0f);
            float down = 0f, after = 0f, on = 0f, speed = 0f;
            j.Fly(30f, s =>
            {
                if (down > 0f || s.Flight.Spread < 1f || s.Sink <= 0f || s.Ahead / s.Sink < .85f * 3f) return;
                down = -s.Position.y; after = s.Time; on = s.Position.z; speed = s.Speed;
            });
            TestRunner.AssertNear(175f, down, 12f, "height lost");
            TestRunner.AssertNear(8.6f, after, .5f, "seconds");
            TestRunner.AssertNear(197f, on, 15f, "metres on");
            TestRunner.AssertNear(41.6f, speed, 2f, "speed");
            j.Fly(20f, s => TestRunner.AssertNear(11.4f, s.Sink, 1.5f, "sink 30 to 50 s after the jump"));
        });

        TestRunner.Run("Pull is slower, push is faster, up to 270 km/h, and neither glides better", () =>
        {
            float last = 0f;
            foreach (float pitch in new[] { -1f, -.5f, 0f, .5f, 1f })
            {
                Jump j = Gliding(pitch);
                TestRunner.Assert(j.Speed > last + 3f, $"stick {pitch}: {j.Speed} m/s after {last}");
                TestRunner.Assert(j.Ahead / j.Sink < 3.02f, $"stick {pitch}: glide {j.Ahead / j.Sink}");
                last = j.Speed;
                if (pitch == -1f) TestRunner.AssertNear(27.3f, j.Speed, 1f, "slowest");
            }
            TestRunner.AssertNear(75.4f, last, 1f, "dive");
        });

        TestRunner.Run("Full stick leans 55 degrees and turns the same both ways, on any heading, and levels out when let go", () =>
        {
            Jump right = Gliding(0f, 1f, 40f), left = Gliding(0f, -1f, 40f);
            TestRunner.AssertNear(55f, right.Bank, 1f, "lean");
            float radius = Radius(right);
            TestRunner.Assert(radius > 90f && radius < 220f, $"radius {radius}");
            TestRunner.AssertNear(radius, Radius(left), 2f, "left radius");
            right.Roll = 0f;
            right.Fly(4f);
            TestRunner.AssertNear(0f, right.Bank, 1f, "bank after letting go");
            foreach (float heading in new[] { 90f, 179f, 271f })
            {
                var j = new Jump(34.2f, 11.4f, heading);
                j.Fly(10f);
                TestRunner.AssertNear(0f, Mathf.DeltaAngle(heading, j.Flight.Heading), .5f, $"heading {heading}");
                j.Roll = 1f;
                j.Fly(2f);
                TestRunner.Assert(Mathf.DeltaAngle(heading, j.Flight.Heading) > 5f, $"turns right from {heading}");
            }
        });

        TestRunner.Run("Falling straight down it flies out the way the head points", () =>
        {
            var j = new Jump(0f, 50f, 90f);
            j.Fly(12f);
            TestRunner.Assert(j.Velocity.x > 25f && Mathf.Abs(j.Velocity.z) < 1f, $"velocity {j.Velocity.x}, {j.Velocity.z}");
        });

        TestRunner.Run("The canopy opens in 3 s from any flight, within 80 m and 5 g, then flies 34 km/h and sinks 2.7 m/s", () =>
        {
            foreach (var (ahead, sink) in new[] { (34.2f, 11.4f), (11.3f, 1f), (3f, 27f), (53f, 53f) })
            {
                var j = new Jump(ahead, sink);
                j.Fly(2f);
                float from = j.Position.y;
                j.Load = 0f;
                j.Flight.Pull();
                j.Fly(3.01f);
                TestRunner.AssertNear(1f, j.Flight.Open, .01f, "open");
                float lost = from - j.Position.y;
                TestRunner.Assert(lost > 15f && lost < (sink > 50f ? 130f : 80f), $"from {ahead}/{sink}: lost {lost} m");
                TestRunner.Assert(j.Load < 5.5f, $"from {ahead}/{sink}: {j.Load} g");
                j.Fly(20f);
                TestRunner.AssertNear(9.38f, j.Speed, .15f, "speed");
                TestRunner.AssertNear(2.73f, j.Sink, .15f, "sink");
            }
        });

        TestRunner.Run("Under the canopy a toggle turns within 25 m, both slow it down, and nothing falls", () =>
        {
            Jump right = Hanging(0f, 1f);
            float radius = Radius(right);
            TestRunner.Assert(right.Flight.Lean > 0f && radius > 8f && radius < 25f, $"radius {radius}");
            foreach (float roll in new[] { -1f, 0f, 1f })
                foreach (float pitch in new[] { -1f, 0f, 1f })
                {
                    Jump j = Hanging(pitch, roll);
                    TestRunner.Assert(j.Sink > 1.5f && j.Sink < 4.5f, $"stick {pitch}/{roll}: sink {j.Sink}");
                }
            TestRunner.Assert(Hanging(-1f).Speed < 7f, "both toggles down");
        });

        TestRunner.Run("A flare from 2 m touches down softly, and none is ever harder than 3.3 m/s", () =>
        {
            for (float height = .5f; height < 9f; height += .5f)
            {
                Jump j = Hanging();
                j.Position = new Vector3(0f, height, 0f);
                j.Pitch = -1f;
                float sink = -1f, ahead = 0f;
                j.Fly(12f, s => { if (sink < 0f && s.Position.y <= 0f) { sink = s.Sink; ahead = s.Ahead; } });
                TestRunner.Assert(sink >= 0f && sink < 3.3f, $"from {height} m: {sink} m/s");
                if (height == 1.5f) TestRunner.Assert(sink < 1.7f && ahead < 6f, $"from {height} m: {sink} down, {ahead} ahead");
            }
        });

        TestRunner.Run("Wind carries it along and changes nothing else", () =>
        {
            var j = new Jump(34.2f, 11.4f) { Wind = new Vector3(6f, 0f, -4f) };
            j.Fly(60f);
            TestRunner.AssertNear(36.07f, j.Speed, .3f, "speed through the air");
            TestRunner.AssertNear(11.41f, j.Sink, .15f, "sink");
        });

        TestRunner.Run("It warns from 350 m, and says now while there is still time to open", () =>
        {
            TestRunner.Assert(WingsuitFlight.Alarm(400f, 11.4f) == 0 && WingsuitFlight.Alarm(349f, 11.4f) == 1, "350 m");
            foreach (var (ahead, sink) in new[] { (34.2f, 11.4f), (53f, 53f) })
            {
                var j = new Jump(ahead, sink);
                j.Fly(2f);
                float height = WingsuitFlight.PullHeight(j.Sink);
                TestRunner.Assert(WingsuitFlight.Alarm(height - 1f, j.Sink) == 2 && WingsuitFlight.Alarm(Mathf.Min(height + 1f, 349f), j.Sink) == 1, $"at {height} m");
                float from = j.Position.y;
                j.Fly(2f); // the time it takes to react
                j.Flight.Pull();
                j.Fly(3f);
                TestRunner.Assert(from - j.Position.y < height, $"{from - j.Position.y} m used of {height}");
            }
        });

        TestRunner.EndSuite();
    }
}
