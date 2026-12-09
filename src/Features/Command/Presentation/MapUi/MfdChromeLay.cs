using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdChromeLay
{
    public static void Place(RectTransform target, Rect area)
    {
        target.anchorMin = target.anchorMax = new Vector2(0f, 1f);
        target.pivot = new Vector2(0f, 1f);
        target.anchoredPosition = new Vector2(area.x, area.y);
        target.sizeDelta = new Vector2(area.width, area.height);
        target.localScale = Vector3.one;
    }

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

    public static AvFrame Glass(RectTransform parent, string name, float radius = MfdLayout.CardRadius) =>
        AvGlass.Glaze(AvFrame.Add(parent, name, default), radius);

    public static AvFrame Glaze(AvFrame frame, float radius = MfdLayout.CardRadius) => AvGlass.Glaze(frame, radius);

    public static void PaintGlass(AvFrame frame, bool solid = false) => AvGlass.Paint(frame, solid);

    // Smoked-glass overlay corner pill (#0B1016 eb + subtle light rim + drop shadow).
    public static AvFrame SmokedGlass(RectTransform parent, string name, float radius = MfdLayout.CardRadius)
    {
        AvFrame frame = AvFrame.Add(parent, name, default);
        frame.Radius = radius;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        frame.Shadow = 12f;
        frame.ShadowColor = new Color(0f, 0f, 0f, 0.45f);
        frame.raycastTarget = false;
        PaintSmoked(frame);
        return frame;
    }

    public static void PaintSmoked(AvFrame frame, bool solid = false)
    {
        if (frame == null) return;
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color fill = Color.Lerp(sunken, ground, 0.45f).WithAlpha(solid ? 0.96f : 0.92f);
        Color rim = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).WithAlpha(0.08f);
        frame.SetTopSpecular(Color.white.WithAlpha(0.11f));
        frame.Paint(fill, rim);
    }

    // s1 console surface (#0D131A + 1px #1E2934 rim, no shadow).
    public static void PaintSurface(AvFrame frame, float alpha = 0.96f)
    {
        if (frame == null) return;
        Color fill = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert).WithAlpha(alpha);
        Color rim = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        frame.Paint(fill, rim);
    }

    public static string TwoDigits(int value)
    {
        string s = AvNum.Fixed(value, 0);
        return s.Length < 2 ? "0" + s : s;
    }
}
