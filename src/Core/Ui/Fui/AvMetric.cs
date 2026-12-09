using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvMetric : AvPart
{
    private const float PadX = 12f, PadY = 8f;
    private readonly AvFrame frame;
    private readonly TMP_Text key, value, unit, symbol;
    private readonly AvGaugeGraphic gauge;
    private readonly AvGaugeShape defaultShape;
    private AvState state = AvState.Ready;
    private string shownValue, shownUnit, unitIn;
    private AvState unitState;
    private AvSlot lastSlot;
    private readonly bool hasSymbol;
    private bool placed, tipOwned;

    public AvMetric(RectTransform parent, string keyText, AvGaugeShape shape = AvGaugeShape.Bar)
    {
        Rect = AvLay.Child(parent, "Metric " + keyText);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        key = AvText.Make(Rect, "Key", AvTextRole.Label, keyText);
        value = AvText.Make(Rect, "Value", AvTextRole.Display);
        unit = AvText.Make(Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
        symbol = AvIcons.Make(Rect, Symbol(keyText), 18f, Color.white);
        hasSymbol = true;
        AvText.Fit(key, false); AvText.Fit(value, false); AvText.Fit(unit, false);
        var go = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        gauge = go.AddComponent<AvGaugeGraphic>();
        defaultShape = shape;
        gauge.Shape = shape; gauge.Segments = 12; gauge.SegmentGap = 1.5f; gauge.raycastTarget = false;
        Restyle();
    }

    public override float Measure(float width) => 58f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;

        if (!unit.gameObject.activeSelf) unit.gameObject.SetActive(true);
        float avail = Mathf.Max(1f, s.W - 2f * PadX);
        float kw = AvText.Width(key) + 4f, uw = unit.text.Length == 0 ? 0f : AvText.Width(unit) + 4f, vw = AvText.Width(value) + 6f;
        MetricLine line = AvFlowMath.PlaceMetric(avail, kw, uw, vw);
        unit.gameObject.SetActive(line.UnitShown);
        bool symTop = hasSymbol && !line.UnitOnTop && kw + 24f < avail;
        bool symVal = !symTop && hasSymbol && vw + 24f < avail && (!line.UnitByValue || vw + uw + 30f < avail);
        bool showSym = symTop || symVal;
        float topKeyMax = symTop ? Mathf.Max(0f, avail - 22f) : avail;
        float valMax = symVal ? Mathf.Max(0f, avail - 22f) : avail;
        if (line.UnitOnTop)
        {
            float keyW = Mathf.Max(0f, avail - uw - 6f);
            AvLay.Place(key.rectTransform, PadX, PadY, keyW, 14f);
            AvLay.Place(unit.rectTransform, PadX + keyW + 6f, PadY, uw, 14f);
            AvLay.Place(value.rectTransform, PadX, PadY + 13f, valMax, 28f);
        }
        else if (line.UnitByValue)
        {
            AvLay.Place(key.rectTransform, PadX, PadY, topKeyMax, 14f);
            AvLay.Place(value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, avail - uw - 6f), 28f);
            AvLay.Place(unit.rectTransform, PadX + avail - uw, PadY + 23f, uw, 16f);
        }
        else
        {
            AvLay.Place(key.rectTransform, PadX, PadY, topKeyMax, 14f);
            AvLay.Place(value.rectTransform, PadX, PadY + 13f, valMax, 28f);
        }
        AvLay.Place((RectTransform)gauge.transform, PadX, s.H - 9f, avail, 4f);

        symbol.gameObject.SetActive(showSym);
        AvLay.Place(symbol.rectTransform, s.W - PadX - 18f, symTop ? PadY - 1f : PadY + 15f, 18f, 18f);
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
        Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        frame.Stroke = edge.a > 0f ? 1f : 0f;
        frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
        frame.SetBracket(3.5f, hairline.WithAlpha(0.55f));
        Color tickColor = state == AvState.Inert
            ? AvStyleHost.FuiColor("inert", AvTheme.RailInert)
            : AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        frame.SetLeftBar(2f, tickColor);
        frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
        frame.rectTransform.SetAsFirstSibling();
        key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        value.color = state == AvState.Caution || state == AvState.Danger
            ? AvInk.State(state)
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        unit.color = state == AvState.Caution || state == AvState.Danger
            ? AvStyleHost.FuiInk("chip", state, AvTheme.Warning)
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        symbol.color = state == AvState.Caution || state == AvState.Danger
            ? AvInk.State(state).WithAlpha(0.65f)
            : state == AvState.Inert
                ? AvStyleHost.FuiInk("ink-dim", AvTheme.Dim).WithAlpha(0.35f)
                : select.WithAlpha(0.45f);
        bool ledMode = defaultShape == AvGaugeShape.Segments || AvStyleHost.Theme == AvThemeId.Tactical || AvConsoleLook.DockedInRail;
        gauge.Shape = ledMode ? AvGaugeShape.Segments : defaultShape;
        gauge.Segments = 12;
        gauge.SegmentGap = 1.5f;
        gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        gauge.FillColor = gauge.FillEnd = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        gauge.SetVerticesDirty();
    }

    private static AvIcon Symbol(string label)
    {
        string k = (label ?? "").ToUpperInvariant();
        if (k.Contains("MOMENTUM")) return AvIcon.ChartArrows;
        if (k.Contains("POOL")) return AvIcon.Bolt;
        if (k.Contains("DOCTRINE")) return AvIcon.ShieldLock;
        if (k.Contains("FUND") || k.Contains("ALLOCAT") || k.Contains("COST") || k.Contains("BUDGET")) return AvIcon.Coins;
        if (k.Contains("MORALE")) return AvIcon.Flame;
        if (k.Contains("TERRITOR") || k.Contains("CONTROL")) return AvIcon.Territory;
        if (k.Contains("FACTOR") || k.Contains("INDUSTR")) return AvIcon.BuildingFactory;
        if (k.Contains("WARHEAD")) return AvIcon.Rocket;
        if (k.Contains("STOCK") || k.Contains("BAY") || k.Contains("PICK")) return AvIcon.Stack2;
        if (k.Contains("INCOME")) return AvIcon.ChartLine;
        if (k.Contains("ASSET")) return AvIcon.RadarDish;
        if (k.Contains("LIVE")) return AvIcon.Broadcast;
        if (k.Contains("HELD")) return AvIcon.Target;
        if (k.Contains("CONTACT")) return AvIcon.Radar2;
        if (k.Contains("PROFILE")) return AvIcon.Crosshair;
        if (k.Contains("MARK")) return AvIcon.Designator;
        if (k.Contains("CELL") || k.Contains("SECTOR") || k.Contains("FRONT")) return AvIcon.Map2;
        if (k.Contains("CONVOY")) return AvIcon.Truck;
        if (k.Contains("VISIB")) return AvIcon.Eye;
        if (k.Contains("RAIN")) return AvIcon.CloudRain;
        if (k.Contains("NEXT") || k.Contains("WIND")) return AvIcon.Wind;
        if (k.Contains("DIAL")) return AvIcon.WaveSine;
        if (k.Contains("BROADCAST")) return AvIcon.Radio;
        if (k.Contains("MILITAR")) return AvIcon.Headset;
        if (k.Contains("AIRBORNE")) return AvIcon.Drone;
        if (k.Contains("LINK") || k.Contains("SIGNAL")) return AvIcon.Antenna;
        if (k.Contains("SORTIE")) return AvIcon.FlightPath;
        if (k.Contains("MISSION") || k.Contains("TIME") || k.Contains("COOL")) return AvIcon.Clock;
        if (k.Contains("FUEL")) return AvIcon.Gauge;
        if (k.Contains("DEATH")) return AvIcon.Skull;
        if (k.Contains("AIRFRAME") || k.Contains("AIR")) return AvIcon.Plane;
        if (k.Contains("CONDITION")) return AvIcon.Shield;
        if (k.Contains("LIFE")) return AvIcon.Heart;
        if (k.Contains("SCORE") || k.Contains("RANK")) return AvIcon.Star;
        if (k.Contains("STAFF") || k.Contains("CREW") || k.Contains("PILOT")) return AvIcon.UsersGroup;
        return AvIcon.Activity;
    }
}
