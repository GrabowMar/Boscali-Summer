using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class AirfieldLookTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Airfield marks (AirfieldLook)");

        TestRunner.Run("Only open and busy airfields can be used, every other one says why", () =>
        {
            foreach (AirfieldUse use in (AirfieldUse[])System.Enum.GetValues(typeof(AirfieldUse)))
            {
                bool usable = use == AirfieldUse.Open || use == AirfieldUse.Busy;
                TestRunner.AssertEqual(usable, AirfieldLook.Usable(use), use.ToString());
                TestRunner.AssertEqual(usable, AirfieldLook.Why(use).Length == 0, use + " reason");
            }
            TestRunner.AssertEqual("Base", AirfieldLook.Caption("Base", AirfieldUse.Busy), "usable: the name alone");
            TestRunner.AssertEqual("Base  ·  no hangars left", AirfieldLook.Caption("Base", AirfieldUse.NoHangars), "name and reason");
        });

        TestRunner.Run("Names stay on the map and cover no disc and no other name", () =>
        {
            var map = new AirfieldBox(0f, 0f, 300f, 200f);
            var taken = new List<AirfieldBox> { new(191f, 91f, 18f, 18f), new(211f, 91f, 18f, 18f) };
            TestRunner.Assert(AirfieldLook.TryLabel(100f, 150f, 60f, 16f, 14f, map, taken, false, out AirfieldBox at), "room beside the disc");
            TestRunner.AssertNear(114f, at.X, .01f, "right of the disc");
            TestRunner.AssertNear(142f, at.Y, .01f, "level with it");
            TestRunner.Assert(AirfieldLook.TryLabel(200f, 100f, 60f, 16f, 14f, map, taken, false, out at), "a neighbour on the right");
            TestRunner.AssertNear(126f, at.X, .01f, "goes to the left");
            TestRunner.Assert(AirfieldLook.TryLabel(290f, 20f, 60f, 16f, 14f, map, taken, false, out at) && at.X + at.W <= 300f, "stays on the map at its edge");
            TestRunner.Assert(!AirfieldLook.TryLabel(150f, 150f, 400f, 16f, 14f, map, taken, false, out _), "wider than the map");
            TestRunner.AssertEqual(5, taken.Count, "every placed name is taken into account, a dropped one is not");
            var full = new List<AirfieldBox> { new(0f, 0f, 300f, 200f) };
            TestRunner.Assert(!AirfieldLook.TryLabel(100f, 100f, 60f, 16f, 14f, map, full, false, out _), "no free side");
            TestRunner.Assert(AirfieldLook.TryLabel(280f, 100f, 60f, 16f, 14f, map, full, true, out at), "the chosen field is named anyway");
            TestRunner.Assert(at.X >= 0f && at.X + at.W <= 300f && at.X + at.W < 280f, "on the map, on the free side of its disc");
        });

        TestRunner.Run("A mark fits its room and each state shows", () =>
        {
            var inks = new AirfieldInks(new Rgba(0f, .5f, 1f, 1f), new Rgba(0f, 0f, 0f, .9f), new Rgba(1f, 1f, 1f, 1f), new Rgba(1f, .8f, .4f, 1f));
            var q = new AvQuadBuffer(AirfieldLook.Quads);
            int Paint(bool usable, bool hovered, bool chosen, bool home = false)
            {
                q.Clear();
                AirfieldLook.Paint(q, 50f, 50f, 1f, usable, hovered, chosen, inks, home);
                TestRunner.Assert(!q.Overflowed, "fits " + usable + hovered + chosen + home);
                return q.Count;
            }
            int plain = Paint(true, false, false);
            TestRunner.Assert(Paint(true, false, false, true) > plain, "a filled centre on the home field");
            TestRunner.Assert(Paint(true, false, true, true) == Paint(true, false, true), "the ringed field needs no centre");
            Paint(true, true, false, true);
            TestRunner.Assert(Paint(true, true, false) > plain, "a ring under the pointer");
            TestRunner.Assert(Paint(true, false, true) > plain, "a ring on the chosen one");
            TestRunner.Assert(Paint(true, true, true) > plain, "both");
            Paint(false, false, false);
            TestRunner.Assert(MaxX(q) <= 50f + AirfieldLook.Radius + 3f, "a plain one stays small");
        });
    }

    private static float MaxX(AvQuadBuffer q)
    {
        float most = float.MinValue;
        for (int i = 0; i < q.Count * 4; i++) most = System.Math.Max(most, q.X[i]);
        return most;
    }
}
