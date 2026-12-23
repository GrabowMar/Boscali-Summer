using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FuzzballTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Fuzzball arcade rules");

        TestRunner.Run("sides are six planes each, or as many as the bigger human side", () =>
        {
            TestRunner.Assert(FuzzballRules.Target(0, 0) == 6 && FuzzballRules.Target(1, 0) == 6, "six a side");
            TestRunner.Assert(FuzzballRules.Target(3, 8) == 8, "eight humans on one side lift both");
        });

        TestRunner.Run("a bot is safe to take only high, level, unthreatened and clear of enemies; the closest to the fight wins", () =>
        {
            TestRunner.Assert(FuzzballRules.TakeoverCost(1500f, 0f, false, 5000f) == 5000f, "a fine bot costs its distance");
            TestRunner.Assert(FuzzballRules.TakeoverCost(200f, 0f, false, 5000f) < 0f, "too low");
            TestRunner.Assert(FuzzballRules.TakeoverCost(1500f, -0.6f, false, 5000f) < 0f, "diving");
            TestRunner.Assert(FuzzballRules.TakeoverCost(1500f, 0f, true, 5000f) < 0f, "missile inbound");
            TestRunner.Assert(FuzzballRules.TakeoverCost(1500f, 0f, false, 1500f) < 0f, "enemy on top of it");
        });

        TestRunner.Run("the next plane comes two seconds after the last one is lost, and not while flying", () =>
        {
            var watch = new PlaneWatch();
            TestRunner.Assert(!watch.Step(10f, false, false, false), "flying");
            TestRunner.Assert(!watch.Step(11f, true, false, false), "just lost");
            TestRunner.Assert(!watch.Step(12.9f, true, false, false), "still within two seconds");
            TestRunner.Assert(watch.Step(13f, true, false, false), "two seconds gone");
            watch.Reset();
            TestRunner.Assert(!watch.Step(14f, true, false, false), "the clock starts over");
        });

        TestRunner.Run("parked for 8 s or outside the arena for 10 s also counts, coming back resets", () =>
        {
            var watch = new PlaneWatch();
            TestRunner.Assert(!watch.Step(0f, false, true, false) && !watch.Step(7.9f, false, true, false), "not long enough");
            TestRunner.Assert(watch.Step(8f, false, true, false), "parked 8 s");
            watch.Reset();
            TestRunner.Assert(!watch.Step(0f, false, false, true) && !watch.Step(9f, false, false, true), "outside 9 s");
            TestRunner.Assert(!watch.Step(9.5f, false, false, false) && !watch.Step(11f, false, false, true), "back inside starts over");
            TestRunner.Assert(watch.Step(21f, false, false, true), "outside 10 s");
        });
    }
}
