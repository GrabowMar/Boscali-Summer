using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Placing and painting helpers for the frames around the big map: rules, panels, the smoked glass and surface fills of its
/// bars and cards, and two-digit numbers.
/// </summary>
internal static class MfdChromeLay
{
    public static void Place(RectTransform target, Rect area) =>
        AvBind.Place(target, area.x, -area.y, area.width, area.height);

    public static Image Rule(RectTransform parent, string name, Rect area, Color color)
    {
        Image img = AvLay.Solid(parent, name, color);
        Place(img.rectTransform, area);
        return img;
    }

    public static AvFrame Panel(RectTransform parent, string name, Rect area, Color fill, Color stroke, AvChamfer chamfer, float strokeWidth = 1f)
    {
        AvFrame frame = AvFrame.Add(parent, name, chamfer);
        Place(frame.rectTransform, area);
        frame.Fill = true;
        frame.FillColor = fill;
        frame.Stroke = strokeWidth;
        frame.StrokeColor = stroke;
        return frame;
    }

    public static AvFrame SmokedGlass(RectTransform parent, string name, float radius = MfdLayout.CardRadius)
    {
        AvFrame frame = AvFrame.Add(parent, name, default);
        frame.Radius = radius;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        frame.Shadow = 0f;
        frame.raycastTarget = false;
        PaintSmoked(frame);
        return frame;
    }

    public static void PaintSmoked(AvFrame frame, bool solid = false)
    {
        if (frame == null) return;
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color fill = Color.Lerp(sunken, ground, 0.28f).WithAlpha(solid ? 1f : .97f);
        Color rim = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        frame.Paint(fill, rim);
    }

    public static void PaintTacticalBar(AvFrame frame, bool accentTop = true)
    {
        if (frame == null) return;
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        frame.Shadow = 0f;
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color fill = Color.Lerp(sunken, ground, 0.35f).WithAlpha(0.94f);
        Color rim = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        frame.Paint(fill, rim);
        frame.SetTopSpecular(accentTop ? select.WithAlpha(0.55f) : rim);
    }

    public static void PaintSurface(AvFrame frame)
    {
        if (frame == null) return;
        Color fill = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        frame.Paint(fill, Color.clear);
    }

    public static string TwoDigits(int value)
    {
        string s = AvNum.Fixed(value, 0);
        return s.Length < 2 ? "0" + s : s;
    }
}
