using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MapClickRulesTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Map Click & Right-Click Context Menu Rules");

        TestRunner.Run("OrderRouteRules: a sent vehicle's line goes on arrival and turns amber when it stops short", () =>
        {
            TestRunner.AssertEqual(OrderRoute.EnRoute, OrderRouteRules.State(300f, 400f, 0f), "driving");
            TestRunner.AssertEqual(OrderRoute.EnRoute, OrderRouteRules.State(300f, 400f, 5f), "a short stop is no fault");
            TestRunner.AssertEqual(OrderRoute.Stuck, OrderRouteRules.State(300f, 400f, 9f), "stood well short");
            TestRunner.AssertEqual(OrderRoute.Arrived, OrderRouteRules.State(30f, -40f, 60f), "parked at the mark");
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
