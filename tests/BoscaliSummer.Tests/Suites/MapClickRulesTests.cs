using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MapClickRulesTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Map Click & Right-Click Context Menu Rules");

        TestRunner.Run("OrderProgress: a sent vehicle's line goes on arrival and turns yellow when it does not get on", () =>
        {
            var way = new OrderProgress();
            TestRunner.AssertEqual(OrderRoute.EnRoute, way.Step(500f, 500f, 3000f, 500f, 100f), "just sent");
            for (int s = 1; s < 20; s++)
                TestRunner.AssertEqual(OrderRoute.EnRoute, way.Step(500f + s % 2 * 20f, 500f, 3000f, 500f, 100f + s), "a short stop is no fault");
            TestRunner.AssertEqual(OrderRoute.Stuck, way.Step(520f, 500f, 3000f, 500f, 120f), "backs off and tries again on one spot");
            TestRunner.AssertEqual(OrderRoute.EnRoute, way.Step(531f, 500f, 3000f, 500f, 121f), "got past it");
            TestRunner.AssertEqual(OrderRoute.Stuck, way.Step(531f, 500f, 3000f, 500f, 160f), "stands well short");
            TestRunner.AssertEqual(OrderRoute.EnRoute, way.Step(531f, 500f, 900f, 900f, 161f), "a new order starts afresh");
            TestRunner.AssertEqual(OrderRoute.Arrived, way.Step(870f, 860f, 900f, 900f, 400f), "parked at the mark");
        });

        TestRunner.Run("MapClickRules.NativeCommandApplies: empty ground vs unit contact & Shift queue", () =>
        {
            TestRunner.Assert(!MapClickRules.NativeCommandApplies(isEditor: true, hasFriendlyCommandableSelection: true, shiftHeld: false, overContact: false),
                "Editor never triggers native command");
            TestRunner.Assert(!MapClickRules.NativeCommandApplies(isEditor: false, hasFriendlyCommandableSelection: false, shiftHeld: false, overContact: false),
                "No friendly commandable selection -> Card");

            TestRunner.Assert(MapClickRules.NativeCommandApplies(isEditor: false, hasFriendlyCommandableSelection: true, shiftHeld: false, overContact: false),
                "Friendly commandable selected over empty ground -> Native waypoint");
            TestRunner.Assert(!MapClickRules.NativeCommandApplies(isEditor: false, hasFriendlyCommandableSelection: true, shiftHeld: false, overContact: true),
                "Friendly commandable selected over ANY unit contact -> Card (context menu)");
            TestRunner.Assert(MapClickRules.NativeCommandApplies(isEditor: false, hasFriendlyCommandableSelection: true, shiftHeld: true, overContact: true),
                "Shift+RMB over contact keeps Native waypoint queueing");
            TestRunner.Assert(MapClickRules.NativeCommandApplies(isEditor: false, hasFriendlyCommandableSelection: true, shiftHeld: true, overContact: false),
                "Shift+RMB over empty ground keeps Native waypoint queueing");
        });

        TestRunner.Run("MapClickRules.RightClick: priority order Tool > StrOrder > Wing > Native > Card", () =>
        {
            TestRunner.AssertEqual(MapRightClick.Tool, MapClickRules.RightClick(true, true, true, true), "Tool highest priority");
            TestRunner.AssertEqual(MapRightClick.StrOrder, MapClickRules.RightClick(false, true, true, true), "StrOrder over Wing/Native");
            TestRunner.AssertEqual(MapRightClick.Wing, MapClickRules.RightClick(false, false, true, true), "Wing over Native");
            TestRunner.AssertEqual(MapRightClick.Native, MapClickRules.RightClick(false, false, false, true), "Native when empty ground selected");
            TestRunner.AssertEqual(MapRightClick.Card, MapClickRules.RightClick(false, false, false, false), "Card when hovering unit or unselected");
        });

        TestRunner.Run("MapClickRules.PreferSelectedPick: wins stacked near-ties without stealing separated icons", () =>
        {
            const float slack = 3f;
            TestRunner.Assert(MapClickRules.PreferSelectedPick(1.2f, true, 0.5f, false, slack),
                "Selected unit within slack beats co-located unselected neighbor");
            TestRunner.Assert(!MapClickRules.PreferSelectedPick(17f, true, 0f, false, slack),
                "Selected unit 17px away does NOT steal direct click on separated alternate");
            TestRunner.Assert(!MapClickRules.PreferSelectedPick(0.5f, false, 1.2f, true, slack),
                "Unselected neighbor within slack does NOT displace selected unit");
            TestRunner.Assert(MapClickRules.PreferSelectedPick(0f, false, 17f, true, slack),
                "Direct click on separated unselected icon still wins over distant selected unit");
            TestRunner.Assert(MapClickRules.PreferSelectedPick(4f, false, 5f, false, slack),
                "Closer unselected unit beats farther unselected unit");
            TestRunner.Assert(!MapClickRules.PreferSelectedPick(6f, false, 5f, false, slack),
                "Farther unselected unit loses to closer unselected unit");
            TestRunner.Assert(MapClickRules.PreferSelectedPick(4f, true, 5f, true, slack),
                "Closer selected unit beats farther selected unit");
        });

        TestRunner.EndSuite();
    }
}
