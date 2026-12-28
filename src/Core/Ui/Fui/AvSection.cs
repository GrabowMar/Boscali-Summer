using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a section heading with icon, title, caption and rule on a panel page, and can become a fold bar with a chevron
/// that reports when the player opens or closes the section.
/// </summary>
public sealed class AvSection : AvPart
{
    private const float TopPad = 6f, Line = 22f, ChevronW = 14f;
    private readonly TMP_Text icon, title, caption;
    private readonly Image rule, ruleAccent;
    private AvFrame hitBack;
    private TMP_Text chevron;
    private Action<bool> onToggle;
    private bool collapsible, collapsed, hover;
    private bool twoLines;
    private bool placed;
    private AvSlot lastSlot;
    private float titleH = Line, captionH = Line, captionW;

    public AvSection(RectTransform parent, AvIcon glyph, string titleText, string captionText = null)
    {
        Rect = AvLay.Child(parent, "Section " + titleText);
        icon = AvIcons.Make(Rect, glyph, 16f, Color.white);
        icon.raycastTarget = false;
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText);
        title.raycastTarget = false;
        AvText.Fit(title, false);
        caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall, captionText ?? "", TextAlignmentOptions.MidlineRight);
        caption.raycastTarget = false;
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        rule.raycastTarget = false;
        rule.enabled = false;
        ruleAccent = AvLay.Solid(Rect, "RuleAccent", Color.clear);
        ruleAccent.raycastTarget = false;
        ruleAccent.enabled = false;
        Restyle();
    }

    public bool Collapsed => collapsed;

    public void SetCollapsible(bool startCollapsed, Action<bool> toggle)
    {
        collapsible = true;
        collapsed = startCollapsed;
        onToggle = toggle;
        if (hitBack == null)
        {
            hitBack = AvLay.Framed(Rect, "ToggleHit", default, Color.clear, Color.clear, 0f);
            hitBack.Radius = 0f;
            hitBack.rectTransform.SetAsFirstSibling();
            chevron = AvIcons.Make(Rect, AvIcon.ChevronDown, ChevronW, Color.white);
            chevron.raycastTarget = false;
            AvHit hit = AvHit.On(hitBack);
            hit.Cue = AvUiCue.Navigate;
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left) return;
                SetCollapsed(!collapsed);
            };
        }
        UpdateChevron();
        Restyle();
        if (placed) { Measure(lastSlot.W); Place(lastSlot); }
    }

    public void SetCollapsed(bool next)
    {
        if (!collapsible || collapsed == next) return;
        collapsed = next;
        UpdateChevron();
        Restyle();
        onToggle?.Invoke(collapsed);
    }

    private void UpdateChevron()
    {
        if (chevron == null) return;
        AvIcons.Set(chevron, collapsed ? AvIcon.ChevronRight : AvIcon.ChevronDown, ChevronW);
        AvTip.Set(Rect, AvStyleHost.SectionToggleTip(collapsed));
    }

    public void SetCaption(string c)
    {
        if (!AvText.Set(caption, c)) return;
        if (placed) { Measure(lastSlot.W); Place(lastSlot); }
        Changed();
    }

    public override float Measure(float width)
    {
        float padX = collapsible ? 6f : 0f;
        float rightReserve = collapsible ? ChevronW + 10f + padX : 0f;
        float inner = Mathf.Max(1f, width - 26f - padX - rightReserve), titleW = AvText.Width(title);
        captionW = AvText.Width(caption);
        title.textWrappingMode = titleW > inner || title.text.Contains('\n') ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        titleH = title.textWrappingMode == TextWrappingModes.Normal ? Mathf.Max(Line, AvText.Height(title, inner) + 4f) : Line;
        twoLines = caption.text.Length > 0 && (titleH > Line || caption.text.Contains('\n') || 26f + padX + titleW + 16f + captionW + rightReserve > width);
        caption.textWrappingMode = twoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        captionH = twoLines ? Mathf.Max(Line, AvText.Height(caption, Mathf.Max(1f, width - 26f - padX)) + 4f) : Line;
        return TopPad + titleH + (twoLines ? captionH : 0f) + (collapsible ? 4f : 0f);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        lastSlot = slot; placed = true;
        float padX = collapsible ? 6f : 0f;
        float rowY = collapsible ? TopPad + 2f : TopPad;
        float rightEdge = collapsible ? slot.W - ChevronW - 10f - padX : slot.W - 2f;
        if (hitBack != null) AvLay.Place(hitBack.rectTransform, 0f, TopPad - 2f, slot.W, slot.H - TopPad + 2f);
        if (chevron != null) AvLay.Place(chevron.rectTransform, slot.W - ChevronW - padX - 2f, rowY + (Line - ChevronW) * 0.5f, ChevronW, ChevronW);
        AvLay.Place(icon.rectTransform, 1f + padX, rowY + 3f, 16f, 16f);
        float titleX = 24f + padX;
        float titleW = rightEdge - titleX - (!twoLines && caption.text.Length > 0 ? captionW + 14f : 0f);
        AvLay.Place(title.rectTransform, titleX, rowY, Mathf.Max(0f, titleW), titleH);
        title.alignment = titleH > Line ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        caption.textWrappingMode = twoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        AvLay.Place(caption.rectTransform, twoLines ? titleX : rightEdge - captionW, twoLines ? rowY + titleH : rowY,
            twoLines ? Mathf.Max(0f, slot.W - titleX - padX) : captionW, twoLines ? captionH : Line);
        caption.alignment = twoLines ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineRight;

        if (collapsible)
        {
            rule.enabled = collapsed && !hover;
            ruleAccent.enabled = false;
            AvLay.Place(rule.rectTransform, padX, slot.H - 1f, Mathf.Max(0f, slot.W - 2f * padX), 1f);
        }
        else
        {
            float ruleStart = titleX + AvText.Width(title) + 10f;
            float ruleEnd = caption.text.Length > 0 ? rightEdge - captionW - 10f : rightEdge;
            float gap = ruleEnd - ruleStart;
            bool showRule = !twoLines && titleH <= Line && gap >= 28f;
            rule.enabled = showRule;
            ruleAccent.enabled = showRule;
            if (showRule)
            {
                float accentW = Mathf.Min(18f, gap * 0.25f);
                AvLay.Place(ruleAccent.rectTransform, ruleStart, rowY + Line * 0.5f, accentW, 1f);
                AvLay.Place(rule.rectTransform, ruleStart + accentW, rowY + Line * 0.5f, gap - accentW, 1f);
            }
        }
    }

    public override void Restyle()
    {
        AvBind.Color(title, hover && collapsible ? AvInk.Select : AvStyleHost.FuiInk("section-title", AvTheme.TextPrimary));
        AvBind.Color(icon, hover && collapsible ? AvInk.Select : AvStyleHost.FuiInk("section-icon", AvTheme.Dim));
        AvBind.Color(caption, AvStyleHost.FuiInk("section-caption", AvTheme.Dim));
        AvBind.Color(rule, AvInk.Hairline.WithAlpha(collapsible ? .38f : .48f));
        AvBind.Color(ruleAccent, AvInk.Select.WithAlpha(.65f));
        if (hitBack != null)
        {
            Color fill = hover ? AvInk.Surface.WithAlpha(.75f)
                : !collapsed ? AvInk.Surface.WithAlpha(.55f)
                : Color.clear;
            hitBack.Stroke = 0f;
            hitBack.SetLeftBar(!collapsed ? 2f : 0f, AvInk.Select);
            hitBack.Paint(fill, Color.clear);
            rule.enabled = collapsed && !hover;
        }
        if (chevron != null) AvBind.Color(chevron, hover || !collapsed ? AvInk.Select : AvInk.Dim);
    }
}
