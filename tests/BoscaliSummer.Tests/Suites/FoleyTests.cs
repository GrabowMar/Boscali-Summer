using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FoleyTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Aircraft foley: machinery, wheels, brakes, doors");

        TestRunner.Run("A parked or stopped aircraft is silent on its wheels, and brakes sing only near a stop", () =>
        {
            TestRunner.AssertEqual(0f, FoleyDomain.Rumble(0f), "parked rumble");
            TestRunner.AssertEqual(1f, FoleyDomain.Rumble(60f), "take-off rumble");
            TestRunner.AssertEqual(0f, FoleyDomain.Squeal(0f, 1f), "held on the brakes");
            TestRunner.AssertEqual(0f, FoleyDomain.Squeal(60f, 1f), "landing roll");
            TestRunner.AssertEqual(0f, FoleyDomain.Squeal(3f, 0f), "rolling free");
            TestRunner.Assert(FoleyDomain.Squeal(3f, 1f) > .9f, "coming to a stop");
        });

        TestRunner.Run("The hydraulics answer a quick stick at once and fall silent when it rests", () =>
        {
            float level = FoleyDomain.Servo(0f, 6f, .02f);
            TestRunner.AssertEqual(1f, level, "quick stick");
            for (int i = 0; i < 25; i++) level = FoleyDomain.Servo(level, 0f, .02f);
            TestRunner.AssertEqual(0f, level, "half a second later");
        });

        TestRunner.Run("Slab joints follow the distance at a walk and never run together", () =>
        {
            TestRunner.AssertEqual(6, Joints(5f, 10f), "50 m at 5 m/s");
            TestRunner.Assert(Joints(35f, 10f) <= 25, "fast taxi");
            TestRunner.AssertEqual(0, Joints(70f, 10f), "take-off run");
        });

        TestRunner.Run("A door is heard once as it leaves either end", () =>
        {
            DoorCue door = default;
            int[] heard = { door.Step(0f), door.Step(.5f), door.Step(1f), door.Step(1f), door.Step(.5f), door.Step(0f) };
            TestRunner.AssertEqual("0,1,0,0,-1,0", string.Join(",", heard), "one opening, one closing");
        });
    }

    private static int Joints(float mps, float seconds)
    {
        SlabJoints slabs = default;
        int heard = 0;
        for (float t = 0f; t < seconds; t += .02f)
            if (slabs.Step(mps, .02f)) heard++;
        return heard;
    }
}
