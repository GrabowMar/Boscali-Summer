using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvSection : AvPart
{
    private const float TopPad = 6f, Line = 22f;
    private readonly TMP_Text icon, title, caption;
    private readonly Image rule;
    private bool twoLines;
    private bool placed;
    private AvSlot lastSlot;
    private float titleH = Line, captionH = Line, captionW;

    public AvSection(RectTransform parent, AvIcon glyph, string titleText, string captionText = null)
    {
        Rect = AvLay.Child(parent, "Section " + titleText);
        icon = AvIcons.Make(Rect, glyph, 16f, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
        AvText.Fit(title, false);
        caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall, captionText ?? "", TextAlignmentOptions.MidlineRight);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        rule.enabled = false;
        Restyle();
    }

    public void SetCaption(string c)
    {
        if (!AvText.Set(caption, c)) return;
        if (placed) { Measure(lastSlot.W); Place(lastSlot); }
        Changed();
    }

    public override float Measure(float width)
    {
        float inner = Mathf.Max(1f, width - 26f), titleW = AvText.Width(title);
        captionW = AvText.Width(caption);
        title.textWrappingMode = titleW > inner || title.text.Contains('\n') ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        titleH = title.textWrappingMode == TextWrappingModes.Normal ? Mathf.Max(Line, AvText.Height(title, inner) + 4f) : Line;
        twoLines = caption.text.Length > 0 && (titleH > Line || caption.text.Contains('\n') || 26f + titleW + 16f + captionW > width);
        caption.textWrappingMode = twoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        captionH = twoLines ? Mathf.Max(Line, AvText.Height(caption, inner) + 4f) : Line;
        return TopPad + titleH + (twoLines ? captionH : 0f);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        lastSlot = slot; placed = true;
        AvLay.Place(icon.rectTransform, 1f, TopPad + 3f, 16f, 16f);
        float titleW = slot.W - 24f - (!twoLines && caption.text.Length > 0 ? captionW + 14f : 0f);
        AvLay.Place(title.rectTransform, 24f, TopPad, Mathf.Max(0f, titleW), titleH);
        title.alignment = titleH > Line ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        caption.textWrappingMode = twoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        AvLay.Place(caption.rectTransform, twoLines ? 24f : slot.W - captionW - 2f, twoLines ? TopPad + titleH : TopPad,
            twoLines ? Mathf.Max(0f, slot.W - 24f) : captionW, twoLines ? captionH : Line);
        caption.alignment = twoLines ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineRight;

        float ruleStart = 24f + AvText.Width(title) + 10f;
        float ruleEnd = caption.text.Length > 0 ? slot.W - captionW - 12f : slot.W - 2f;
        float gap = ruleEnd - ruleStart;
        bool showRule = !twoLines && titleH <= Line && gap >= 28f;
        rule.enabled = showRule;
        if (showRule)
        {
            AvLay.Place(rule.rectTransform, ruleStart, TopPad + Line * 0.5f, gap, 1f);
        }
    }

    public override void Restyle()
    {
        title.color = AvStyleHost.FuiInk("section-title", AvTheme.TextPrimary);
        icon.color = AvStyleHost.FuiInk("section-icon", AvTheme.Dim);
        caption.color = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
        rule.color = AvInk.Hairline.WithAlpha(.42f);
    }
}
