using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvMetric : AvPart
{
    private const float PadX = 9f;
    private readonly AvFrame frame;
    private readonly TMP_Text key, value, unit;
    private readonly AvGaugeGraphic gauge;
    private AvState state = AvState.Ready;
    private string shownValue, shownUnit;
    private AvSlot lastSlot;
    private bool placed;

    public AvMetric(RectTransform parent, string keyText, AvGaugeShape shape = AvGaugeShape.Bar)
    {
        Rect = AvLay.Child(parent, "Metric " + keyText);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        key = AvText.Make(Rect, "Key", AvTextRole.Label, keyText);
        value = AvText.Make(Rect, "Value", AvTextRole.Display);
        unit = AvText.Make(Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(key, false); AvText.Fit(value, false); AvText.Fit(unit, false);
        var go = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        gauge = go.AddComponent<AvGaugeGraphic>();
        gauge.Shape = shape; gauge.Segments = 12; gauge.SegmentGap = 1.5f; gauge.raycastTarget = false;
        Restyle();
    }

    public override float Measure(float width) => 58f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;

        float w = Mathf.Max(1f, s.W - 2f * PadX);
        bool hasUnit = !string.IsNullOrEmpty(shownUnit);
        float unitW = hasUnit ? Mathf.Min(w, AvText.Width(unit) + 2f) : 0f;
        bool inline = hasUnit && AvText.Width(value) + unitW + 7f <= w;
        AvLay.Place(key.rectTransform, PadX, 2f, w, 15f);
        AvLay.Place(value.rectTransform, PadX, 16f, inline ? Mathf.Max(1f, w - unitW - 5f) : w, inline || !hasUnit ? 29f : 20f);
        unit.enabled = hasUnit;
        if (hasUnit)
        {
            unit.alignment = inline ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
            AvLay.Place(unit.rectTransform, inline ? PadX + w - unitW : PadX, inline ? 19f : 35f, inline ? unitW : w, inline ? 23f : 15f);
        }
        AvLay.Place(gauge.rectTransform, PadX, s.H - 6f, w, 2.5f);
    }

    public void Set(string v, string u, float fill01, AvState st = AvState.Ready)
    {
        bool text = false;
        if (v != shownValue) { shownValue = v; value.text = v ?? ""; text = true; }
        if (u != shownUnit) { shownUnit = u; unit.text = u ?? ""; text = true; }
        if (text && placed) Place(lastSlot);
        gauge.Value = fill01;
        if (st != state) { state = st; Restyle(); }
    }

    public override void Restyle()
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
        frame.Stroke = edge.a > 0f ? 1f : 0f;
        frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
        key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        value.color = state == AvState.Caution || state == AvState.Danger
            ? AvInk.State(state)
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        unit.color = state == AvState.Caution || state == AvState.Danger
            ? AvStyleHost.FuiInk("chip", state, AvTheme.Warning)
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        gauge.FillColor = gauge.FillEnd = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        gauge.SetVerticesDirty();
    }
}
