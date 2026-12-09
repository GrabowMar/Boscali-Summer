using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvMetric : AvPart
{
    private readonly AvFrame frame;
    private readonly TMP_Text key, value, unit, symbol;
    private readonly AvGaugeGraphic gauge;
    private AvState state = AvState.Ready;
    private string shownValue, shownUnit, unitIn;
    private AvState unitState;
    private AvSlot lastSlot;
    private readonly bool hasSymbol;
    private bool placed, tipOwned;

    public AvMetric(RectTransform parent, string keyText, AvGaugeShape shape = AvGaugeShape.Bar)
    {
        Rect = AvLay.Child(parent, "Metric " + keyText);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f)); AvLay.Fill(frame.rectTransform);
        key = AvText.Make(Rect, "Key", AvTextRole.Micro, keyText);
        value = AvText.Make(Rect, "Value", AvTextRole.Display);
        unit = AvText.Make(Rect, "Unit", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);
        symbol = AvIcons.Make(Rect, Symbol(keyText), 22f, Color.white);
        hasSymbol = Symbol(keyText) != AvIcon.Activity;
        AvText.Fit(key, false); AvText.Fit(value, false); AvText.Fit(unit, false);
        var go = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        gauge = go.AddComponent<AvGaugeGraphic>();
        gauge.Shape = shape; gauge.raycastTarget = false;
        Restyle();
    }

    public override float Measure(float width) => AvGridTokens.Metric;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;

        if (!unit.gameObject.activeSelf) unit.gameObject.SetActive(true);
        float avail = s.W - 12f, kw = AvText.Width(key) + 4f, uw = unit.text.Length == 0 ? 0f : AvText.Width(unit) + 4f, vw = AvText.Width(value) + 6f;
        MetricLine line = AvFlowMath.PlaceMetric(avail, kw, uw, vw);
        unit.gameObject.SetActive(line.UnitShown);
        if (line.UnitOnTop)
        {
            float keyW = Mathf.Max(0f, avail - uw - 6f);
            AvLay.Place(key.rectTransform, 6f, 1f, keyW, 15f);
            AvLay.Place(unit.rectTransform, 6f + keyW + 6f, 1f, uw, 15f);
            AvLay.Place(value.rectTransform, 6f, 14f, avail, 32f);
        }
        else if (line.UnitByValue)
        {
            AvLay.Place(key.rectTransform, 6f, 1f, avail, 15f);
            AvLay.Place(value.rectTransform, 6f, 14f, Mathf.Max(0f, avail - uw - 6f), 32f);
            AvLay.Place(unit.rectTransform, 6f + avail - uw, 27f, uw, 15f);
        }
        else
        {
            AvLay.Place(key.rectTransform, 6f, 1f, avail, 15f);
            AvLay.Place(value.rectTransform, 6f, 14f, avail, 32f);
        }
        AvLay.Place((RectTransform)gauge.transform, 6f, s.H - 4f, s.W - 12f, 3f);

        symbol.gameObject.SetActive(hasSymbol && !line.UnitByValue && vw + 32f < avail);
        AvLay.Place(symbol.rectTransform, s.W - 29f, 19f, 22f, 22f);
        SyncHelp(line.UnitShown);
    }

    private void SyncHelp(bool unitShown)
    {
        AvHelpTip tip = Rect.GetComponent<AvHelpTip>();
        if (unitShown || string.IsNullOrEmpty(shownUnit))
        {
            if (tipOwned && tip != null) tip.Text = null;
            tipOwned = false;
            if (tip == null || string.IsNullOrEmpty(tip.Text)) frame.raycastTarget = false;
            return;
        }
        if (tip != null && !tipOwned && !string.IsNullOrEmpty(tip.Text))
        {
            frame.raycastTarget = true;
            return;
        }
        frame.raycastTarget = true;
        AvHelpTip.Attach(Rect.gameObject, (key.text + " " + value.text + " " + (shownUnit ?? "")).Trim());
        tipOwned = true;
    }

    public void Set(string v, string u, float fill01, AvState st = AvState.Ready)
    {
        bool text = false;
        if (v != shownValue) { shownValue = v; value.text = v ?? ""; text = true; }
        if (u != unitIn || st != unitState || shownUnit == null)
        {
            unitIn = u; unitState = st;
            string uu = AvStates.Glyph(st) + (u ?? "");
            if (uu != shownUnit) { shownUnit = uu; unit.text = uu; text = true; }
        }
        if (text && placed) Place(lastSlot);
        gauge.Value = fill01;
        if (st != state) { state = st; Restyle(); }
    }

    public override void Restyle()
    {
        AvStyle m = AvStyleHost.FuiStyle("metric");
        frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(m.Border, AvTheme.Hairline));
        Color fillColor = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        frame.TopAccentHeight = state == AvState.Inert ? 0f : 2f;
        frame.TopAccentColor = state == AvState.Inert ? Color.clear : fillColor;
        frame.SetVerticesDirty();
        key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Dim);
        value.color = AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        unit.color = state == AvState.Caution || state == AvState.Danger
            ? AvStyleHost.FuiInk("chip", state, AvTheme.Warning)
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        symbol.color = unit.color.WithAlpha(0.65f);
        gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        gauge.FillColor = gauge.FillEnd = fillColor;
        gauge.SetVerticesDirty();
    }

    private static AvIcon Symbol(string label)
    {
        string k = (label ?? "").ToUpperInvariant();
        if (k.Contains("AIR") || k.Contains("SORTIE")) return AvIcon.Plane;
        if (k.Contains("FUND") || k.Contains("COST") || k.Contains("BUDGET")) return AvIcon.Coins;
        if (k.Contains("STAFF") || k.Contains("CREW") || k.Contains("PILOT")) return AvIcon.UsersGroup;
        if (k.Contains("RANK") || k.Contains("SCORE")) return AvIcon.Star;
        if (k.Contains("SECTOR") || k.Contains("FRONT")) return AvIcon.Map2;
        if (k.Contains("TIME") || k.Contains("COOL")) return AvIcon.Clock;
        if (k.Contains("LINK") || k.Contains("SIGNAL")) return AvIcon.Antenna;
        if (k.Contains("WIND")) return AvIcon.Wind;
        if (k.Contains("PICK")) return AvIcon.Stack2;
        return AvIcon.Activity;
    }
}
