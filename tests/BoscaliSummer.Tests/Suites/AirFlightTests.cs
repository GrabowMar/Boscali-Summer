using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

public static class AirFlightTests
{
    private const float Dt = 0.02f;

    public static void Run()
    {
        TestRunner.BeginSuite("Air packages in formation");

        TestRunner.Run("The flight's point reaches its target, at its height, and clears the ridge in between", () =>
        {
            var path = new FlightPath();
            path.Start(new Vec3(0f, 1500f, 0f), new Vec3(0f, 0f, 200f), Vec3.Forward);
            var order = new FlightOrder { Point = new Vec3(20000f, 0f, 30000f), AltitudeM = 1500f, PaceMps = 220f };
            float lowest = float.MaxValue, seconds = 0f;
            while ((path.Pos - order.Point).Horizontal.Length > 1000f && seconds < 400f)
            {
                path.Step(order, HighestAhead(path), 100f, 0f, rotary: false, Dt);
                lowest = MathF.Min(lowest, path.Pos.Y - Ground(path.Pos));
                seconds += Dt;
            }
            TestRunner.Assert(seconds < 230f, $"there in {seconds:F0} s");
            TestRunner.Assert(lowest > 500f, $"never lower than {lowest:F0} m above the ground");
            TestRunner.Assert(path.Speed <= 221f, "no faster than it was told");
        });

        TestRunner.Run("It circles at the radius it was given, wider when nobody may fly that slowly", () =>
        {
            TestRunner.AssertNear(4000f, Orbit(4000f, 220f, 90f, rotary: false), 400f, "a jet orbit");
            TestRunner.AssertNear(1500f, Orbit(1500f, 45f, 0f, rotary: true), 150f, "a helicopter orbit");
            float wide = Orbit(2500f, 220f, 170f, rotary: false);
            TestRunner.Assert(wide > 5000f && wide < 7500f, $"fast jets need {wide:F0} m");
        });

        TestRunner.Run("It waits for those who fall behind", () =>
        {
            var path = new FlightPath();
            path.Start(default, new Vec3(0f, 0f, 200f), Vec3.Forward);
            var order = new FlightOrder { Point = new Vec3(0f, 0f, 90000f), AltitudeM = 0f, PaceMps = 200f };
            for (int i = 0; i < 3000; i++) path.Step(order, 0f, 100f, 2000f, rotary: false, Dt);
            TestRunner.AssertNear(140f, path.Speed, 1f, "a straggler two kilometres back slows everyone");
        });

        TestRunner.Run("It goes round air defences, and not back and forth between two ways round", () =>
        {
            DangerCircle[] circles = { new DangerCircle(1000f, 25000f, 8000f), new DangerCircle(-9000f, 42000f, 7000f) };
            var path = new FlightPath();
            path.Start(new Vec3(0f, 1500f, 0f), new Vec3(0f, 0f, 200f), Vec3.Forward);
            var order = new FlightOrder { AltitudeM = 1500f, PaceMps = 220f };
            Vec3 goal = new Vec3(0f, 0f, 60000f);
            int side = 0, turns = 0;
            float nearest = float.MaxValue, seconds = 0f;
            while ((path.Pos - goal).Horizontal.Length > 1000f && seconds < 600f)
            {
                int before = side;
                if (MathF.Abs(seconds % 0.5f) < Dt) order.Point = FlightPath.Around(path.Pos, goal, circles, 2, ref side);
                if (before != 0 && side != 0 && side != before) turns++;
                path.Step(order, 0f, 100f, 0f, rotary: false, Dt);
                foreach (DangerCircle c in circles)
                    nearest = MathF.Min(nearest, Scalar.Distance2D(path.Pos.X, path.Pos.Z, c.X, c.Z) / c.Radius);
                seconds += Dt;
            }
            TestRunner.Assert(seconds < 330f, $"there in {seconds:F0} s");
            TestRunner.Assert(nearest > 0.97f, $"no nearer than {nearest:F2} of the radius");
            TestRunner.AssertEqual(0, turns, "it never changed its mind");

            side = 0;
            Vec3 straight = FlightPath.Around(new Vec3(1000f, 0f, 24000f), goal, circles, 1, ref side);
            TestRunner.Assert(straight.Z == goal.Z && side == 0, "already inside: straight out to the target");
        });

        TestRunner.Run("Fighters wait outside the air defences over their target", () =>
        {
            DangerCircle[] circles = { new DangerCircle(0f, 30000f, 9000f), new DangerCircle(0f, 18000f, 5000f) };
            Vec3 post = FlightPath.Outside(new Vec3(0f, 0f, 30000f), default, circles, 2);
            TestRunner.Assert(!circles[0].Holds(post) && !circles[1].Holds(post) && post.Z > 8000f, $"post at {post.Z:F0} m");
            Vec3 free = FlightPath.Outside(new Vec3(0f, 0f, 60000f), default, circles, 2);
            TestRunner.AssertNear(60000f, free.Z, 0.1f, "a clear target is held where it is");
        });

        TestRunner.Run("Strikers and escorts go in together, each for its own kind of enemy, and come out together", () =>
        {
            var ships = new List<WarAirShipQuery>
            {
                new WarAirShipQuery(0f, 1500f, 0f, false), new WarAirShipQuery(2000f, 1500f, -3000f, false),
                new WarAirShipQuery(0f, 3000f, -1000f, true), new WarAirShipQuery(500f, 3000f, -1000f, true),
            };
            bool Commit(float ground, float air, bool escorts, bool committed, out float[] reach)
            {
                var targets = new List<WarAirTargetCandidate>
                {
                    new WarAirTargetCandidate(1, 0f, 1500f, ground, false, false, true, false, 0f),
                    new WarAirTargetCandidate(2, 0f, 3000f, air, true, false, false, false, 1f),
                };
                reach = new[] { 10000f, 10000f, 10000f, 10000f, 0f, 30000f, 0f, 30000f };
                return WarAirDoctrine.CommitElement(WarAirPackageKind.EscortedStrike, ships, targets, reach, escorts, committed);
            }

            TestRunner.Assert(!Commit(12000f, 90000f, false, false, out float[] r) && r[0] == 0f && r[2] == 0f, "too far: everyone holds formation");
            TestRunner.Assert(r[5] == 30000f, "the escorts' own reach is left alone");
            TestRunner.Assert(Commit(9000f, 90000f, false, false, out r) && r[0] > 13000f && r[2] > 13000f, "one near enough: the pair goes in");
            TestRunner.Assert(Commit(13000f, 90000f, false, true, out _), "in the fight it is not let go at once");
            TestRunner.Assert(!Commit(14000f, 90000f, false, true, out _), "until it is well away");
            TestRunner.Assert(!Commit(90000f, 5000f, false, false, out _), "strikers leave a passing aircraft alone");
            TestRunner.Assert(Commit(90000f, 25000f, true, false, out _), "their escorts do not");
            TestRunner.Assert(!Commit(1000f, 90000f, true, false, out _), "and escorts leave the ground alone");
        });

        TestRunner.Run("Helicopters shoot from a distance; a beaten flight goes home", () =>
        {
            TestRunner.Assert(WarAirDoctrine.CommitRange(air: false, rotary: true, 8000f) > 8000f, "helicopters break formation outside their missiles' range");
            TestRunner.Assert(WarAirDoctrine.CommitRange(air: true, rotary: false, 20000f) > 30000f, "fighters turn in long before they can shoot");
            TestRunner.Assert(WarAirDoctrine.GivesUp(4, 2, 4) && WarAirDoctrine.GivesUp(2, 1, 2), "half lost and outnumbered two to one");
            TestRunner.Assert(!WarAirDoctrine.GivesUp(4, 3, 8) && !WarAirDoctrine.GivesUp(4, 2, 2), "otherwise it stays");
        });

        TestRunner.EndSuite();
    }

