using System;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class PilotStanceTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Pilot Stance");

        TestRunner.Run("arms held out and ahead come to hang by the trunk, at their own length", () =>
        {
            foreach (var (o, d, a) in new[] { (.3f, .2f, .35f), (.5f, 0f, 0f), (.1f, -.2f, .4f) })
            {
                var hung = PilotStance.Hang(o, d, a, PilotStance.Splay, PilotStance.Reach);
                float length = Length(o, d, a);
                TestRunner.Assert(MathF.Abs(Length(hung.Out, hung.Down, hung.Ahead) - length) < 1e-4f, "length kept");
                TestRunner.Assert(hung.Out <= length * MathF.Sin(PilotStance.Splay * MathF.PI / 180f) + 1e-4f, "close to the side");
                TestRunner.Assert(MathF.Atan2(hung.Ahead, hung.Down) <= PilotStance.Reach * MathF.PI / 180f + 1e-4f, "not held out ahead");
                var again = PilotStance.Hang(hung.Out, hung.Down, hung.Ahead, PilotStance.Splay, PilotStance.Reach);
                TestRunner.Assert(Length(again.Out - hung.Out, again.Down - hung.Down, again.Ahead - hung.Ahead) < 1e-4f, "twice is the same");
            }
        });

        TestRunner.Run("a hanging arm and a runner's swing are left alone", () =>
        {
            TestRunner.Assert(PilotStance.Hang(.02f, .3f, .03f, PilotStance.Splay, PilotStance.Reach) == (.02f, .3f, .03f), "hanging");
            TestRunner.Assert(PilotStance.Hang(.01f, -.1f, .25f, PilotStance.Splay, 180f) == (.01f, -.1f, .25f), "forearm up in a stride");
            TestRunner.Assert(PilotStance.Hang(-.1f, .25f, 0f, PilotStance.Splay, 180f) == (-.1f, .25f, 0f), "across the body");
        });
    }

    private static float Length(float o, float d, float a) => MathF.Sqrt(o * o + d * d + a * a);
}
