using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class QuickMapTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Quick map view");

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
            view.Clamp(100f, 100f, 0f, 0f);
            TestRunner.AssertNear(-100f, view.X, .01f, "never off the map");
            view.Drag(-90000f, -90000f);
            view.Clamp(80000f, 40000f, 10000f, 10000f); // an oblong map (Ignus)
            TestRunner.AssertNear(70000f, view.X, .01f, "the long side is not held to the short one");
            TestRunner.AssertNear(30000f, view.Z, .01f, "the short side");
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

        TestRunner.Run("the window stays on the map, centred where it fits, and zooming back keeps the point", () =>
        {
            var view = new QuickMapView();
            view.Open(.5f, northUp: true);
            view.Track(30000f, -20000f, 0f, 0f);
            view.Clamp(40000f, 40000f, 90000f, 30000f);
            TestRunner.AssertNear(0f, view.X, .01f, "the map fits across: centred");
            TestRunner.AssertNear(-10000f, view.Z, .01f, "up and down the window stops at the edge");
            view.Clamp(40000f, 40000f, 90000f, 50000f);
            TestRunner.AssertNear(0f, view.Z, .01f, "the whole map centred");
            view.ZoomAt(10000f, 0f, 1f);
            view.Track(30000f, -20000f, 0f, 0f);
            view.Clamp(40000f, 40000f, 25000f, 25000f);
            TestRunner.AssertNear(5000f, view.X, .01f, "the point under the pointer stays put");
            TestRunner.AssertNear(0f, view.Z, .01f, "the point under the pointer stays put");
            view.Recentre();
            view.Track(30000f, -20000f, 0f, 0f);
            view.Clamp(40000f, 40000f, 25000f, 25000f);
            TestRunner.AssertNear(15000f, view.X, .01f, "following stops at the edge, you still in view");
            view.Track(90000f, -20000f, 0f, 0f);
            view.Clamp(40000f, 40000f, 25000f, 25000f);
            TestRunner.AssertNear(67500f, view.X, .01f, "beyond the edge the window goes with you");
        });

        TestRunner.Run("button zoom stays on you, also after the whole map showed", () =>
        {
            var view = new QuickMapView();
            view.Open(1f, northUp: true);
            view.ZoomAt(-5000f, 0f, 2f);
            view.Track(10000f, 0f, 0f, 0f);
            view.Clamp(40000f, 40000f, 90000f, 90000f);
            view.ZoomMiddle(4f);
            view.Track(10000f, 0f, 0f, 0f);
            view.Clamp(40000f, 40000f, 10000f, 10000f);
            TestRunner.AssertNear(10000f, view.X, .01f, "on you");
        });

        TestRunner.Run("a bearing reads as three digits", () =>
            TestRunner.AssertEqual("090°", QuickMapMath.Bearing(100f, 0f), "east"));

        TestRunner.EndSuite();
    }
}
