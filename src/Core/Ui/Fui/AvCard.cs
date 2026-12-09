using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvCard : AvPart
{
    private const float Inset = 12f, TitleH = 26f;
    private readonly AvFrame frame;
    private readonly TMP_Text title;
    private readonly RectTransform body;
    private readonly string classes;
    private Color? highlightBorder, highlightLeftBar;
    private RawImage carbonTex;

    public AvCard(RectTransform parent, AvTicker ticker, float width, string titleText = null, bool brackets = true, string variant = null)
    {
        Rect = AvLay.Child(parent, "Card " + titleText);
        classes = "card" + (variant != null ? " " + variant : "");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        frame.Recessed = classes == "card inert";
        AvLay.Fill(frame.rectTransform);
        if (!string.IsNullOrEmpty(titleText)) title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
        if (title != null) AvText.Fit(title, false);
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

    public void SetTitleRole(AvTextRole role)
    {
        if (title == null) return;
        AvType.Apply(title, role);
        AvText.Fit(title, false);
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
        if (highlightLeftBar.HasValue || highlightBorder.HasValue)
            frame.SetBracket(5f, (highlightLeftBar ?? highlightBorder.Value).WithAlpha(0.32f));
        else
            frame.SetBracket(0f, Color.clear);
        bool isInert = classes == "card inert";
        frame.Recessed = isInert;
        frame.SetTopSpecular(isInert ? Color.clear : Color.white.WithAlpha(0.055f));
        frame.Paint(fill, edge);
        if (highlightLeftBar.HasValue) frame.SetLeftBar(3f, highlightLeftBar.Value);
        else frame.SetLeftBar(0f, Color.clear);
        bool isHighlight = highlightLeftBar.HasValue || string.Equals(classes, "card highlight", StringComparison.OrdinalIgnoreCase);
        if (isHighlight || carbonTex != null)
        {
            Color accent = highlightLeftBar ?? highlightBorder ?? AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color carbonTint = isHighlight ? Color.Lerp(Color.white, accent, 0.25f).WithAlpha(0.07f) : Color.clear;
            carbonTex = AvTextures.AttachBacking(Rect, "TexHeaderCarbon", AvTextures.HeaderCarbon, carbonTint, 40f, new Vector2(1.2f, 1f));
            if (carbonTex != null) carbonTex.rectTransform.SetAsFirstSibling();
            frame.rectTransform.SetAsFirstSibling();
        }
        if (title != null) title.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
    }
}
