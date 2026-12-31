using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FathomTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Fathom");
        TestRunner.Run("Her rooms make up the whole ship and balance on her centre of mass", () =>
        {
            TestRunner.Assert(Math.Abs(FathomLayout.Parts.Sum(p => p.Share) - 1f) < 1e-4f, "the shares do not add up");
            TestRunner.Assert(Math.Abs(FathomLayout.Parts.Sum(p => p.Share * p.Z) - FathomLayout.CentreOfMassZ) < 0.05f, "she would float nose up or down");
            foreach (var part in FathomLayout.Parts)
                foreach (string beside in part.Beside.Split(' '))
                    TestRunner.Assert(FathomLayout.Parts.Single(p => p.Name == beside).Beside.Split(' ').Contains(part.Name), part.Name + " and " + beside);
        });
        TestRunner.Run("She dives as deep as the sea floor allows and stays up where she cannot hide", () =>
        {
            TestRunner.AssertEqual(FathomLayout.LaunchDepth, FathomLayout.Target(1000f, false));
            TestRunner.AssertEqual(30f - FathomLayout.Floor, FathomLayout.Target(30f, false));
            TestRunner.AssertEqual(-FathomLayout.Freeboard, FathomLayout.Target(20f, true));
            float edge = FathomLayout.Floor + FathomLayout.LeastDepth + 1f;
            TestRunner.AssertEqual(-FathomLayout.Freeboard, FathomLayout.Target(edge, false));
            TestRunner.Assert(FathomLayout.Target(edge, true) > 0f, "she comes up although she is already down");
        });
        TestRunner.Run("She gets to her depth in time and stays there", () =>
        {
            float depth = -FathomLayout.Freeboard, sinking = 0f, deepest = 0f;
            for (float t = 0f; t < 90f; t += 0.02f)
            {
                sinking += (FathomLayout.Trim(depth, FathomLayout.LaunchDepth, sinking, 1f) - sinking * Math.Abs(sinking)) * 0.02f;
                depth += sinking * 0.02f;
                deepest = Math.Max(deepest, depth);
            }
            TestRunner.Assert(Math.Abs(depth - FathomLayout.LaunchDepth) < 0.3f && Math.Abs(sinking) < 0.05f, "she is at " + depth);
            TestRunner.Assert(deepest < FathomLayout.LaunchDepth + 0.5f, "she went down to " + deepest);
        });
        TestRunner.Run("Deep water does not sink her, flooding, crushing and capsizing do", () =>
        {
            TestRunner.Assert(!FathomLayout.Lost(1f, FathomLayout.LaunchDepth, 1f), "she is sunk at launch depth");
            TestRunner.Assert(!FathomLayout.Lost(1f - FathomLayout.Parts.Max(p => p.Share), 0f, 1f), "one flooded room sinks her");
            TestRunner.Assert(FathomLayout.Lost(0.5f, 0f, 1f) && FathomLayout.Lost(1f, 70f, 1f) && FathomLayout.Lost(1f, 0f, 0.5f), "she cannot be sunk");
        });
        TestRunner.Run("She fires at every depth she sails at, not from too deep or lying over", () =>
        {
            TestRunner.Assert(FathomLayout.CanLaunch(FathomLayout.LaunchDepth + 0.5f, 1f) && FathomLayout.CanLaunch(-FathomLayout.Freeboard, 1f), "she cannot fire");
            TestRunner.Assert(FathomLayout.CanLaunch(10f, (float)Math.Cos(7.5 * Math.PI / 180)), "she cannot fire on the way up");
            TestRunner.Assert(!FathomLayout.CanLaunch(30f, 1f) && !FathomLayout.CanLaunch(10f, 0.8f), "she fires when she should not");
        });
        TestRunner.Run("The tubes empty from forward, one after the other", () =>
        {
            for (int loaded = 10; loaded > 0; loaded--)
            {
                int next = FathomLayout.NextCell(10, loaded);
                TestRunner.AssertEqual(10 - loaded, next);
                TestRunner.Assert(FathomLayout.Loaded(next, 10, loaded) && !FathomLayout.Loaded(next, 10, loaded - 1), "cell " + next);
            }
        });
        TestRunner.Run("A missile leaves the water before its motor lights, still on its way up", () =>
        {
            // From the middle of a tube at launch depth: the marks lie 4.91 m under her origin.
            float height = -FathomLayout.LaunchDepth - 4.91f, rising = FathomLayout.Eject, time = 0f;
            while (!FathomLayout.Lights(height, rising, time))
            {
                rising += (-9.81f + (height < 0f ? FathomLayout.Lift : 0f)) * 0.02f;
                height += rising * 0.02f;
                time += 0.02f;
            }
            TestRunner.Assert(height - FathomLayout.HalfMissile > 0f && rising > 0f, "it lights " + height + " m over the sea at " + rising + " m/s");
            TestRunner.Assert(time < 3.2f, "it takes " + time + " s");
        });
    }
}
