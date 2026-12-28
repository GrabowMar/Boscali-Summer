using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a section heading with a caption and a row of small icon buttons at the right that can be hidden one by one, used
/// for the station and music lists of the radio panel.
/// </summary>
public sealed class AvKeyHeader : AvPart
{
    private const float ButtonW = 32f, ButtonGap = 4f;
    private readonly TMP_Text icon, title, caption;
    private readonly Image rule, cap;
    private readonly AvControl[] buttons;
    private float placedW = -1f, placedH;

    public AvControl this[int index] => buttons[index];

    public void SetButtonShown(int index, bool shown)
    {
        GameObject key = buttons[index].gameObject;
        if (key.activeSelf == shown) return;
        key.SetActive(shown);
        Arrange();
        Changed();
    }

    public AvKeyHeader(RectTransform parent, AvIcon glyph, string titleText, params AvControl.Spec[] specs)
    {
        Rect = AvLay.Child(parent, "Header " + titleText);
        icon = AvIcons.Make(Rect, glyph, 16f, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText, TextAlignmentOptions.MidlineLeft, true);
        caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(caption, false);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        cap = AvLay.Solid(Rect, "Cap", Color.clear);
        buttons = new AvControl[specs.Length];
        for (int i = 0; i < specs.Length; i++) buttons[i] = AvControl.Make(Rect, specs[i]);
        Restyle();
    }

    public void SetTitle(string text)
    {
        if (title.text == (text ?? string.Empty)) return;
        title.text = text ?? string.Empty;
        Arrange();
        Changed();
    }

    public void SetCaption(string text)
    {
        if (caption.text == (text ?? string.Empty)) return;
        caption.text = text ?? string.Empty;
        Arrange();
        Changed();
    }

    private float ButtonSpace()
    {
        int count = 0;
        foreach (AvControl key in buttons) if (key.gameObject.activeSelf) count++;
        return count == 0 ? 0f : count * (ButtonW + ButtonGap) - ButtonGap;
    }

    private float TitleWidth(float width)
    {
        float strip = ButtonSpace();
        float left = width - strip;
        float captionW = Mathf.Min(AvText.Width(caption) + 2f, Mathf.Max(0f, left - 90f));
        return Mathf.Max(30f, left - (strip == 0f ? 0f : 8f) - captionW - 30f);
    }

    private bool TitleRow(float width) => AvText.Width(title) > TitleWidth(width);
    private float TitleHeight(float width) => Mathf.Max(22f, AvText.Height(title, width - 24f));

    public override float Measure(float width) => TitleRow(width) ? TitleHeight(width) + 28f : 28f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        placedW = s.W;
        placedH = s.H;
        Arrange();
    }

    private void Arrange()
    {
        if (placedW < 0f) return;
        float w = placedW;
        float strip = ButtonSpace();
        float left = w - strip;
        bool titleRow = TitleRow(w);
        float keyY = titleRow ? TitleHeight(w) : 0f;
        float keyX = left;
        foreach (AvControl button in buttons)
        {
            if (!button.gameObject.activeSelf) continue;
            AvLay.Place(button.Rect, keyX, keyY + 1f, ButtonW, 25f);
            keyX += ButtonW + ButtonGap;
        }
        float captionW = Mathf.Min(AvText.Width(caption) + 2f, Mathf.Max(0f, left - 90f));
        float captionX = left - (strip == 0f ? 0f : 8f) - captionW;
        AvLay.Place(icon.rectTransform, 1f, 5f, 16f, 16f);
        AvLay.Place(title.rectTransform, 24f, 0f, titleRow ? w - 24f : TitleWidth(w), titleRow ? keyY : 26f);
        AvLay.Place(caption.rectTransform, captionX, keyY, captionW, 26f);
        AvLay.Place(rule.rectTransform, 0f, placedH - 1f, w, 1f);
        AvLay.Place(cap.rectTransform, 0f, placedH - 2f, 28f, 2f);
    }

    public override void Restyle()
    {
        title.color = AvStyleHost.FuiInk("section-title", AvTheme.TextPrimary);
        icon.color = AvStyleHost.FuiInk("section-icon", AvTheme.Dim);
        caption.color = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
        rule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        cap.color = AvStyleHost.FuiColor("select", AvTheme.Accent);
        foreach (AvControl b in buttons) b.Restyle();
    }
}
