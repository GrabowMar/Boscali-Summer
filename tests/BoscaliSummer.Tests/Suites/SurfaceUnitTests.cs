using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class SurfaceUnitTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Vehicles and ships: buying, orders that end, deep water (UnitDeliveryRules, PlayerOrderRules, DeepWaterRules)");

        TestRunner.Run("A unit is sold only at the buyer's own airfield, for money they have", () =>
        {
            UnitOrderProblem Ask(bool offered = true, bool allowed = true, bool own = true, bool needs = true, bool depot = true, float price = 5f, float funds = 5f) =>
                UnitDeliveryRules.Check(offered, allowed, own, needs, depot, price, funds);
            TestRunner.AssertEqual(UnitOrderProblem.None, Ask(), "exactly enough money");
            TestRunner.AssertEqual(UnitOrderProblem.NoFunds, Ask(funds: 4.9f), "too little money");
            TestRunner.AssertEqual(UnitOrderProblem.NoFunds, Ask(funds: float.NaN), "broken account");
            TestRunner.AssertEqual(UnitOrderProblem.NotHere, Ask(own: false), "another side's airfield");
            TestRunner.AssertEqual(UnitOrderProblem.NotHere, Ask(offered: false), "not for sale");
            TestRunner.AssertEqual(UnitOrderProblem.NotHere, Ask(price: 0f), "nothing is free");
            TestRunner.AssertEqual(UnitOrderProblem.NotHere, Ask(price: -3f, funds: 0f), "a negative price would pay the buyer");
            TestRunner.AssertEqual(UnitOrderProblem.NotHere, Ask(price: float.NaN), "broken price");
            TestRunner.AssertEqual(UnitOrderProblem.SwitchedOff, Ask(allowed: false), "host setting");
            TestRunner.AssertEqual(UnitOrderProblem.NoDepot, Ask(depot: false), "vehicles need a depot");
            TestRunner.AssertEqual(UnitOrderProblem.None, Ask(needs: false, depot: false), "ships do not");
        });

        TestRunner.Run("Only a vehicle that fits the gate comes from the depot; bigger ships need more water", () =>
        {
            TestRunner.Assert(UnitDeliveryRules.FromDepot(8f), "tank");
            TestRunner.Assert(!UnitDeliveryRules.FromDepot(42f), "land cruiser");
            TestRunner.AssertEqual(8f, UnitDeliveryRules.ShipDepth(30f), "boat");
            TestRunner.AssertEqual(20f, UnitDeliveryRules.ShipDepth(330f), "carrier");
            TestRunner.Assert(UnitDeliveryRules.ShipRoom(330f) > UnitDeliveryRules.ShipRoom(30f), "carrier turns wider");
        });

        TestRunner.Run("A vehicle sent somewhere rejoins the war after a rest there, later when it got stuck", () =>
        {
            float still = 0f;
            for (int i = 0; i < 59; i++) still = PlayerOrderRules.Standing(still, 0.2f, 2f);
            TestRunner.Assert(!PlayerOrderRules.Rejoins(still, 10f), "just short of two minutes");
            still = PlayerOrderRules.Standing(still, -0.2f, 2f);
            TestRunner.Assert(PlayerOrderRules.Rejoins(still, 10f), "two minutes at its place");
            TestRunner.Assert(!PlayerOrderRules.Rejoins(still, 900f), "stopped on the way: not yet");
            TestRunner.Assert(PlayerOrderRules.Rejoins(240f, 900f), "stuck on the way");
            TestRunner.AssertEqual(0f, PlayerOrderRules.Standing(still, -4f, 2f), "reversing is moving");
        });

        TestRunner.Run("The look for deep water reaches past the braking distance", () =>
        {
            foreach (float v in new[] { 0f, 5f, 15f, 30f })
            {
                float ahead = DeepWaterRules.LookAhead(v, 4f);
                TestRunner.Assert(ahead > 4f + v + v * v / 10f, "time to stop at " + v);
                TestRunner.AssertNear(ahead, DeepWaterRules.LookAhead(-v, 4f), 0.001f, "the same in reverse");
                TestRunner.AssertNear(ahead, DeepWaterRules.SampleAt(DeepWaterRules.Samples - 1, ahead), 0.001f, "the last look is the farthest");
            }
            TestRunner.Assert(DeepWaterRules.WarnDepth < 2f, "warns before the game floods it at two metres");
        });
    }
}
