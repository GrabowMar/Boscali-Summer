using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a strip of choices of which one is lit, with words or icons and an optional label, such as traffic density or
/// side; wraps into rows when the panel is narrow.
/// </summary>
public sealed class AvSegmented : AvPart
{
    private const float WellPad = 2f;
    private readonly AvFrame well;
    private readonly TMP_Text label;
    private readonly AvControl[] options;
    public AvControl[] Options => options;
    private readonly Func<int> get;

    public AvSegmented(RectTransform parent, string labelText, string[] choices, Func<int> getter, Action<int> set, AvIcon[] icons = null, float glyphSize = 14.5f)
    {
        Rect = AvLay.Child(parent, "Segmented " + labelText);
        get = getter;
        well = AvFrame.Add(Rect, "Well", default);
        well.Radius = 0f; well.Stroke = 1f; well.Bracket = 0f; well.Recessed = true;
        label = AvText.Make(Rect, "Label", AvTextRole.Label, labelText, TextAlignmentOptions.MidlineLeft, true);
        options = new AvControl[choices.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            AvIcon icon = icons != null && i < icons.Length ? icons[i] : AvIcon.None;
            options[i] = AvControl.Make(Rect, new AvControl.Spec(choices[i], () => { set?.Invoke(index); Refresh(); }, AvButtonStyle.Default, icon), "seg-option");
            options[i].SingleLine();
            options[i].SetRadius(0f);
            if (icon != AvIcon.None && string.IsNullOrEmpty(choices[i])) options[i].SetGlyphSize(glyphSize);
        }
        Refresh();
        Restyle();
    }

    public void Refresh() { int sel = get?.Invoke() ?? -1; for (int i = 0; i < options.Length; i++) options[i].Latched = i == sel; }

    public static AvSegmented Strip(RectTransform parent, string[] choices, Func<int> getter, Action<int> set) =>
        new AvSegmented(parent, "", choices, getter, set);

    public static AvSegmented IconStrip(RectTransform parent, AvIcon[] icons, Func<int> getter, Action<int> set, float glyphSize = 14.5f) =>
        new AvSegmented(parent, "", new string[icons.Length], getter, set, icons, glyphSize);

    private float GroupWidth(float width, out bool stacked)
    {
        stacked = false;
        if (label.text.Length == 0) return width;
        float widest = 30f;
        foreach (AvControl option in options) widest = Mathf.Max(widest, option.PreferredWidth);
        float required = Mathf.Ceil(options.Length * widest + Mathf.Max(0, options.Length - 1) * 2f + 2f * WellPad);
        float available = width - AvText.Width(label) - 8f;
        stacked = required > available;
        if (stacked) return width;

        // Reserve a complete line of choices before allocating any extra room to the label.
        float standard = Mathf.Min(width * .68f, options.Length * 90f + 2f * WellPad);
        return Mathf.Clamp(standard, required, available);
    }

    /// <param name="spare">Room each option gets on top of its own width when equal columns would wrap a row that fits; else below 0.</param>
    private int Columns(float groupWidth, out float spare)
    {
        float preferred = 30f, sum = 0f;
        foreach (AvControl option in options)
        {
            preferred = Mathf.Max(preferred, Mathf.Min(112f, option.PreferredWidth));
            sum += option.PreferredWidth;
        }
        spare = -1f;
        int columns = Mathf.Clamp(Mathf.FloorToInt((groupWidth - 2f * WellPad + 2f) / (preferred + 2f)), 1, Mathf.Max(1, options.Length));
        if (columns == options.Length) return columns;
        spare = (groupWidth - 2f * WellPad - (options.Length - 1) * 2f - sum) / options.Length;
        return spare >= 0f ? options.Length : columns;
    }

    private float ControlsHeight(float width)
    {
        int columns = Columns(width, out float spare), rows = Mathf.Max(1, (options.Length + columns - 1) / columns);
        float inner = Mathf.Max(1f, width - 2f * WellPad);
        float column = AvFlowMath.ColumnWidth(inner, columns, 2f), rowHeight = 28f;
        foreach (AvControl option in options)
            rowHeight = Mathf.Max(rowHeight, option.PreferredHeight(spare >= 0f ? option.PreferredWidth + spare : column));
        return rows * rowHeight + (rows - 1) * 2f + 2f * WellPad;
    }

    public override float Measure(float width)
    {
        float group = GroupWidth(width, out bool stacked), controls = ControlsHeight(group);
        if (stacked) return AvText.Height(label, width) + 4f + controls;
        return Mathf.Max(controls, label.text.Length == 0 ? 0f : AvText.Height(label, width - group - 8f) + 8f);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float gw = GroupWidth(s.W, out bool stacked), innerW = Mathf.Max(0f, gw - 2f * WellPad);
        int columns = Columns(gw, out float spare), rows = Mathf.Max(1, (options.Length + columns - 1) / columns);
        float ow = AvFlowMath.ColumnWidth(innerW, columns, 2f), height = ControlsHeight(gw);
        float labelH = stacked ? AvText.Height(label, s.W) : s.H, y = stacked ? labelH + 4f : (s.H - height) * 0.5f;
        AvBind.Active(label, label.text.Length > 0);
        AvLay.Place(label.rectTransform, 0f, 0f, stacked ? s.W : Mathf.Max(0f, s.W - gw - 8f), labelH);
        float gx = s.W - gw;
        AvLay.Place(well.rectTransform, gx, y, gw, height);
        float optH = (height - 2f * WellPad - (rows - 1) * 2f) / rows;
        float ox = gx + WellPad;
        for (int i = 0; i < options.Length; i++)
        {
            if (i % columns == 0) ox = gx + WellPad;
            float w = spare >= 0f ? options[i].PreferredWidth + spare : ow;
            AvLay.Place(options[i].Rect, ox, y + WellPad + (i / columns) * (optH + 2f), w, optH);
            ox += w + 2f;
        }
    }

    public override void Restyle()
    {
        well.Paint(AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), AvInk.Hairline.WithAlpha(.45f));
        AvBind.Color(label, AvStyleHost.FuiInk("row-name", AvTheme.Dim));
        foreach (AvControl o in options) o.Restyle();
    }
}
