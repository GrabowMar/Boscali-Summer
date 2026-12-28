using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws several equal tiles side by side in one row, each with caption, large value, unit and optional gauge, such as T/W,
/// radar and stores in the hangar.
/// </summary>
public sealed class AvStatRow : AvPart
{
    private const float PadX = 12f, PadY = 8f;

    private sealed class StatCell
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public Image Rail;
        public TMP_Text Key, Value, Unit;
        public AvGaugeGraphic Gauge;
        public AvState State = AvState.Ready;
    }

    private readonly StatCell[] cells;
    private AvSlot lastSlot;
    private bool placed;
    public float CellHeight = 56f;

    public AvStatRow(RectTransform parent, params string[] keys)
    {
        Rect = AvLay.Child(parent, "StatRow");
        int n = keys != null ? keys.Length : 0;
        cells = new StatCell[n];
        for (int i = 0; i < n; i++)
        {
            var c = new StatCell { Rect = AvLay.Child(Rect, "Stat " + (keys[i] ?? "")) };
            c.Frame = AvFrame.Add(c.Rect, "Frame", default);
            c.Frame.Radius = 0f; c.Frame.Stroke = 0f; c.Frame.Bracket = 0f;
            AvLay.Fill(c.Frame.rectTransform);
            c.Rail = AvLay.Solid(c.Rect, "Rail", Color.clear);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Label, keys[i] ?? "");
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.Display, "");
            c.Unit = AvText.Make(c.Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(c.Key, false);
            AvText.Fit(c.Value, false);
            AvText.Fit(c.Unit, false);

            var go = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(c.Rect, false);
            c.Gauge = go.AddComponent<AvGaugeGraphic>();
            c.Gauge.Shape = AvGaugeShape.Bar;
            c.Gauge.raycastTarget = false;
            c.Gauge.gameObject.SetActive(false);

            cells[i] = c;
        }
        Restyle();
    }

    public static AvStatRow AddTo(AvFlow flow, params string[] keys) =>
        flow.Add(new AvStatRow(flow.Content, keys));

    public void Set(int index, string value, string unit = null, AvState state = AvState.Ready, float fill01 = -1f)
    {
        if (index < 0 || index >= cells.Length) return;
        StatCell c = cells[index];
        bool hadUnit = c.Unit.text.Length > 0;
        bool hadGauge = c.Gauge.gameObject.activeSelf;
        bool changed = AvText.Set(c.Value, value);
        changed |= AvText.Set(c.Unit, unit);
        bool showGauge = fill01 >= 0f && !float.IsNaN(fill01);
        AvBind.Active(c.Gauge, showGauge);
        if (showGauge) c.Gauge.Value = fill01;
        if ((changed || hadUnit != (c.Unit.text.Length > 0) || hadGauge != showGauge) && placed) PlaceCell(index, lastSlot);
        if (c.State != state)
        {
            c.State = state;
            RestyleCell(c);
        }
    }

    public void SetKey(int index, string key)
    {
        if (index < 0 || index >= cells.Length) return;
        AvText.Set(cells[index].Key, key);
    }


    public override float Measure(float width) => cells.Length == 0 ? 0f : CellHeight;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        placed = true;
        if (cells.Length == 0) return;
        for (int i = 0; i < cells.Length; i++) PlaceCell(i, s);
    }

    private void PlaceCell(int i, AvSlot s)
    {
        float w = AvFlowMath.ColumnWidth(s.W, cells.Length, 8f);
        StatCell c = cells[i];
        AvLay.Place(c.Rect, i * (w + 8f), 0f, w, s.H);
        AvLay.Place(c.Rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        float innerW = Mathf.Max(0f, w - 2f * PadX);
        bool hasUnit = c.Unit.text.Length > 0;
        bool hasGauge = c.Gauge.gameObject.activeSelf;
        if (hasGauge)
        {
            AvLay.Place(c.Key.rectTransform, PadX, PadY, innerW, 14f);
            float unitW = hasUnit ? Mathf.Min(innerW * 0.45f, AvText.Width(c.Unit) + 4f) : 0f;
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, innerW - unitW - (hasUnit ? 6f : 0f)), 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineRight;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX + innerW - unitW, PadY + 21f, unitW, 16f);
            AvLay.Place((RectTransform)c.Gauge.transform, PadX, s.H - 10f, innerW, 4f);
        }
        else if (!hasUnit)
        {
            AvLay.Place(c.Key.rectTransform, PadX, 7f, innerW, 15f);
            AvLay.Place(c.Value.rectTransform, PadX, 22f, innerW, 26f);
            c.Unit.gameObject.SetActive(false);
        }
        else
        {
            AvLay.Place(c.Key.rectTransform, PadX, PadY, innerW, 14f);
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, innerW, 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineLeft;
            c.Unit.gameObject.SetActive(true);
            AvLay.Place(c.Unit.rectTransform, PadX, s.H - 22f, innerW, 16f);
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < cells.Length; i++) RestyleCell(cells[i]);
    }

    private static void RestyleCell(StatCell c)
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
        if (edge.a <= 0.01f) edge = AvInk.Hairline.WithAlpha(0.45f);
        c.Frame.Stroke = 1f;
        c.Frame.Shade = 0.03f;
        c.Frame.Recessed = true;
        c.Frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.04f));
        c.Frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
        Color stateInk = AvInk.State(c.State);
        c.Rail.color = c.State == AvState.Caution || c.State == AvState.Danger || c.State == AvState.Ready
            ? stateInk
            : Color.clear;
        c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        c.Value.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        c.Unit.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        c.Gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        c.Gauge.FillColor = c.Gauge.FillEnd = AvStyleHost.FuiFill("metric-fill", c.State, AvTheme.Accent);
        c.Gauge.SetVerticesDirty();
    }
}
