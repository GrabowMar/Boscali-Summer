using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class ClauseNineTests
{
    // ground: how far below the hinge it lies at a distance behind her, NaN for none. The hinge is 3.43 m over the water.
    private static float Dip(Func<float, float> ground) => ClauseNineLayout.RampDip(ClauseNineLayout.RampReach.Select(ground).ToArray());

    // How far over ground at that distance and depth the ramp ends up.
    private static float Over(float dip, float reach, float below) => below - (float)Math.Tan(dip * Math.PI / 180.0) * reach;

    public static void Run()
    {
        TestRunner.BeginSuite("Clause Nine");

        TestRunner.Run("Her hull carries all her weight and floats level", () =>
        {
            var hull = ClauseNineLayout.Parts.Where(p => p.Share > 0f).ToArray();
            TestRunner.Assert(Math.Abs(hull.Sum(p => p.Share) - 1f) < 0.001f, "the shares add up to the whole ship");
            TestRunner.Assert(Math.Abs(hull.Sum(p => p.Share * p.Z) - ClauseNineLayout.CentreOfMassZ) < 0.1f, "buoyancy acts under the centre of mass");
        });

        TestRunner.Run("Water spreads both ways between hull parts that touch", () =>
        {
            foreach (var part in ClauseNineLayout.Parts.Where(p => p.Share > 0f))
                foreach (string beside in part.Beside.Split(' '))
                    TestRunner.Assert(ClauseNineLayout.Parts.Any(p => p.Name == beside && p.Beside.Split(' ').Contains(part.Name)), part.Name + " and " + beside);
        });

        TestRunner.Run("A plane is sent to her only if its brakes can stop it there", () =>
        {
            TestRunner.Assert(ClauseNineLayout.Stops(50.3f, 7.7f, 139f), "a fully loaded Cricket at 15 knots: 150 m, flown in the game");
            TestRunner.Assert(!ClauseNineLayout.Stops(50.3f, 0f, 139f), "the same one with the ship stopped: 200 m, it ran off the bow");
            TestRunner.Assert(!ClauseNineLayout.Stops(70f, 7.7f, 139f), "a fast jet");
            TestRunner.Assert(ClauseNineLayout.Stops(0f, 7.7f, 139f), "a plane that lands upright");
        });

        TestRunner.Run("The stern ramp comes down on a low quay only", () =>
        {
            float end = Over(Dip(x => x < 5f ? float.NaN : 1.43f), 14.5f, 1.43f);
            TestRunner.Assert(end > 0.1f && end < 0.14f, "its end stops 12 cm over a 2 m quay, not in it: " + end);
            float up = Dip(x => x < 12.5f ? float.NaN : -0.52f);
            TestRunner.Assert(Over(up, 12.5f, -0.52f) > 0.1f && Over(up, 14.5f, -0.52f) < 0.3f, "it clears the edge of a quay higher than its hinge");
            float step = Dip(x => x < 5f ? float.NaN : x == 9f ? 0.7f : 1.43f);
            TestRunner.Assert(Over(step, 9f, 0.7f) > 0.1f && Over(step, 14.5f, 1.43f) < 0.6f, "a step in the way holds it up");
            TestRunner.Assert(float.IsNaN(Dip(x => x < 5f ? float.NaN : x == 9f ? -0.2f : 1.43f)), "a wall in the way leaves its end in the air");
            TestRunner.Assert(float.IsNaN(Dip(x => x > 14f ? float.NaN : 1.43f)), "nothing under its end");
            TestRunner.Assert(float.IsNaN(Dip(x => x > 14f ? 5f : float.NaN)), "the ground is too low");
            TestRunner.Assert(float.IsNaN(Dip(x => -3f)), "the quay is too high");
        });

        TestRunner.EndSuite();
    }
}
