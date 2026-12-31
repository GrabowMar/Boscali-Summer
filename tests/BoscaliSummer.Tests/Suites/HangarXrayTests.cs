using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HangarXrayTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Hangar X-ray (HangarHit, HangarShapes, HangarPlaces)");

        TestRunner.Run("A round does what the game says it does", () =>
        {
            TestRunner.AssertNear(8f, HangarHit.Damage(20f, 0f, 4f, 2f, 1f), 1e-4f, "what gets through, over the tolerance");
            TestRunner.AssertNear(3f, HangarHit.Damage(2f, 6f, 4f, 2f, 2f), 1e-4f, "stopped by the armour, the blast still counts");
            TestRunner.AssertNear(0f, HangarHit.Damage(2f, 0f, 4f, 0f, 0f), 1e-4f, "no tolerance given, no division by nothing");
            TestRunner.AssertEqual(13, HangarHit.Rounds(8f, 100f), "a part of a round is a whole one");
            TestRunner.AssertEqual(0, HangarHit.Rounds(0f, 100f), "never");
            TestRunner.AssertEqual(9999, HangarHit.Rounds(1e-9f, 100f), "no overflow");
        });

        TestRunner.Run("A round goes on until it is too slow", () =>
        {
            TestRunner.AssertNear(12f, HangarHit.Behind(20f, 4f, 20f), 1e-4f, "twice the armour is lost");
            TestRunner.AssertNear(0f, HangarHit.Behind(12f, 4f, 20f), 1e-4f, "under a third of its speed");
            TestRunner.AssertNear(0f, HangarHit.Behind(3f, 4f, 20f), 1e-4f, "stopped");
        });

        TestRunner.Run("Colours go from weak to strong", () =>
        {
            int before = 0;
            for (int rounds = 1; rounds <= 300; rounds++)
            {
                int step = HangarHit.Step(rounds);
                TestRunner.Assert(step >= before && step <= 4, rounds + " rounds gave step " + step);
                before = step;
            }
            TestRunner.AssertEqual(4, HangarHit.Step(0), "no number is enough");
        });

        TestRunner.Run("Shapes stay inside sensible sizes", () =>
        {
            TestRunner.AssertNear(.9f, HangarShapes.JetWidth(98000f), 1e-3f, "a fighter engine");
            TestRunner.AssertNear(.3f, HangarShapes.JetWidth(-1f), 1e-3f, "no thrust yet");
            TestRunner.Assert(HangarShapes.TankScale(1000f, 10f) > HangarShapes.TankScale(300f, 10f), "more fuel, larger tank");
            TestRunner.AssertNear(.85f, HangarShapes.TankScale(1e6f, 1f), 1e-3f, "never out of the skin");
            TestRunner.AssertNear(.6f, HangarShapes.TankScale(100f, 0f), 1e-3f, "a part without a box");
        });

        TestRunner.Run("Part names say a place", () =>
        {
            TestRunner.AssertEqual(HangarPlace.Wing, HangarPlaces.Of("wing1_L"), "wing");
            TestRunner.AssertEqual(HangarPlace.WingTip, HangarPlaces.Of("wingtip_R"), "wing tip before wing");
            TestRunner.AssertEqual(HangarPlace.Tailplane, HangarPlaces.Of("Ruddervator"), "not a rudder");
            TestRunner.AssertEqual(HangarPlace.RearBody, HangarPlaces.Of("fuselage_R"), "R is rear here");
            TestRunner.AssertEqual(HangarPlace.Cockpit, HangarPlaces.Of("cockpit_F"), "cockpit");
            TestRunner.AssertEqual(HangarPlace.Engine, HangarPlaces.Of("Fuselage_Engine"), "engine bay");
            TestRunner.AssertEqual(HangarPlace.Body, HangarPlaces.Of(null), "unknown");
        });
    }
}
