using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvCard : AvPart
{
    private const float Inset = 10f, TitleH = 26f;
    private readonly AvFrame frame, headerBack;
    private readonly RectTransform headerRect, body;
    private readonly Image headerPip, headerRule;
    private readonly TMP_Text title;
    private readonly string classes;

    public AvCard(RectTransform parent, AvTicker ticker, float width, string titleText = null, bool brackets = true, string variant = null)
    {
        Rect = AvLay.Child(parent, "Card " + titleText);
        classes = "card" + (variant != null ? " " + variant : "");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f));
        AvLay.Fill(frame.rectTransform);
        frame.Bracket = brackets ? 6f : 0f;
        if (!string.IsNullOrEmpty(titleText))
        {
            headerRect = AvLay.Child(Rect, "Header");
            headerBack = AvFrame.Add(headerRect, "HeaderBack", new AvChamfer { TR = 6f });
            headerBack.Stroke = 0f;
            headerPip = AvLay.Solid(headerRect, "HeaderPip", Color.clear);
            headerRule = AvLay.Solid(headerRect, "HeaderRule", Color.clear);
            title = AvText.Make(headerRect, "Title", AvTextRole.Head, titleText);
            AvText.Fit(title, false);
        }
        body = AvLay.Child(Rect, "Body");

        Flow = new AvFlow(body, ticker, width, 0f);
        Flow.Host = this;
        Restyle();
    }

    public AvFlow Flow { get; }

    public override float Measure(float width)
    {
        Flow.EnsureLayout(width);
        return (headerRect != null ? TitleH : 0f) + Flow.ContentHeight;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float top = headerRect != null ? TitleH : 0f;
        if (headerRect != null)
        {
            AvLay.Place(headerRect, 0f, 0f, s.W, TitleH);
            AvLay.Place(headerBack.rectTransform, 1f, 1f, Mathf.Max(0f, s.W - 2f), Mathf.Max(0f, TitleH - 2f));
            AvLay.Place(headerPip.rectTransform, 1f, 4f, 2f, Mathf.Max(0f, TitleH - 8f));
            AvLay.Place(headerRule.rectTransform, 1f, TitleH - 1f, Mathf.Max(0f, s.W - 2f), 1f);
            AvLay.Place(title.rectTransform, Inset, 0f, Mathf.Max(0f, s.W - 2f * Inset), TitleH - 1f);
        }
        AvLay.Place(body, 0f, top, s.W, Mathf.Max(0f, s.H - top));
    }

    public override void Restyle()
    {
        frame.PaintCard(classes, AvTheme.Surface, AvTheme.Hairline);
        frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
        frame.SetVerticesDirty();
        if (headerRect != null)
        {
            AvStyle hs = AvStyleHost.FuiStyle("card-header");
            headerBack.Paint(AvStyleHost.Resolve(hs.Background, AvTheme.SurfaceRaised), Color.clear);
            headerRule.color = AvStyleHost.Resolve(hs.Border, AvTheme.Hairline);
            headerPip.color = AvStyleHost.FuiBorder("id-plate", AvInk.Select);
            title.color = AvStyleHost.Resolve(hs.Color, AvStyleHost.FuiInk("title", AvTheme.TextPrimary));
        }
    }
}
