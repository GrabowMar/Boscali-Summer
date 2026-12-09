using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvSection : AvPart
{
    private const float Line = 22f, BadgeSize = 20f, TitleOffset = 26f;
    private readonly AvFrame iconBadge;
    private readonly TMP_Text icon, title, caption;
    private readonly Image rule, cap;
    private bool twoLines;
    private bool placed;
    private AvSlot lastSlot;
    private float titleH = Line, captionH = Line, captionW;

    public AvSection(RectTransform parent, AvIcon glyph, string titleText, string captionText = null)
    {
        Rect = AvLay.Child(parent, "Section " + titleText);
        iconBadge = AvFrame.Add(Rect, "IconBadge", AvChamfer.Diagonal(3f));
        icon = AvIcons.Make(Rect, glyph, AvGridTokens.IconHead, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
        title.characterSpacing = 2f;
        AvText.Fit(title, false);
        caption = AvText.Make(Rect, "Caption", AvTextRole.Micro, captionText ?? "", TextAlignmentOptions.MidlineRight);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        cap = AvLay.Solid(Rect, "Cap", Color.clear);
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
        float inner = Mathf.Max(1f, width - TitleOffset), titleW = AvText.Width(title);
        captionW = AvText.Width(caption);
        title.enableWordWrapping = titleW > inner || title.text.Contains('\n');
        titleH = title.enableWordWrapping ? Mathf.Max(Line, AvText.Height(title, inner) + 4f) : Line;
        twoLines = caption.text.Length > 0 && (titleH > Line || caption.text.Contains('\n') || TitleOffset + titleW + 16f + captionW > width);
        caption.enableWordWrapping = twoLines;
        captionH = twoLines ? Mathf.Max(Line, AvText.Height(caption, inner) + 4f) : Line;
        return titleH + (twoLines ? captionH : 0f) + 2f;
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        lastSlot = slot; placed = true;
        AvLay.Place(iconBadge.rectTransform, 0f, 1f, BadgeSize, BadgeSize);
        AvLay.Place(icon.rectTransform, 2f, 3f, 16f, 16f);
        float titleW = slot.W - TitleOffset - (!twoLines && caption.text.Length > 0 ? captionW + 16f : 0f);
        AvLay.Place(title.rectTransform, TitleOffset, 0f, Mathf.Max(0f, titleW), titleH);
        title.alignment = titleH > Line ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        caption.enableWordWrapping = twoLines;
        AvLay.Place(caption.rectTransform, twoLines ? TitleOffset : slot.W - captionW - 4f, twoLines ? titleH : 0f,
            twoLines ? Mathf.Max(0f, slot.W - TitleOffset) : captionW, twoLines ? captionH : Line);
        caption.alignment = twoLines ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineRight;
        AvLay.Place(rule.rectTransform, 0f, slot.H - 1f, slot.W, 1f);
        AvLay.Place(cap.rectTransform, 0f, slot.H - 2f, BadgeSize, 2f);
    }

    public override void Restyle()
    {
        Color titleColor = AvStyleHost.FuiInk("section-title", AvTheme.RailInfo);
        Color iconColor = AvStyleHost.FuiInk("section-icon", AvTheme.RailInfo);
        title.color = titleColor;
        icon.color = iconColor;
        iconBadge.Paint(iconColor.WithAlpha(0.12f), iconColor.WithAlpha(0.45f));
        caption.color = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
        rule.color = AvStyleHost.FuiBorder("section", AvTheme.Hairline);
        cap.color = iconColor;
    }
}
