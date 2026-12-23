using System;
using System.Linq;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CaveRouteTests
{
    private const float Land = 1000f;   // the land's height everywhere but over the shaft, whose floor is at 200

    // A tunnel at floor 200 from a gate in the west (0) through 1, 2 to a chamber (3) under a window, a spiral up from there (4..11) to the gate above it (12),
    // and a side cave to the north (13, 14).
    private static CaveInfo Info()
    {
        var nodes = new System.Collections.Generic.List<float> { -1350, 200, 0, 150, 100, -1000, 200, 0, 80, 120, -500, 200, 0, 80, 120, 0, 200, 0, 300, 150 };
        var links = new System.Collections.Generic.List<int> { 0, 1, 1, 2, 2, 3 };
        for (int k = 0; k < 8; k++)
        {
            double a = k * Math.PI / 4;
            nodes.AddRange(new[] { (float)(200 * Math.Sin(a)), 320 + 100 * k, (float)(200 * Math.Cos(a)), 80, 0 });
            links.AddRange(new[] { 3 + k, 4 + k });
        }
        nodes.AddRange(new float[] { 0, 1080, 0, 200, 0, 0, 200, 600, 60, 100, 0, 200, 1100, 60, 100 });
        links.AddRange(new[] { 11, 12, 3, 13, 13, 14 });
        return new CaveInfo { nodes = nodes.ToArray(), links = links.ToArray(), gates = new[] { 0, 12 }, lids = new float[] { 0, 0, 400, 400, 0, Land } };
    }

    private static float Ground(Vec3 p) => p.Horizontal.Length < 400f ? 200f : p.X < -1050f ? 200f : Land;

    /// <summary>Flies a point along the advice, 20 m a step; the steps it took, or -1.</summary>
    private static int Fly(CaveRoutes r, Vec3 at, Vec3 goal, Action<Vec3, CaveLeg> see = null)
    {
        for (int step = 0; step < 1500; step++)
        {
            CaveLeg leg = r.Next(at, Ground(at), goal, Ground(goal), 40f, 120f, out Vec3 aim, out _);
            see?.Invoke(at, leg);
            Vec3 off = aim - at;
            if (leg != CaveLeg.ToGate && (goal - at).Horizontal.Length < 25f) return step;
            at += off.Normalized * Math.Min(20f, off.Length);
        }
        return -1;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("22b. Cave routes");
        CaveRoutes r = CaveRoutes.From(Info());

        TestRunner.Run("a malformed or missing table gives no routes", () =>
        {
            TestRunner.Assert(CaveRoutes.From(null) == null && CaveRoutes.From(new CaveInfo()) == null, "no table");
            CaveInfo bad = Info();
            bad.links[0] = 99;
            TestRunner.Assert(CaveRoutes.From(bad) == null, "a link to nowhere");
        });

        TestRunner.Run("from outside the nearest way in, through the tunnel, up the side cave", () =>
        {
            bool gate = false;
            float roof = 0f;
            int steps = Fly(r, new Vec3(-4000f, 600f, 300f), new Vec3(0f, 200f, 1100f), (p, leg) =>
            {
                gate |= leg == CaveLeg.ToGate;
                if (r.Inside(p, Ground(p)) && p.Horizontal.Length > 400f) roof = Math.Max(roof, p.Y);
            });
            TestRunner.Assert(steps > 0, "arrives");
            TestRunner.Assert(gate, "by a gate");
            TestRunner.Assert(roof < 320f, "never into the tunnel's roof: " + roof);
        });

        TestRunner.Run("out of the caves to a goal outside, and the game's own flying after the gate", () =>
        {
            CaveLeg last = CaveLeg.Follow;
            TestRunner.Assert(Fly(r, new Vec3(0f, 250f, 1100f), new Vec3(-6000f, 900f, 0f), (_, leg) => last = leg) > 0, "arrives");
            TestRunner.Assert(last == CaveLeg.Free, "free outside");
        });

        TestRunner.Run("down the shaft from above, never through its wall", () =>
        {
            float wide = 0f;
            int steps = Fly(r, new Vec3(3000f, 1200f, 0f), new Vec3(0f, 200f, 0f), (p, _) => { if (p.Y < Land - 20f) wide = Math.Max(wide, p.Horizontal.Length); });
            TestRunner.Assert(steps > 0 && wide < 300f, "steps " + steps + ", widest " + wide);
        });

        TestRunner.Run("straight across the window when only passing, at the rim's height", () =>
        {
            CaveLeg leg = r.Next(new Vec3(-300f, 1100f, 0f), 200f, new Vec3(5000f, 1000f, 0f), Land, 40f, 200f, out Vec3 aim, out _);
            TestRunner.Assert(leg == CaveLeg.Follow && aim.Y >= Land + 40f && aim.X > -200f, leg + " " + aim);
            TestRunner.AssertEqual(CaveLeg.Free, r.Next(new Vec3(-3000f, 1100f, 0f), 200f, new Vec3(5000f, 1000f, 0f), Land, 40f, 200f, out _, out _), "far from it");
        });

        TestRunner.Run("keeps right, so two that meet in the tunnel pass each other", () =>
        {
            r.Next(new Vec3(-900f, 240f, 0f), Land, new Vec3(0f, 200f, 600f), Land, 40f, 120f, out Vec3 east, out float pace);
            r.Next(new Vec3(-600f, 240f, 0f), Land, new Vec3(-6000f, 200f, 0f), 200f, 40f, 120f, out Vec3 west, out _);
            TestRunner.Assert(east.Z < -10f && west.Z > 10f, east + " " + west);
            TestRunner.Assert(pace > 40f, "fast on the straight: " + pace);
        });

        TestRunner.Run("a helicopter handed over at 133 m/s is braked gently, and slow enough before the way in", () =>
        {
            float speed = 133f, gone = 0f;
            for (; speed > 45f && gone < 9000f; gone += speed * .1f) speed -= 9.81f * CaveRoutes.Tilt(speed) * .1f;   // the lean's own braking, no drag counted
            TestRunner.Assert(CaveRoutes.Tilt(133f) < .21f && CaveRoutes.Tilt(45f) > .44f, "lean " + CaveRoutes.Tilt(133f));
            TestRunner.Assert(gone < 3000f, "within sight of the way in: " + gone);
        });

        TestRunner.Run("slows for a bend and near the goal", () =>
        {
            r.Next(new Vec3(200f, 700f, 0f), 200f, new Vec3(0f, 200f, 0f), 200f, 40f, 120f, out _, out float bend);
            r.Next(new Vec3(-30f, 240f, 1070f), Land, new Vec3(0f, 200f, 1100f), Land, 40f, 120f, out _, out float close);
            TestRunner.Assert(bend < 40f && close < 15f, bend + " " + close);
        });
    }
}
