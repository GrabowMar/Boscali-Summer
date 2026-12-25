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
        TestRunner.Run("Cave sight: the cube of a camera, what it sees, and in through an opening", Sight);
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

        TestRunner.Run("90x60 m tight tunnel keeps 24 m floor clearance, under roof, with right-hand offset", () =>
        {
            var tight = CaveRoutes.From(new CaveInfo
            {
                nodes = new float[] { -1350, 260, 0, 100, 60, -1000, 260, 0, 45, 60, 0, 260, 0, 45, 60, 1000, 260, 0, 45, 60 },
                links = new[] { 0, 1, 1, 2, 2, 3 },
                gates = new[] { 0 },
                lids = Array.Empty<float>(),
            });
            TestRunner.Assert(tight != null, "tight tunnel routes built");
            CaveLeg lowLeg = tight.Next(new Vec3(-500f, 284f, 0f), 500f, new Vec3(900f, 284f, 0f), 500f, 15f, 100f, out Vec3 lowAim, out _);
            CaveLeg highLeg = tight.Next(new Vec3(-500f, 284f, 0f), 500f, new Vec3(900f, 284f, 0f), 500f, 50f, 100f, out Vec3 highAim, out _);
            TestRunner.AssertEqual(CaveLeg.Follow, lowLeg, "follows tight tunnel");
            TestRunner.AssertEqual(CaveLeg.Follow, highLeg, "follows tight tunnel at high ask");
            TestRunner.AssertNear(284f, lowAim.Y, 0.5f, "clamps low ask to floor + 24 m");
            TestRunner.Assert(highAim.Y <= 290.1f && highAim.Y >= 284f, "caps high ask at half 60 m headroom: " + highAim.Y);
            TestRunner.Assert(lowAim.Z < -8f && lowAim.Z > -12f, "keeps right (~10 m in 45 m half-width): " + lowAim.Z);
            TestRunner.AssertNear(30f, tight.Middle(new Vec3(-500f, 284f, 0f), 500f), 0.1f, "boresight middle headroom");
        });

        TestRunner.Run("buried cave visibility filter keeps Built/inside and underground bases, hides outside and waterfalls", () =>
        {
            TestRunner.Assert(CaveVisibilityFilter.KeepWhenBuried("Caves", "rock", 50f, 500f), "Caves always kept");
            TestRunner.Assert(CaveVisibilityFilter.KeepWhenBuried("Built", "inside", 260f, 480f), "Built/inside kept");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Built", "outside", 50f, 50f), "Built/outside hidden");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Built", "waterfalls", 200f, 250f), "Built/waterfalls hidden");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Built", "lift 6.5", 200f, 200f), "surface lift hidden");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Built", "wall", 20f, 20f), "legacy surface wall hidden");
            TestRunner.Assert(CaveVisibilityFilter.KeepWhenBuried("Airfields", "strip_5", 260f, 480f), "underground airfield kept");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Airfields", "strip_1", 22f, 22f), "surface airfield hidden");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Airfields", "strip_4", 10f, 10f), "open sinkhole floor base hidden when buried");
            TestRunner.Assert(CaveVisibilityFilter.KeepWhenBuried("Roads", "road_0", 6f, 350f), "tunnel road kept");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Roads", "road_1", 400f, 400f), "surface road hidden");
            TestRunner.Assert(CaveVisibilityFilter.KeepWhenBuried("Water", "water_0", 0f, 350f), "underground water kept");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Terrain", "tile", 100f, 100f), "Terrain hidden");
            TestRunner.Assert(!CaveVisibilityFilter.KeepWhenBuried("Horizon", "margin", 0f, 0f), "Horizon hidden");
        });

        TestRunner.Run("underground airbase capture rejects units on plateau overhead and allows surface bases freely", () =>
        {
            TestRunner.Assert(UndergroundCapture.IsUnderground(260f, 480f), "Hall One under 480 m plateau is underground");
            TestRunner.Assert(!UndergroundCapture.IsUnderground(22f, 22f), "surface strip is not underground");
            TestRunner.Assert(!UndergroundCapture.IsUnderground(10f, 10f), "open sinkhole base is not underground");
            TestRunner.Assert(!UndergroundCapture.IsUnderground(20f, -200f), "carrier over sea is not underground");
            TestRunner.Assert(UndergroundCapture.WithinVerticalBand(260f, 260f, 480f), "unit on Hall One deck captures");
            TestRunner.Assert(UndergroundCapture.WithinVerticalBand(320f, 260f, 480f), "helo hovering 60 m above Hall One deck captures");
            TestRunner.Assert(!UndergroundCapture.WithinVerticalBand(480f, 260f, 480f), "unit on plateau overhead cannot capture Hall One");
            TestRunner.Assert(!UndergroundCapture.WithinVerticalBand(10f, 260f, 480f), "unit 250 m below Hall One cannot capture");
            TestRunner.Assert(UndergroundCapture.WithinVerticalBand(400f, 22f, 22f), "surface base imposes no vertical band");
        });
    }

    // Two cubes of 100 m side by side from x 0, with rock beyond; three parts; one opening at the west end that faces west.
    private static void Sight()
    {
        using var file = new System.IO.MemoryStream();
        using var to = new System.IO.BinaryWriter(file);
        foreach (int v in new[] { 3, 1, 1, 2, 1, 3 }) to.Write(v);
        foreach (float v in new[] { 0f, 0f, 0f, 100f }) to.Write(v);
        foreach (ushort v in new ushort[] { 1, 2, 0 }) to.Write(v);
        to.Write(new byte[] { CaveSight.Daylight, CaveSight.Sea, 0, 255, 255, 0 });
        foreach (float v in new[] { 0f, 50f, 50f, -1f, 0f, 0f }) to.Write(v);
        to.Write(new byte[] { 0b011, 0b110, 0b001 });
        byte[] data = file.ToArray();
        var sight = new CaveSight(data);

        TestRunner.Assert(sight.At(50, 50, 50, out float depth, out float light) == 0 && depth == 0f && light == 1f, "the middle of the first cube");
        TestRunner.Assert(sight.At(100.1f, 50, 50, out depth, out light) == 1, "just over the border");
        TestRunner.AssertNear(.5f, depth, .01f, "depth runs smoothly from cube to cube");
        TestRunner.Assert(sight.At(205, 95, 5, out depth, out _) == 1 && depth > .99f, "a camera at the very wall takes the cube beside it");
        TestRunner.Assert(sight.At(320, 50, 50, out _, out _) == -1 && sight.At(50, 900, 50, out _, out _) == -1, "nothing in the rock or far above");
        TestRunner.Assert(sight.Sees(0, 0) && sight.Sees(0, 1) && !sight.Sees(0, 2) && !sight.Sees(1, 0) && sight.Sees(1, 2), "the parts of each cube");
        TestRunner.Assert(sight.Has(0, CaveSight.Daylight) && !sight.Has(1, CaveSight.Daylight) && sight.Has(1, CaveSight.Sea | CaveSight.Trees), "what shows of the outside");
        TestRunner.Assert(sight.Faces(0, -500, 50, 50, 900) && !sight.Faces(0, 500, 50, 50, 900) && !sight.Faces(0, -5000, 50, 50, 900) && sight.Faces(0, -500, 5000, 50, 900), "an opening is looked into from its open side, near by over the ground");
        TestRunner.Assert(sight.SeenThrough(0, 0) && !sight.SeenThrough(0, 1), "what shows through it");
        TestRunner.Assert(sight.Opening(0) == (0f, 50f, 50f), "where it is");
        bool threw = false;
        try { _ = new CaveSight(data[..^1]); } catch (System.IO.InvalidDataException) { threw = true; }
        TestRunner.Assert(threw, "a table cut short is refused");
    }
}
