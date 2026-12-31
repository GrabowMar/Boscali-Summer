using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

// Flies the Boscalloon's air and force model straight up and down as the game steps it, and shoots holes into its cloth.
internal static class BoscalloonTests
{
    private const float Dt = .02f, Rho = 1.225f;

    private sealed class Ride
    {
        internal BoscalloonAir Air = new BoscalloonAir { Fill = 1f, Heat = BoscalloonDomain.LevelHeat(Rho) };
        internal readonly BoscalloonHoles Holes = new BoscalloonHoles();
        internal float Throttle = .3f, Brake, Height = 300f, Climb, Ahead, Stick, Burnt, Touched = float.NaN, Hottest;

        internal Ride Fly(float seconds)
        {
            for (int i = 0; i < seconds / Dt; i++)
            {
                bool grounded = Height <= 0f;
                float wanted = BoscalloonDomain.Climb(Throttle, Brake, Height, grounded);
                Air.Step(Rho, BoscalloonDomain.Aim(Rho, Climb, wanted, Air.Fill, BoscalloonDomain.Settles(wanted, Height, grounded)), Holes.Leak(Rho, Air.Heat), true, Dt);
                Holes.Tear(1f, Dt);
                if (Air.Fire) Burnt += Dt;
                Hottest = Mathf.Max(Hottest, Air.Heat);
                Vector3 push = BoscalloonDomain.Push(Rho, Air.Heat, Air.Fill, new Vector3(0f, Climb, Ahead), new Vector3(0f, 0f, BoscalloonDomain.Fan(Stick, Ahead)), grounded, false);
                float mass = BoscalloonDomain.Mass + BoscalloonDomain.AirMass * Air.Fill;
                if (grounded) push.y += 4f * BoscalloonDomain.Castor(-Height, new Vector3(0f, Climb, 0f), Vector3.up, false, Air.Fill).y;
                Climb += (push.y / mass - 9.81f) * Dt;
                Ahead += push.z / mass * Dt;
                Height += Climb * Dt;
                if (Height <= 0f && float.IsNaN(Touched)) Touched = -Climb;
            }
            return this;
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite(nameof(BoscalloonTests));

        TestRunner.Run("a third of throttle stays level and burns a tenth of the time", () =>
        {
            Ride ride = new Ride().Fly(240f);
            TestRunner.AssertNear(300f, ride.Height, 8f);
            TestRunner.AssertNear(0f, ride.Climb, .4f);
            TestRunner.Assert(ride.Burnt > 5f && ride.Burnt < 40f, "the burner is on now and then: " + ride.Burnt);
        });

        TestRunner.Run("full throttle climbs at six metres a second and never ruins the cloth", () =>
        {
            Ride ride = new Ride { Throttle = 1f }.Fly(90f);
            TestRunner.AssertNear(BoscalloonDomain.MaxClimb, ride.Climb, 1f);
            TestRunner.Assert(ride.Hottest + BoscalloonDomain.Ambient(Rho) <= BoscalloonDomain.Hottest + .01f, "too hot: " + ride.Hottest);
        });

        TestRunner.Run("throttle off sinks and lands softly, and it stays down until asked", () =>
        {
            Ride ride = new Ride { Throttle = 0f, Height = 120f }.Fly(150f);
            TestRunner.Assert(ride.Touched > 0f && ride.Touched < 1.8f, "touches down at " + ride.Touched);
            TestRunner.Assert(ride.Height < .5f, "it bounced back up to " + ride.Height);
            ride.Throttle = .8f;
            TestRunner.Assert(ride.Fly(30f).Height > 20f, "it does not lift off again");
        });

        TestRunner.Run("with the vent pulled it is down for good at the first touch", () =>
        {
            Ride ride = new Ride { Throttle = 0f, Brake = 1f, Height = 60f };
            for (int i = 0; i < 90 && float.IsNaN(ride.Touched); i++) ride.Fly(1f);
            TestRunner.Assert(ride.Touched > 0f && ride.Touched < 1.5f, "touches down at " + ride.Touched);
            for (int i = 0; i < 20; i++) TestRunner.Assert(ride.Fly(1f).Height < BoscalloonDomain.Down, "it hops " + ride.Height + " m high");
        });

        TestRunner.Run("the fan drives it as fast as its data sheet says", () =>
            TestRunner.AssertNear(BoscalloonDomain.FanSpeed, new Ride { Stick = 1f }.Fly(60f).Ahead, .4f));

        TestRunner.Run("a kicked balloon swings back upright", () =>
        {
            // small angles: lean and its rate about one axis
            float lean = .25f, rate = .2f;
            for (float t = 0f; t < 25f; t += Dt)
            {
                rate += BoscalloonDomain.Right(new Vector3(0f, 1f, -Mathf.Sin(lean)), Vector3.zero, new Vector3(rate, 0f, 0f), 0f, 1f, false).x / BoscalloonDomain.Inertia(1f).x * Dt;
                lean += rate * Dt;
                TestRunner.Assert(Mathf.Abs(lean) < .5f, "it tips over");
            }
            TestRunner.AssertNear(0f, lean, .02f);
        });

        TestRunner.Run("the cloth rises off the basket as it fills and never folds down through itself", () =>
        {
            var rows = new Vector3[BoscalloonDomain.Rows];
            float before = 0f;
            for (float fill = 0f; fill <= 1.001f; fill += .05f)
            {
                BoscalloonDomain.Sew(Mathf.Min(fill, 1f), rows);
                for (int i = 1; i < rows.Length; i++) TestRunner.Assert(rows[i].y > rows[i - 1].y, "row " + i + " at " + fill);
                float crown = rows[rows.Length - 1].y;
                TestRunner.Assert(crown > before, "the crown sinks at " + fill);
                before = crown;
            }
            TestRunner.AssertNear(BoscalloonDomain.HeightM - BoscalloonDomain.HangHeight, before, .1f);
        });

        TestRunner.Run("a round leaves two holes, where it goes in and where it comes out", () =>
        {
            Vector3 from = new Vector3(4f, 13f, 60f), way = new Vector3(0f, .02f, -1f);
            TestRunner.Assert(BoscalloonDomain.Pierce(from, way, 90f, out Vector2 enters, out Vector2 leaves), "it misses");
            Vector3 a = BoscalloonDomain.Spot(enters), b = BoscalloonDomain.Spot(leaves);
            TestRunner.Assert(a.z > 5f && b.z < -5f, "in at " + a + ", out at " + b);
            TestRunner.AssertNear(4f, a.x, .3f);
            TestRunner.AssertNear(4f, b.x, .3f);
            TestRunner.Assert(!BoscalloonDomain.Pierce(new Vector3(9f, 13f, 60f), -Vector3.forward, 90f, out _, out _), "past it");
            TestRunner.Assert(Vector3.Distance(BoscalloonDomain.Spot(BoscalloonDomain.Facing(new Vector3(30f, 14f, 0f))), new Vector3(8.2f, 14f, 0f)) < .5f, "a blast on the right tears the right side");
        });

        TestRunner.Run("a big tear runs to the next tape and stops, a small hole stays small", () =>
        {
            var holes = new BoscalloonHoles();
            holes.Shot(new Vector2(.5f, 14f), .02f);
            holes.Shot(new Vector2(.2f, 14f), .10f);
            for (int i = 0; i < 1000; i++) holes.Tear(1f, Dt);
            TestRunner.AssertNear(.044f, holes.All[0].w, .001f);
            TestRunner.AssertNear(.64f, holes.All[1].w, .01f);
            TestRunner.Assert(!holes.Tear(1f, Dt), "it still tears");
        });

        TestRunner.Run("holes high up lose more air than holes near the mouth", () =>
        {
            BoscalloonHoles high = new BoscalloonHoles(), low = new BoscalloonHoles();
            high.Burst(new Vector2(.5f, 23f), .25f);
            low.Burst(new Vector2(.5f, 1.5f), .25f);
            TestRunner.AssertNear(high.Area, low.Area, .001f);
            TestRunner.Assert(high.Leak(Rho, 63f) > 2f * low.Leak(Rho, 63f), "the crown leaks no more than the mouth");
        });

        TestRunner.Run("a burst of gunfire costs gas, one missile is survived, four bring it down gently", () =>
        {
            float whole = new Ride().Fly(120f).Burnt;
            var shot = new Ride();
            for (int i = 0; i < 24; i++) shot.Holes.Shot(new Vector2(.3f + i * .02f, 12f + i * .4f), .05f); // twelve rounds, in and out
            TestRunner.Assert(shot.Fly(120f).Burnt > whole * 1.2f && shot.Height > 280f, "gunfire: burnt " + shot.Burnt + " s, " + whole + " s whole, at " + shot.Height + " m");
            float half = BoscalloonDomain.BlastHole(Mathf.Pow(10f, 1f / 3f), 1f);
            var once = new Ride();
            once.Holes.Burst(new Vector2(.5f, 16f), half);
            TestRunner.Assert(once.Fly(120f).Height > 250f, "one missile: down to " + once.Height + " m, " + once.Holes.Area + " m2");
            var many = new Ride { Throttle = 1f };
            for (int i = 0; i < 4; i++) many.Holes.Burst(new Vector2(.1f + i * .25f, 17f), half);
            many.Fly(240f);
            TestRunner.Assert(many.Touched > 1f && many.Touched < 9f, "four missiles: touches down at " + many.Touched + " m/s, height " + many.Height);
        });

        TestRunner.Run("past the last free hole the cloth still loses what is shot out of it", () =>
        {
            var holes = new BoscalloonHoles();
            for (int i = 0; i < 200; i++) holes.Shot(new Vector2(Mathf.Repeat(i * .618f, 1f), 3f + i * .1f), .03f);
            TestRunner.AssertEqual(BoscalloonHoles.Room, holes.Count);
            TestRunner.AssertNear(200f * 2.56f * .03f * .066f, holes.Area, .15f);
            holes.Mend();
            TestRunner.AssertNear(0f, holes.Leak(Rho, 63f), 1e-6f);
        });
    }
}
