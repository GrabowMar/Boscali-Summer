using System;
using System.Linq;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class ClauseNineAboardTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Life aboard Clause Nine");

        TestRunner.Run("A towed Cricket comes to the launch spot without a jump", () =>
        {
            foreach (var (x, z, heading) in new[] { (6.5f, 42f, 0f), (7.6f, 63f, 20f), (-8f, 20f, 357f), (-6f, -50f, 0f), (-3f, -90f, 0f) })
            {
                var path = new TowPath(x, z, heading, -6f, -57f);
                path.At(0f, out float atX, out float atZ, out float before);
                TestRunner.Assert(Math.Abs(atX - x) + Math.Abs(atZ - z) < 0.01f, "it starts where the aircraft stands");
                for (float s = 0.1f; s < path.Length; s += 0.1f)
                {
                    path.At(s, out float nextX, out float nextZ, out float turned);
                    TestRunner.Assert(Math.Sqrt((nextX - atX) * (nextX - atX) + (nextZ - atZ) * (nextZ - atZ)) < 0.11, "even steps from " + z + " at " + s);
                    TestRunner.Assert(Math.Abs(Math.IEEERemainder(turned - before, 360.0)) < 2.0, "no jerk from " + z + " at " + s + ": " + before + " to " + turned);
                    (atX, atZ, before) = (nextX, nextZ, turned);
                }
                path.At(path.Length, out atX, out atZ, out before);
                TestRunner.Assert(Math.Abs(atX + 6f) + Math.Abs(atZ + 57f) + Math.Abs(before) < 0.01f, "it ends on the spot, nose to the bow");
            }
            var lift = new TowPath(6.5f, 42f, 0f, -6f, -57f);
            for (float s = 0f; s < lift.Length; s += 1f)
            {
                lift.At(s, out float x, out float z, out _);
                TestRunner.Assert(z > -3.2f || x + 5.8f < 7.2f, "the starboard wing clears the house, x " + x + " at z " + z);
            }
        });

        TestRunner.Run("The forecast board knows its skies and every page fits", () =>
        {
            foreach (var (wish, sky) in ClauseNineTexts.Forecast)
                TestRunner.Assert(Enumerable.Range(0, SkyLibrary.Count).Any(i => SkyLibrary.Get(i).Name == sky), wish + ": " + sky);
            foreach (var text in ClauseNineTexts.Reading)
                foreach (string page in text.Value.Pages)
                    TestRunner.Assert(page.Contains('\n') && page.Length < 420 && page.All(c => c == '\n' || (c >= ' ' && c < 127)), text.Key + ": " + page);
        });

        TestRunner.EndSuite();
    }
}
