using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvStatRow : AvPart
{
    private sealed class StatCell
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public Image Rail;
        public TMP_Text Key, Value, Unit;
        public AvGaugeGraphic Gauge;
        public AvHelpTip Tip;
        public AvState State = AvState.Ready;
    }

    private readonly StatCell[] cells;
    public float CellHeight = 40f;

    public AvStatRow(RectTransform parent, params string[] keys)
    {
        Rect = AvLay.Child(parent, "StatRow");
        int n = keys != null ? keys.Length : 0;
        cells = new StatCell[n];
        for (int i = 0; i < n; i++)
        {
            var c = new StatCell { Rect = AvLay.Child(Rect, "Stat " + (keys[i] ?? "")) };
            c.Frame = AvFrame.Add(c.Rect, "Frame", AvChamfer.Diagonal(4f));
            AvLay.Fill(c.Frame.rectTransform);
            c.Rail = AvLay.Solid(c.Rect, "Rail", Color.clear);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Micro, keys[i] ?? "");
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.DataStrong, "");
            c.Unit = AvText.Make(c.Rect, "Unit", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);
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

    public int Count => cells.Length;

    public void Set(int index, string value, string unit = null, AvState state = AvState.Ready, float fill01 = -1f)
    {
        if (index < 0 || index >= cells.Length) return;
        StatCell c = cells[index];
        AvText.Set(c.Value, value);
        AvText.Set(c.Unit, unit);
        bool showGauge = fill01 >= 0f && !float.IsNaN(fill01);
        AvBind.Active(c.Gauge, showGauge);
        if (showGauge) c.Gauge.Value = fill01;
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

    public void SetHelp(int index, string help)
    {
        if (index < 0 || index >= cells.Length) return;
        StatCell c = cells[index];
        c.Frame.raycastTarget = !string.IsNullOrEmpty(help);
        if (c.Tip == null) c.Tip = AvHelpTip.Attach(c.Frame.gameObject, help, c.Key);
        else c.Tip.Text = help;
    }

    public override float Measure(float width) => cells.Length == 0 ? 0f : CellHeight;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        if (cells.Length == 0) return;
        float w = AvFlowMath.ColumnWidth(s.W, cells.Length, AvGridTokens.Gap);
        for (int i = 0; i < cells.Length; i++)
        {
            StatCell c = cells[i];
            AvLay.Place(c.Rect, i * (w + AvGridTokens.Gap), 0f, w, s.H);
            AvLay.Place(c.Rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
            float innerW = Mathf.Max(0f, w - 14f);
            AvLay.Place(c.Key.rectTransform, 8f, 2f, innerW, 14f);
            bool hasUnit = c.Unit.text.Length > 0;
            float unitW = hasUnit ? Mathf.Min(innerW * 0.4f, AvText.Width(c.Unit) + 4f) : 0f;
            AvLay.Place(c.Value.rectTransform, 8f, 15f, Mathf.Max(0f, innerW - unitW - (hasUnit ? 4f : 0f)), 20f);
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, 8f + innerW - unitW, 18f, unitW, 16f);
            AvLay.Place((RectTransform)c.Gauge.transform, 8f, s.H - 4f, innerW, 2.5f);
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < cells.Length; i++) RestyleCell(cells[i]);
    }

    private static void RestyleCell(StatCell c)
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        c.Frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(m.Border, AvTheme.Hairline));
        Color stateInk = AvInk.State(c.State);
        c.Frame.TopAccentHeight = c.State == AvState.Inert ? 0f : 1.5f;
        c.Frame.TopAccentColor = c.State == AvState.Inert ? Color.clear : stateInk;
        c.Frame.SetVerticesDirty();
        c.Rail.color = c.State == AvState.Inert ? Color.clear : stateInk;
        c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Dim);
        c.Value.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        c.Unit.color = AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        c.Gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        c.Gauge.FillColor = c.Gauge.FillEnd = AvStyleHost.FuiFill("metric-fill", c.State, AvTheme.Accent);
        c.Gauge.SetVerticesDirty();
    }
}
