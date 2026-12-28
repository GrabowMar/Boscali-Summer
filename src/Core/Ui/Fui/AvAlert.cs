using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws the amber or red warning box with icon, title and wrapped text on a panel page, such as Comms module off on the
/// radio panel; it takes no space while hidden.
/// </summary>
public sealed class AvAlert : AvPart
{
    private const float PadX = 12f, PadY = 10f, IconSize = 18f, TextX = 38f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text icon, title, body;
    private AvState state = AvState.Caution;

    public AvAlert(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Alert");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.AlertTriangle, IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.TopLeft, true);
        body = AvText.Make(Rect, "Body", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        Rect.gameObject.SetActive(false);
    }

    public void Show(AvIcon glyph, string t, string b, AvState st)
    {
        state = st == AvState.Danger ? AvState.Danger : AvState.Caution;
        AvIcons.Set(icon, glyph == AvIcon.None ? AvIcon.AlertTriangle : glyph, IconSize);

        AvBind.Text(title, t);
        AvBind.Text(body, b);
        AvBind.Active(Rect, true);
        Changed();
        Restyle();
    }

    public void Hide() => SetShown(false);

    private static float TextWidth(float width) => Mathf.Max(40f, width - TextX - PadX);

    public override float Measure(float width)
    {
        if (!Rect.gameObject.activeSelf) return 0f;
        float tw = TextWidth(width);
        float textH = AvText.Height(title, tw) + (body.text.Length > 0 ? 3f + AvText.Height(body, tw) : 0f);
        return Mathf.Max(40f, PadY + textH + PadY);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float tw = TextWidth(s.W);
        float th = AvText.Height(title, tw);
        AvLay.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
        AvLay.Place(icon.rectTransform, PadX, PadY + 1f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, TextX, PadY, tw, th);
        if (body.text.Length > 0)
            AvLay.Place(body.rectTransform, TextX, PadY + th + 3f, tw, AvText.Height(body, tw));
    }

    public override void Restyle()
    {
        AvStyle a = AvStyleHost.FuiStyle(state == AvState.Danger ? "alert danger" : "alert");
        Color c = AvStyleHost.Resolve(a.Rail, state == AvState.Danger ? AvTheme.Alert : AvTheme.Warning);
        frame.Stroke = 1f;
        frame.SetBracket(5f, c.WithAlpha(0.65f));
        frame.SetTopSpecular(c.WithAlpha(0.12f));
        frame.Paint(AvStyleHost.Resolve(a.Background, c.WithAlpha(0.08f)), AvStyleHost.Resolve(a.Border, c.WithAlpha(0.45f)));
        rail.color = c;
        icon.color = c;
        title.color = c;
        body.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
    }
}
