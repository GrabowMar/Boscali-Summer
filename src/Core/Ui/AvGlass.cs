using UnityEngine;

namespace BoscaliSummer.Core.Ui;

// Command-table glass (2026-12-07), shared by the map cards and the theater's war pills: smoked glass with a faint light
// rim and a soft shadow that lifts it off the map.
public static class AvGlass
{
    public static AvFrame Glaze(AvFrame frame, float radius)
    {
        frame.Radius = radius;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        frame.Shadow = 14f;
        frame.ShadowColor = new Color(0f, 0f, 0f, .38f);
        frame.raycastTarget = false;
        Paint(frame);
        return frame;
    }

    // solid: a dropdown sits over live text and other cards, so it goes near opaque whatever the theme's ground.
    public static void Paint(AvFrame frame, bool solid = false)
    {
        if (frame == null) return;
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        frame.Paint(ground.WithAlpha(solid ? .96f : Mathf.Min(ground.a, .86f)), AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).WithAlpha(.08f));
    }
}
