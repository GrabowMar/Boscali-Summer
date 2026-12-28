using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws one tile with a caption, a large number, its unit and an optional bar gauge, such as faction funds or drones
/// airborne; the number turns amber or red with its state.
/// </summary>
public sealed class AvMetric : AvPart
{
    private const float PadX = 9f;
    private readonly AvFrame frame;
    private readonly TMP_Text key, value, unit;
    private readonly AvGaugeGraphic gauge;
    private AvState state = AvState.Ready;
    private string shownValue, shownUnit;
    private AvSlot lastSlot;
    private bool placed, showGauge = true;

    public AvMetric(RectTransform parent, string keyText, AvGaugeShape shape = AvGaugeShape.Bar)
    {
        Rect = AvLay.Child(parent, "Metric " + keyText);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        key = AvText.Make(Rect, "Key", AvTextRole.Micro, keyText);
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
        if (!showGauge && !hasUnit)
        {
            AvLay.Place(key.rectTransform, PadX, 8f, w, 15f);
            AvLay.Place(value.rectTransform, PadX, 23f, w, 28f);
            unit.enabled = false;
            return;
        }
        float unitW = hasUnit ? Mathf.Min(w, AvText.Width(unit) + 2f) : 0f;
        // Put short annotations beside the label so adjacent values always share a baseline.
        var line = AvFlowMath.PlaceMetric(w, AvText.Width(key), unitW, AvText.Width(value));
        bool onKey = hasUnit && line.UnitOnTop;
        bool onValue = hasUnit && !onKey && line.UnitByValue;
        bool stacked = hasUnit && !onKey && !onValue;
        AvLay.Place(key.rectTransform, PadX, 5f, onKey ? w - unitW - 5f : w, 16f);
        AvLay.Place(value.rectTransform, PadX, 20f, onValue ? w - unitW - 5f : w, stacked ? 21f : 30f);
        unit.enabled = hasUnit;
        if (hasUnit)
        {
            unit.alignment = stacked ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
            AvLay.Place(unit.rectTransform, stacked ? PadX : PadX + w - unitW, onKey ? 5f : stacked ? 40f : 28f,
                stacked ? w : unitW, 16f);
        }
        if (showGauge) AvLay.Place(gauge.rectTransform, PadX, s.H - 7f, w, 3f);
    }

    public void Set(string v, string u, float fill01, AvState st = AvState.Ready)
    {
        bool text = false;
        if (v != shownValue) { shownValue = v; AvText.Set(value, v); text = true; }
        if (u != shownUnit) { shownUnit = u; AvText.Set(unit, u); text = true; }
        bool wantGauge = !float.IsNaN(fill01) && fill01 >= 0f;
        if (wantGauge != showGauge)
        {
            showGauge = wantGauge;
            AvBind.Active(gauge, wantGauge);
            gauge.enabled = wantGauge;
            if (wantGauge && placed) AvLay.Place(gauge.rectTransform, PadX, lastSlot.H - 7f, Mathf.Max(1f, lastSlot.W - 2f * PadX), 3f);
        }
        if (wantGauge) gauge.Value = fill01;
        if (text && placed) Place(lastSlot);
        if (st != state) { state = st; Restyle(); }
    }

    public override void Restyle()
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
        if (edge.a <= 0.01f) edge = AvInk.Hairline.WithAlpha(0.40f);
        if (!Mathf.Approximately(frame.Stroke, 1f)) { frame.Stroke = 1f; frame.SetVerticesDirty(); }
        frame.Shade = 0.035f;
        frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.045f));
        frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
        AvBind.Color(key, AvStyleHost.FuiInk("metric-key", AvTheme.Disabled));
        AvBind.Color(value, state == AvState.Caution || state == AvState.Danger
            ? AvInk.State(state)
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary));
        AvBind.Color(unit, state == AvState.Caution || state == AvState.Danger
            ? AvStyleHost.FuiInk("chip", state, AvTheme.Warning)
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim));
        Color track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        Color fillEnd = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        gauge.Paint(track, Color.Lerp(fillEnd, AvInk.Surface, .20f), fillEnd);
    }
}
