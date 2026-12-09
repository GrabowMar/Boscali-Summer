using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvSection : AvPart
{
    private const float TopPad = 6f, Line = 22f;
    private readonly TMP_Text icon, title, caption;
    private readonly Image leftTick, rule, ruleCap;
    private bool twoLines;
    private bool placed;
    private AvSlot lastSlot;
    private float titleH = Line, captionH = Line, captionW;

    public AvSection(RectTransform parent, AvIcon glyph, string titleText, string captionText = null)
    {
        Rect = AvLay.Child(parent, "Section " + titleText);
        leftTick = AvLay.Solid(Rect, "Tick", Color.clear);
        icon = AvIcons.Make(Rect, glyph, 14f, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
        AvText.Fit(title, false);
        caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall, captionText ?? "", TextAlignmentOptions.MidlineRight);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        ruleCap = AvLay.Solid(Rect, "RuleCap", Color.clear);
        rule.enabled = false;
        ruleCap.enabled = false;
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
        title.enableWordWrapping = titleW > inner || title.text.Contains('\n');
        titleH = title.enableWordWrapping ? Mathf.Max(Line, AvText.Height(title, inner) + 4f) : Line;
        twoLines = caption.text.Length > 0 && (titleH > Line || caption.text.Contains('\n') || 26f + titleW + 16f + captionW > width);
        caption.enableWordWrapping = twoLines;
        captionH = twoLines ? Mathf.Max(Line, AvText.Height(caption, inner) + 4f) : Line;
        return TopPad + titleH + (twoLines ? captionH : 0f);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        lastSlot = slot; placed = true;
        AvLay.Place(leftTick.rectTransform, 0f, TopPad + 5f, 2f, 12f);
        AvLay.Place(icon.rectTransform, 5f, TopPad + 4f, 14f, 14f);
        float titleW = slot.W - 24f - (!twoLines && caption.text.Length > 0 ? captionW + 14f : 0f);
        AvLay.Place(title.rectTransform, 24f, TopPad, Mathf.Max(0f, titleW), titleH);
        title.alignment = titleH > Line ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        caption.enableWordWrapping = twoLines;
        AvLay.Place(caption.rectTransform, twoLines ? 24f : slot.W - captionW - 2f, twoLines ? TopPad + titleH : TopPad,
            twoLines ? Mathf.Max(0f, slot.W - 24f) : captionW, twoLines ? captionH : Line);
        caption.alignment = twoLines ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineRight;

        float ruleStart = 24f + AvText.Width(title) + 10f;
        float ruleEnd = caption.text.Length > 0 ? slot.W - captionW - 12f : slot.W - 2f;
        float gap = ruleEnd - ruleStart;
        bool showRule = !twoLines && titleH <= Line && gap >= 28f;
        rule.enabled = showRule;
        ruleCap.enabled = showRule;
        if (showRule)
        {
            AvLay.Place(rule.rectTransform, ruleStart, TopPad + Line * 0.5f, gap, 1f);
            AvLay.Place(ruleCap.rectTransform, ruleEnd - 1f, TopPad + Line * 0.5f - 1.5f, 1f, 4f);
        }
    }

    public override void Restyle()
    {
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        title.color = AvStyleHost.FuiInk("section-title", AvTheme.TextPrimary);
        leftTick.color = select;
        icon.color = select.WithAlpha(0.85f);
        caption.color = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
        rule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.5f);
        ruleCap.color = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.75f);
    }
}
