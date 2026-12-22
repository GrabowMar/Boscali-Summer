using System;
using BoscaliSummer.Features.Cockpit.Domain.Scope;

namespace BoscaliSummer.Tests.Suites;

internal static class HudLayoutTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("HUD label layout");

        // The dial and page bounds are ThreatPage's own; 2 units cover whole-pixel snapping, inside the text's own 4 of padding.
        TestRunner.Run("An RWR tag never prints across the dial's rim", () =>
        {
            const float cx = 220f, cy = 164f, r = 130f;
            foreach (float w in new[] { 40f, 56f, 80f })
                for (int bearing = 0; bearing < 360; bearing += 5)
                {
                    var keep = new KeepOut();
                    keep.PlaceRadar(cx, cy, r, bearing, w, 36f, ReadOnlySpan<float>.Empty, 2f, 436f, 30f, 296f, out float x, out float y);
                    float nx = Math.Clamp(cx, x, x + w) - cx, ny = Math.Clamp(cy, y, y + 36f) - cy;
                    TestRunner.Assert(Math.Sqrt(nx * nx + ny * ny) >= r - 2f, $"bearing {bearing}, width {w}: tag at {x},{y}");
                }
        });
    }
}