    /// <summary>Flat, with a 1,400 m ridge across the way between 12 and 15 km.</summary>
    private static float Ground(Vec3 p) => p.Z > 12000f && p.Z < 15000f ? 1400f : 0f;

    private static float HighestAhead(FlightPath path)
    {
        float top = Ground(path.Pos);
        for (float s = 2f; s <= 60f; s += 2f) top = MathF.Max(top, Ground(path.Pos + path.Vel * s));
        return top;
    }

    private static float Orbit(float radius, float pace, float minSpeed, bool rotary)
    {
        var path = new FlightPath();
        path.Start(new Vec3(0f, 1000f, -3f * radius), new Vec3(0f, 0f, pace), Vec3.Forward);
        var order = new FlightOrder { RadiusM = radius, AltitudeM = 1000f, PaceMps = pace };
        for (int i = 0; i < 40000; i++) path.Step(order, 0f, minSpeed, 0f, rotary, Dt);
        float far = 0f, near = float.MaxValue;
        for (int i = 0; i < 20000; i++)
        {
            path.Step(order, 0f, minSpeed, 0f, rotary, Dt);
            far = MathF.Max(far, path.Pos.Horizontal.Length);
            near = MathF.Min(near, path.Pos.Horizontal.Length);
        }
        TestRunner.Assert(far - near < 0.1f * radius, $"a steady ring ({near:F0} to {far:F0} m)");
        return 0.5f * (far + near);
    }
}
