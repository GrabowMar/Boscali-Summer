using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class QuickMapTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Quick map view and fields");

        TestRunner.Run("north-up follows the player, heading-up turns with him and looks ahead", () =>
        {
            var view = new QuickMapView();
            view.Open(1.15f, northUp: true);
            view.Track(1000f, 2000f, 90f, 500f);
            TestRunner.AssertNear(1000f, view.X, .01f, "north-up centres on the player");
            TestRunner.AssertNear(0f, view.Rotation, .01f, "north-up never turns");
            view.SetNorthUp(false);
            view.Track(1000f, 2000f, 90f, 500f);
            TestRunner.AssertNear(90f, view.Rotation, .01f, "heading-up turns the picture by the heading");
            TestRunner.AssertNear(1500f, view.X, .01f, "heading-up looks ahead to the east");
            TestRunner.AssertNear(2000f, view.Z, .01f, "no look-ahead to the north");
        });

        TestRunner.Run("a drag stays put until it is centred again", () =>
        {
            var view = new QuickMapView();
            view.Open(1f, northUp: true);
            view.Track(0f, 0f, 0f, 0f);
            view.Drag(300f, -200f);
            TestRunner.Assert(!view.Following, "dragging stops following");
            view.Track(5000f, 5000f, 0f, 0f);
            TestRunner.AssertNear(-300f, view.X, .01f, "the ground moved with the pointer");
            TestRunner.AssertNear(200f, view.Z, .01f, "and stays there");
            view.Clamp(100f);
            TestRunner.AssertNear(-100f, view.X, .01f, "never off the map");
            view.Recentre();
            view.Track(5000f, 5000f, 0f, 0f);
            TestRunner.AssertNear(5000f, view.X, .01f, "centring follows the player again");
        });

        TestRunner.Run("zooming keeps the ground under the pointer", () =>
        {
            var view = new QuickMapView();
            view.Open(1f, northUp: true);
            view.Track(0f, 0f, 0f, 0f);
            view.ZoomAt(4000f, 2000f, 2f);
            TestRunner.AssertNear(2f, view.Zoom, .001f, "zoomed");
            TestRunner.AssertNear(2000f, view.X, .01f, "half way to the pointer");
            TestRunner.AssertNear(1000f, view.Z, .01f, "half way to the pointer");
            view.ZoomAt(view.X, view.Z, 100f);
            TestRunner.AssertNear(QuickMapMath.MaxZoom, view.Zoom, .001f, "zoom is clamped");
            view.Track(10f, 20f, 0f, 0f);
            TestRunner.AssertNear(2010f, view.X, .01f, "while following, the shift is kept");
        });

        TestRunner.Run("fields: percentages, warnings, conditions, clock and bearing", () =>
        {
            TestRunner.AssertEqual("63%", QuickMapText.Percent(.634f), "rounded");
            TestRunner.AssertEqual("0%", QuickMapText.Percent(float.NaN), "bad input");
            TestRunner.AssertEqual(AvState.Danger, QuickMapText.FuelState(.1f), "bingo");
            TestRunner.AssertEqual(AvState.Caution, QuickMapText.FuelState(.2f), "low");
            TestRunner.AssertEqual(AvState.Ready, QuickMapText.HealthState(1f), "whole");
            TestRunner.AssertEqual(AvState.Danger, QuickMapText.HealthState(.3f), "badly hit");
            TestRunner.AssertEqual("", QuickMapText.Condition(false, false, false), "nothing wrong");
            TestRunner.AssertEqual("On fire · Fuel leak · Parts lost", QuickMapText.Condition(true, true, true), "all");
            TestRunner.AssertEqual("1:05", QuickMapText.Clock(65f), "minutes");
            TestRunner.AssertEqual("1:00:01", QuickMapText.Clock(3601f), "hours");
            TestRunner.AssertEqual("090°", QuickMapText.Bearing(100f, 0f), "three digits");
        });

        TestRunner.EndSuite();
    }
}
