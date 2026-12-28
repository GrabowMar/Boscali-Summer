using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a titled box on a cockpit panel page that holds its own column of widgets, with an optional coloured border or
/// left bar to highlight it.
/// </summary>
public sealed class AvCard : AvPart
{
    private const float Inset = 10f, TitleH = 26f;
    private readonly AvFrame frame;
    private readonly TMP_Text title;
    private readonly RectTransform body;
    private readonly string classes;
    private readonly bool useBrackets;
    private Color? highlightBorder, highlightLeftBar;

    public AvCard(RectTransform parent, AvTicker ticker, float width, string titleText = null, bool brackets = true, string variant = null)
    {
        Rect = AvLay.Child(parent, "Card " + titleText);
        classes = "card" + (variant != null ? " " + variant : "");
        useBrackets = brackets;
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        frame.Recessed = classes == "card inert";
        frame.Shade = frame.Recessed ? 0f : 0.055f;
        AvLay.Fill(frame.rectTransform);
        if (!string.IsNullOrEmpty(titleText))
        {
            title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
            title.raycastTarget = false;
            AvText.Fit(title, false);
        }
        body = AvLay.Child(Rect, "Body");

        Flow = new AvFlow(body, ticker, width, 0f);
        Flow.Host = this;
        Restyle();
    }

    public AvFlow Flow { get; }

    public void SetHighlight(Color? border, Color? leftBar = null)
    {
        if (highlightBorder == border && highlightLeftBar == leftBar) return;
        highlightBorder = border;
        highlightLeftBar = leftBar;
        Restyle();
    }

    public override float Measure(float width)
    {
        Flow.EnsureLayout(width);
        return (title != null ? TitleH : 0f) + Flow.ContentHeight;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float top = title != null ? TitleH : 0f;
        if (title != null) AvLay.Place(title.rectTransform, Inset, 6f, s.W - 2f * Inset, TitleH - 6f);
        AvLay.Place(body, 0f, top, s.W, s.H - top);
    }

    public override void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle(classes);
        Color fill = AvStyleHost.Resolve(c.Background, AvTheme.Surface);
        Color edge = highlightBorder ?? (c.Border.HasValue ? AvStyleHost.Resolve(c.Border, Color.clear) : Color.clear);
        frame.Stroke = edge.a > 0f ? 1f : 0f;
        frame.SetBracket(useBrackets ? 6f : 0f, useBrackets ? (highlightBorder ?? AvInk.Frame).WithAlpha(0.65f) : Color.clear);
        frame.SetTopSpecular(frame.Recessed ? Color.clear : AvInk.Ink.WithAlpha(0.05f));
        frame.Paint(fill, edge);
        if (highlightLeftBar.HasValue) frame.SetLeftBar(3f, highlightLeftBar.Value);
        else frame.SetLeftBar(0f, Color.clear);
        if (title != null) title.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
    }
}
