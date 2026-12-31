using System;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TargetScopeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Targets scope");

        TestRunner.Run("TargetScope.Range: the chosen range wins, else the first step that holds every contact", () =>
        {
            TestRunner.AssertEqual(25f, TargetScope.Range(25f, 80f), "chosen");
            TestRunner.AssertEqual(5f, TargetScope.Range(0f, 0f), "no contacts");
            TestRunner.AssertEqual(50f, TargetScope.Range(0f, 25.1f), "next step");
            TestRunner.AssertEqual(612f, TargetScope.Range(0f, 612f), "past the last step");
            TestRunner.AssertEqual(50f, TargetScope.Range(0f, 24f, 50f), "just inside the smaller step keeps the larger");
            TestRunner.AssertEqual(25f, TargetScope.Range(0f, 20f, 50f), "well inside steps down");
            TestRunner.AssertEqual(50f, TargetScope.Range(0f, 26f, 25f), "steps up at once");
        });

        TestRunner.Run("TargetScope.Place: turns with the aircraft, never leaves the scope", () =>
        {
            void At(float x, float y, (float X, float Y) p, string why) =>
                TestRunner.Assert(Math.Abs(p.X - x) < .01f && Math.Abs(p.Y - y) < .01f, $"{why}: {p}");
            At(0f, 100f, TargetScope.Place(90f, 90f, 10f, 20f, 200f, 20f), "dead ahead at half range");
            At(100f, 0f, TargetScope.Place(10f, 280f, 10f, 20f, 200f, 20f), "right of the nose across north");
            At(0f, -10f, TargetScope.Place(180f, 0f, 1f, 20f, 200f, 20f), "close behind at its true distance");
            At(0f, -20f, TargetScope.Place(180f, 0f, 10f, 20f, 200f, 20f), "far behind stops at the lower edge");
            At(-20f, -20f, TargetScope.Place(225f, 0f, 10f, 20f, 200f, 20f), "and keeps its bearing there");
            At(0f, 200f, TargetScope.Place(0f, 0f, 90f, 20f, 200f, 20f), "past the range stays on the rim");
        });

        TestRunner.Run("TargetScope.Covers: only marks close both ways cover each other", () =>
        {
            TestRunner.Assert(TargetScope.Covers(0f, 0f, 23f, -23f, 24f), "close both ways");
            TestRunner.Assert(!TargetScope.Covers(0f, 0f, 24f, 0f, 24f), "side by side");
            TestRunner.Assert(!TargetScope.Covers(0f, 0f, 0f, -24f, 24f), "one above the other");
        });
    }
}
