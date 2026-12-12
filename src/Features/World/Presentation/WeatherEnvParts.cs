using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Presentation;

internal readonly struct EnvDraw
{
    private readonly AvQuadBuffer b;
    private readonly float h;

    public EnvDraw(AvQuadBuffer buffer, float height)
    {
        b = buffer;
        h = height;
    }

    public AvQuadBuffer Buffer => b;
    public float Height => h;

    public void Quad(float x, float y, float w, float height, Color c)
    {
        if (w <= 0f || height <= 0f) return;
        AvStrokes.Fill(b, x, h - (y + height), w, height, c.ToRgba());
    }

    public void QuadV(float x, float y, float w, float height, Color top, Color bottom)
    {
        if (w <= 0f || height <= 0f) return;
        Rgba t = top.ToRgba(), bt = bottom.ToRgba();
        float yTop = h - y, yBot = yTop - height;
        b.Add(x, yTop, x + w, yTop, x + w, yBot, x, yBot, t, t, bt, bt);
    }

    public void Line(float x0, float y0, float x1, float y1, float width, Color c) =>
        AvStrokes.Line(b, x0, h - y0, x1, h - y1, width, c.ToRgba());

    public void Dashed(float x0, float y0, float x1, float y1, float width, float dash, float gap, Color c) =>
        AvStrokes.DashedLine(b, x0, h - y0, x1, h - y1, dash, gap, width, c.ToRgba());

    public void Arc(float cx, float cy, float radius, float fromDeg, float toDeg, int segments, float width, Color c) =>
        AvStrokes.Arc(b, cx, h - cy, radius, fromDeg, toDeg, segments, width, c.ToRgba());

    public void Tri(float x0, float y0, float x1, float y1, float x2, float y2, Color c)
    {
        Rgba col = c.ToRgba();
        b.Add(x0, h - y0, x1, h - y1, x2, h - y2, x2, h - y2, col, col, col, col);
    }

    public void Bar(float x, float y, float w, float height, float fill01, Color track, Color fill)
    {
        Quad(x, y, w, height, track);
        Quad(x, y, w * Mathf.Clamp01(fill01), height, fill);
    }

    public static Color Track() => AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline);

    public static Color StateColor(AvState s) => AvInk.State(s == AvState.Info ? AvState.Ready : s);
}

internal abstract class EnvPart : AvPart
{
    protected const float Pad = 12f;
    private readonly AvFrame frame;
    private readonly string role;
    private readonly List<KeyValuePair<TMP_Text, string>> tints = new List<KeyValuePair<TMP_Text, string>>(16);
    private Action<EnvDraw> drawArt;
    protected AvVector Art;
    protected float PlacedW, PlacedH;

    protected void SetCardChrome(Color border)
    {
        if (frame == null) return;
        frame.Stroke = 1f;
        frame.Paint(AvStyleHost.FuiColor(role, AvTheme.Surface), border);
    }

    protected EnvPart(RectTransform parent, string name, string surfaceRole = "surface")
    {
        Rect = AvLay.Child(parent, name);
        if (surfaceRole == null) return;
        role = surfaceRole;
        frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
        frame.Radius = 0f;
        AvLay.Fill(frame.rectTransform);
    }

    protected AvVector MakeArt(Action<EnvDraw> draw, int capacity = 64)
    {
        drawArt = draw;
        Art = AvVector.Create(Rect, "Art", capacity);
        return Art;
    }

    protected TMP_Text Txt(string name, AvTextRole textRole, TextAlignmentOptions align, string ink = "ink",
        bool wrap = false, bool fit = false)
    {
        TMP_Text t = AvText.Make(Rect, name, textRole, "", align, wrap);
        if (fit) AvText.Fit(t, wrap);
        tints.Add(new KeyValuePair<TMP_Text, string>(t, ink));
        return t;
    }

    protected void Redraw()
    {
        if (Art == null || drawArt == null || PlacedW <= 0f || PlacedH <= 0f) return;
        Art.Buffer.Clear();
        drawArt(new EnvDraw(Art.Buffer, PlacedH));
        Art.Commit();
    }


    public override void Place(AvSlot s)
    {
        base.Place(s);
        bool resized = !Mathf.Approximately(PlacedW, s.W) || !Mathf.Approximately(PlacedH, s.H);
        PlacedW = s.W; PlacedH = s.H;
        Layout(s.W, s.H);
        if (resized) Redraw();
    }

    protected abstract void Layout(float w, float h);
    protected virtual void OnRestyle() { }

    public override void Restyle()
    {
        if (frame != null)
            frame.Paint(AvStyleHost.FuiColor(role, AvTheme.Surface), Color.clear);
        for (int i = 0; i < tints.Count; i++)
            if (tints[i].Value.Length > 0) tints[i].Key.color = AvStyleHost.FuiColor(tints[i].Value, AvInk.Ink);
        OnRestyle();
        Redraw();
    }
}

internal sealed class EnvFlightCatCard : EnvPart
{
    private static readonly string[] HazardNames =
        { MfdStrings.Weather.Gusts, MfdStrings.Weather.Icing, MfdStrings.Weather.Shear, MfdStrings.Weather.Lightning, MfdStrings.Weather.Fog };
    private readonly TMP_Text key, category, ceiling, hazards;
    private readonly MfdPlateArt sky;
    private AvState categoryState, hazardState;
    private int shownHazards = -1;

    public EnvFlightCatCard(RectTransform parent) : base(parent, "FlightCategoryCard")
    {
        sky = AvLay.Child(Rect, "Cloud cover").gameObject.AddComponent<MfdPlateArt>();
        MfdPlates.Apply(sky, MfdPlate.Cloud);
        key = Txt("Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink-dim");
        key.text = MfdStrings.Weather.FlightCategory;
        category = Txt("Category", AvTextRole.Headline, TextAlignmentOptions.MidlineLeft, fit: true);
        AvText.Size(category, 30f);
        ceiling = Txt("Ceiling", AvTextRole.Prose, TextAlignmentOptions.MidlineLeft, wrap: true, fit: true);
        hazards = Txt("Hazards", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", true, true);
        Restyle();
    }

    public void Set(string code, AvState state, string summary, bool gusts, bool icing, bool shear, bool lightning, bool fog)
    {
        AvText.Set(category, code ?? MfdStrings.Weather.NA);
        AvText.Set(ceiling, summary);
        categoryState = state;
        int mask = (gusts ? 1 : 0) | (icing ? 2 : 0) | (shear ? 4 : 0) | (lightning ? 8 : 0) | (fog ? 16 : 0);
        if (shownHazards != mask)
        {
            shownHazards = mask;
            string active = "";
            for (int i = 0; i < HazardNames.Length; i++)
                if ((mask & (1 << i)) != 0) active += (active.Length > 0 ? "  ·  " : "") + HazardNames[i];
            AvText.Set(hazards, mask == 0 ? MfdStrings.Weather.NoActiveHazards : active);
            hazardState = lightning ? AvState.Danger : mask == 0 ? AvState.Inert : AvState.Caution;
        }
        ApplyInk();
    }

    public override float Measure(float width) => width < 310f ? 116f : 100f;

    protected override void Layout(float w, float h)
    {
        float imageW = w >= 390f && AvConsoleLook.Art && sky.texture != null ? h : 0f;
        sky.enabled = imageW > 0f;
        if (sky.enabled) AvLay.Place(sky.rectTransform, w - imageW, 0f, imageW, h);
        float textW = Mathf.Max(40f, w - 2f * Pad - imageW);
        AvLay.Place(key, Pad, 8f, textW, 17f);
        AvLay.Place(category, Pad, 24f, 86f, 38f);
        AvLay.Place(ceiling, Pad + 95f, 23f, Mathf.Max(55f, textW - 95f), 41f);
        AvLay.Place(hazards, Pad, 64f, textW, h - 68f);
    }

    private void ApplyInk()
    {
        category.color = categoryState == AvState.Inert ? AvInk.Dim : AvInk.State(categoryState);
        hazards.color = hazardState == AvState.Inert ? AvInk.Dim : AvInk.State(hazardState);
    }

    protected override void OnRestyle()
    {
        sky.color = MfdPlates.Tint(background: true);
        ApplyInk();
    }
}

internal sealed class EnvKvTile : EnvPart
{
    private const float RoseSize = 42f, RoseReserve = 46f;
    private readonly bool hasBar, hasWindRose, kpiStyle;
    private readonly TMP_Text headerIcon, key, val, unit, sub;
    private readonly AvGaugeGraphic ledGauge;
    private float frac;
    private AvState state = AvState.Ready;
    private int windFromDeg;
    private bool windRoseDrawn;

    public EnvKvTile(RectTransform parent, string title, bool hasBar, AvIcon icon = AvIcon.None, bool windRose = false, bool kpiStyle = false)
        : base(parent, "Kv " + title, "surface")
    {
        this.hasBar = hasBar;
        hasWindRose = windRose;
        this.kpiStyle = kpiStyle;
        if (hasWindRose) MakeArt(PaintWindRose, 80);
        else MakeArt(null, 4);
        if (icon != AvIcon.None)
            headerIcon = AvIcons.Make(Rect, icon, kpiStyle ? 18f : 12f, Color.white);
        key = Txt("Key", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-muted");
        key.text = title;
        val = Txt("Val", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        AvText.Fit(val, false);
        unit = Txt("Unit", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim");
        AvText.Fit(unit, false);
        sub = Txt("Sub", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);

        if (hasBar)
        {
            var go = new GameObject("LedGauge", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(Rect, false);
            ledGauge = go.AddComponent<AvGaugeGraphic>();
            ledGauge.Shape = AvGaugeShape.Bar;
            ledGauge.raycastTarget = false;
            if (!kpiStyle) sub.gameObject.SetActive(false);
        }
        Restyle();
    }

    public void Set(string valueText, string unitText, string subText, float fill01, AvState st)
    {
        AvText.Set(val, valueText ?? "");
        AvText.Set(unit, unitText ?? "");
        AvText.Set(sub, subText ?? "");
        if (hasBar && kpiStyle) sub.gameObject.SetActive(!string.IsNullOrEmpty(subText));
        frac = Mathf.Clamp01(fill01);
        state = st;
        if (ledGauge != null) ledGauge.Value = frac;
        if (PlacedW > 0f) ArrangeVal();
        ApplyColors();
    }

    public void SetWind(int fromDeg)
    {
        if (!hasWindRose) return;
        int norm = ((fromDeg % 360) + 360) % 360;
        if (windRoseDrawn && windFromDeg == norm) return;
        windFromDeg = norm;
        windRoseDrawn = true;
        Redraw();
    }

    public override float Measure(float width) => 74f;

    protected override void Layout(float w, float h)
    {
        float inner = Mathf.Max(20f, w - 2f * Pad - (hasWindRose ? RoseReserve : 0f));
        if (headerIcon != null && kpiStyle)
        {
            AvLay.Place(key, Pad, 8f, Mathf.Max(16f, inner - 22f), 14f);
            AvLay.Place(headerIcon, w - Pad - 18f, 7f, 18f, 18f);
        }
        else if (headerIcon != null)
        {
            AvLay.Place(headerIcon, Pad, 11f, 12f, 12f);
            AvLay.Place(key, Pad + 16f, 10f, Mathf.Max(16f, inner - 16f), 14f);
        }
        else
        {
            AvLay.Place(key, Pad, 10f, inner, 14f);
        }
        ArrangeVal();
        if (hasBar)
        {
            if (kpiStyle) AvLay.Place(sub, Pad, 48f, inner, 14f);
            AvLay.Place((RectTransform)ledGauge.transform, Pad, h - 9f, inner, 4f);
        }
        else
        {
            AvLay.Place(sub, Pad, 50f, inner, 16f);
        }
    }

    private void ArrangeVal()
    {
        float inner = Mathf.Max(20f, PlacedW - 2f * Pad - (hasWindRose ? RoseReserve : 0f));
        float uw = unit.text.Length > 0 ? Mathf.Min(inner * 0.45f, AvText.Width(unit) + 4f) : 0f;
        float vw = Mathf.Min(inner - uw - (kpiStyle && headerIcon != null && uw <= 0f ? 22f : 0f), AvText.Width(val) + 4f);
        float vy = kpiStyle ? 22f : 25f;
        AvLay.Place(val, Pad, vy, Mathf.Max(12f, vw), 26f);
        unit.gameObject.SetActive(uw > 0f);
        if (uw > 0f) AvLay.Place(unit, Pad + vw, vy + 6f, uw, 18f);
    }

    protected override void OnRestyle() => ApplyColors();

    private void ApplyColors()
    {
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color stColor = state == AvState.Inert ? AvInk.Muted : AvInk.State(state);
        SetCardChrome(hair.WithAlpha(.26f));
        if (ledGauge != null)
        {
            ledGauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            ledGauge.FillColor = ledGauge.FillEnd = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
            ledGauge.SetVerticesDirty();
        }
        if (headerIcon != null)
        {
            headerIcon.color = kpiStyle
                ? (state == AvState.Danger || state == AvState.Caution
                    ? stColor.WithAlpha(0.65f)
                    : state == AvState.Inert ? AvInk.Muted : select.WithAlpha(.82f))
                : (state == AvState.Danger || state == AvState.Caution ? stColor : select);
        }
        val.color = state == AvState.Danger || state == AvState.Caution ? stColor : AvInk.Ink;
        if (hasWindRose) Redraw();
    }

    private void PaintWindRose(EnvDraw c)
    {
        if (PlacedW <= 0f || PlacedH <= 0f) return;
        float r = RoseSize * 0.5f - 2f;
        float cx = PlacedW - Pad - RoseSize * 0.5f;
        float cy = PlacedH * 0.5f;

        Color bezelCol = AvInk.Frame.WithAlpha(0.50f);
        Color hairCol = AvInk.Hairline.WithAlpha(0.45f);
        Color northCol = AvInk.Select.WithAlpha(0.85f);
        Color arrowCol = state == AvState.Danger || state == AvState.Caution ? AvInk.State(state) : AvInk.Select;

        c.Arc(cx, cy, r, 0f, 360f, 28, 1.1f, bezelCol);
        AvStrokes.DashedRing(c.Buffer, cx, c.Height - cy, r * 0.55f, 12, 0.50f, 0.8f, hairCol.ToRgba());

        for (int i = 0; i < 8; i++)
        {
            float rad = i * 45f * Mathf.Deg2Rad;
            float dx = Mathf.Sin(rad), dy = -Mathf.Cos(rad);
            bool cardinal = (i & 1) == 0;
            float rIn = cardinal ? r - 4.5f : r - 2.5f;
            float rOut = i == 0 ? r + 2f : r + 1f;
            c.Line(cx + dx * rIn, cy + dy * rIn, cx + dx * rOut, cy + dy * rOut,
                i == 0 ? 1.6f : cardinal ? 1.2f : 0.9f,
                i == 0 ? northCol : cardinal ? bezelCol : hairCol);
        }

        float windRad = windFromDeg * Mathf.Deg2Rad;
        float ux = Mathf.Sin(windRad), uy = -Mathf.Cos(windRad);
        float px = -uy, py = ux;

        float tx = cx + ux * (r - 2f), ty = cy + uy * (r - 2f);
        float hx = cx - ux * (r - 5f), hy = cy - uy * (r - 5f);
        c.Line(tx, ty, hx, hy, 1.5f, arrowCol);
        c.Tri(hx, hy,
            hx + ux * 5.5f + px * 2.8f, hy + uy * 5.5f + py * 2.8f,
            hx + ux * 5.5f - px * 2.8f, hy + uy * 5.5f - py * 2.8f,
            arrowCol);
        c.Line(cx + ux * (r - 0.5f), cy + uy * (r - 0.5f), cx + ux * (r + 2.5f), cy + uy * (r + 2.5f), 2f, arrowCol);
    }
}

internal sealed class EnvStormRiskBar : AvPart
{
    private static readonly string[] Words = { "LOW", "MODERATE", "HIGH" };
    private readonly AvFrame[] tracks = new AvFrame[3];
    private readonly AvFrame[] fills = new AvFrame[3];
    private readonly TMP_Text[] labels = new TMP_Text[3];
    private int percent;
    private AvState state = AvState.Ready;
    internal const int Moderate = 30, High = 65;
    private static readonly int[] RiskBounds = { 0, Moderate, High, 100 };
    private float scaleWidth;
    private float Start(int i) => Mathf.Round(scaleWidth * RiskBounds[i] * .01f);
    private float Span(int i) => Mathf.Max(0f, Start(i + 1) - Start(i) - (i < 2 ? 3f : 0f));

    public EnvStormRiskBar(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "StormRisk");
        for (int i = 0; i < 3; i++)
        {
            tracks[i] = AvLay.Framed(Rect, "Track" + i, default, Color.clear, Color.clear, 0f);
            tracks[i].Radius = 0f;
            fills[i] = AvLay.Framed(Rect, "Fill" + i, default, Color.clear, Color.clear, 0f);
            fills[i].Radius = 0f;
            labels[i] = AvText.Make(Rect, "Label" + i, AvTextRole.Micro, Words[i], TextAlignmentOptions.MidlineLeft);
            AvText.Fit(labels[i], false);
        }
        Restyle();
    }

    public void Set(int pct, AvState st)
    {
        percent = Mathf.Clamp(pct, 0, 100);
        state = st;
        if (scaleWidth > 0f) ArrangeFills();
        Restyle();
    }

    public override float Measure(float width) => 26f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        scaleWidth = s.W;
        for (int i = 0; i < 3; i++)
        {
            float x = Start(i), colW = Span(i);
            AvLay.Place(tracks[i].rectTransform, x, 0f, colW, 6f);
            AvLay.Place(labels[i].rectTransform, x, 10f, colW, 14f);
        }
        ArrangeFills();
    }

    private void ArrangeFills()
    {
        // Use the same boundaries as the caption. Zero risk must leave an empty scale.
        for (int i = 0; i < 3; i++)
        {
            float f = Mathf.InverseLerp(RiskBounds[i], RiskBounds[i + 1], percent);
            AvLay.Show(fills[i], f > 0f);
            if (f > 0f) AvLay.Place(fills[i].rectTransform, Start(i), 0f, Span(i) * f, 6f);
        }
    }

    public override void Restyle()
    {
        Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
        int active = state == AvState.Danger ? 3 : state == AvState.Caution ? 2 : 1;
        for (int i = 0; i < 3; i++)
        {
            // Each segment keeps its own tier colour so a high reading ramps green-amber-red instead of three red blocks.
            Color tier = AvInk.State(i == 0 ? AvState.Ready : i == 1 ? AvState.Caution : AvState.Danger);
            tracks[i].Paint(s4.WithAlpha(1f), Color.clear);
            fills[i].Paint(tier, Color.clear);
            labels[i].color = i == active - 1 ? tier : AvInk.Muted;
        }
    }
}

internal sealed class EnvProfileData
{
    public float Base, Top, CameraAlt;
    public bool HasCamera;
    public string Code = "", Status = "";
    public AvState State = AvState.Info;
}

internal sealed class EnvProfile : EnvPart
{
    private const float PlotX = 54f, LabelW = 144f, PlotTop = 15f, Height = 132f, BottomMargin = 14f;
    private const int MaxTicks = 5;
    private readonly TMP_Text[] ticks = new TMP_Text[MaxTicks];
    private readonly TMP_Text topLabel, baseLabel, camLabel, empty;
    private readonly float[] labelY = new float[3];
    private readonly int[] order = new int[3];
    private readonly TMP_Text[] labels;
    private float plotBottom = Height - BottomMargin;
    private EnvProfileData d = new EnvProfileData();
    private float minAlt, maxAlt;
    private int tickCount;
    private readonly float[] tickAlt = new float[MaxTicks];

    public EnvProfile(RectTransform parent) : base(parent, "CloudProfile", "surface-sunken")
    {
        MakeArt(Paint, 128);
        for (int i = 0; i < MaxTicks; i++)
            ticks[i] = Txt("Tick" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink-muted");
        topLabel = Txt("Top", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        baseLabel = Txt("Base", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        camLabel = Txt("Cam", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        labels = new[] { topLabel, baseLabel, camLabel };
        empty = Txt("NoCam", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim");
        Restyle();
    }

    public void Set(EnvProfileData data)
    {
        d = data;
        minAlt = data.HasCamera ? Mathf.Min(0f, data.CameraAlt - 150f) : 0f;
        float need = Mathf.Max(data.Top * 1.1f, data.HasCamera ? data.CameraAlt + 400f : 0f, 1500f);
        float step = need > 9000f ? 2500f : need > 4500f ? 1000f : 500f;
        maxAlt = Mathf.Ceil(need / step) * step;
        float tickStep = (maxAlt - minAlt) / 3f > 1250f ? 2500f : (maxAlt - minAlt) / 3f > 600f ? 1000f : 500f;
        tickCount = 0;
        for (float a = Mathf.Ceil(minAlt / tickStep) * tickStep; a <= maxAlt + 0.1f && tickCount < MaxTicks; a += tickStep)
            tickAlt[tickCount++] = a;

        string baseKm = AvNum.Fixed(data.Base / 1000f, 1);
        string topKm = AvNum.Fixed(data.Top / 1000f, 1);
        AvText.Set(topLabel, "Top " + topKm + " km");
        AvText.Set(baseLabel, MfdStrings.Weather.BaseKm(baseKm));
        AvText.Set(camLabel, data.HasCamera ? MfdStrings.Weather.YouM(AvNum.Fixed(data.CameraAlt, 0)) : "");
        AvText.Set(empty, data.HasCamera ? "" : MfdStrings.Weather.CameraUnavailable);
        for (int i = 0; i < MaxTicks; i++)
        {
            float km = tickAlt[i] / 1000f;
            int dec = Mathf.Abs(km - Mathf.Round(km)) < 0.05f ? 0 : 1;
            AvText.Set(ticks[i], i < tickCount ? AvNum.Fixed(km, dec) + (i == 0 ? " km" : "") : "");
            AvBind.Active(ticks[i], i < tickCount);
        }
        Tint();
        Redraw();
        if (PlacedW > 0f) Layout(PlacedW, PlacedH > 0f ? PlacedH : Height);
    }

    public override float Measure(float width) => Height;

    private float Y(float alt) => Mathf.Lerp(plotBottom, PlotTop, Mathf.InverseLerp(minAlt, maxAlt, alt));

    protected override void Layout(float w, float h)
    {
        plotBottom = Mathf.Max(PlotTop + 60f, h - BottomMargin);
        for (int i = 0; i < tickCount; i++) AvLay.Place(ticks[i], 2f, Y(tickAlt[i]) - 8f, Mathf.Max(1f, PlotX - 8f), 16f);

        float x = w - LabelW + 6f, lw = LabelW - Pad;
        labelY[0] = Y(d.Top);
        labelY[1] = Y(d.Base);
        labelY[2] = d.HasCamera ? Y(d.CameraAlt) : -100f;
        order[0] = 0; order[1] = 1; order[2] = 2;
        Array.Sort(labelY, order);
        float last = PlotTop - 8f - 17f;
        for (int k = 0; k < 3; k++)
        {
            int i = order[k];
            if (i == 2 && !d.HasCamera) continue;
            float y = Mathf.Max(labelY[k] - 8f, last + 17f);
            y = Mathf.Min(y, plotBottom - 8f - (2 - k) * 17f);
            AvLay.Place(labels[i], x, y, Mathf.Max(1f, lw), 16f);
            last = y;
        }
        AvBind.Active(camLabel, d.HasCamera);
        AvLay.Place(empty, PlotX + 8f, plotBottom - 22f, Mathf.Max(1f, w - PlotX - LabelW - 16f), 15f);
        AvBind.Active(empty, !d.HasCamera);
    }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        float x0 = PlotX, x1 = w - LabelW;
        Color grid = AvInk.Hairline.WithAlpha(0.75f);
        for (int i = 0; i < tickCount; i++) c.Line(x0, Y(tickAlt[i]), x1, Y(tickAlt[i]), 1f, grid);

        float yTop = Y(d.Top), yBase = Y(d.Base);
        Color cloud = AvInk.State(AvState.Info);
        float span = x1 - x0;
        if (span > 0f && yBase > yTop)
        {
            c.QuadV(x0, yTop, span, yBase - yTop, cloud.WithAlpha(.18f), cloud.WithAlpha(.055f));
            c.Line(x0, yTop, x1, yTop, 1f, cloud.WithAlpha(.65f));
            c.Line(x0, yBase, x1, yBase, 1f, cloud.WithAlpha(.65f));
        }

        if (!d.HasCamera) return;
        Color s = EnvDraw.StateColor(d.State);
        float yc = Y(d.CameraAlt);
        c.Dashed(x0 + 26f, yc, x1 - 12f, yc, 1.5f, 5f, 4f, s);

        // Mini swept aircraft chevron aligned with the altitude line
        float ax = x0 + 14f;
        c.Tri(ax + 7f, yc, ax - 5f, yc - 5f, ax - 2f, yc, s);
        c.Tri(ax + 7f, yc, ax - 2f, yc, ax - 5f, yc + 5f, s);
        c.Line(ax - 7f, yc, ax - 1f, yc, 1.5f, s);
    }

    private void Tint()
    {
        camLabel.color = EnvDraw.StateColor(d.State);
    }

    protected override void OnRestyle()
    {
        Tint();
    }
}

internal static class EnvSunCard
{
    public static string Hhmm(float hour)
    {
        hour = ((hour % 24f) + 24f) % 24f;
        int h = (int)hour;
        int m = Mathf.Min(59, (int)((hour - h) * 60f));
        return AvNum.Fixed(h, 0).PadLeft(2, '0') + ":" + AvNum.Fixed(m, 0).PadLeft(2, '0');
    }
}

internal static class EnvWeatherArt
{
    private static readonly float[] CloudOutline =
    {
        .13f,.34f, .15f,.46f, .24f,.51f, .31f,.49f,
        .36f,.64f, .49f,.69f, .60f,.61f, .67f,.62f,
        .79f,.55f, .83f,.42f, .79f,.32f, .13f,.32f
    };

    public static void Sun(AvQuadBuffer b, float cx, float cy, float radius, float rayInner, float rayOuter, float width, Rgba col)
    {
        AvStrokes.Ring(b, cx, cy, radius, 16, width, col);
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI / 4f;
            float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
            AvStrokes.Line(b, cx + cos * rayInner, cy + sin * rayInner, cx + cos * rayOuter, cy + sin * rayOuter, width, col);
        }
    }

    public static void Drops(AvQuadBuffer b, float cx, float cy, float spacing, float dx0, float dy0, float dx1, float dy1, float width, Rgba col)
    {
        for (int k = -1; k <= 1; k++)
            AvStrokes.Line(b, cx + k * spacing + dx0, cy + dy0, cx + k * spacing + dx1, cy + dy1, width, col);
    }

    public static void Bolt(AvQuadBuffer b, float cx, float cy, float sx, float sy, float width, Rgba col)
    {
        float x0 = cx + 2f * sx, y0 = cy - 2f * sy;
        float x1 = cx - 2f * sx, y1 = cy - 7f * sy;
        float x2 = cx + 3f * sx, y2 = cy - 7f * sy;
        float x3 = cx - 1f * sx, y3 = cy - 13f * sy;
        AvStrokes.Line(b, x0, y0, x1, y1, width, col);
        AvStrokes.Line(b, x1, y1, x2, y2, width, col);
        AvStrokes.Line(b, x2, y2, x3, y3, width, col);
    }

    public static void Flake(AvQuadBuffer b, float cx, float cy, float r, float width, Rgba col)
    {
        float x = r * 0.866f, y = r * 0.5f;
        AvStrokes.Line(b, cx, cy - r, cx, cy + r, width, col);
        AvStrokes.Line(b, cx - x, cy - y, cx + x, cy + y, width, col);
        AvStrokes.Line(b, cx - x, cy + y, cx + x, cy - y, width, col);
    }

    public static void Mist(AvQuadBuffer b, float cx, float cy, float width, Rgba col)
    {
        AvStrokes.Line(b, cx - 11f, cy + 6f, cx + 9f, cy + 6f, width, col);
        AvStrokes.Line(b, cx - 8f, cy, cx + 12f, cy, width, col);
        AvStrokes.Line(b, cx - 11f, cy - 6f, cx + 9f, cy - 6f, width, col);
    }

    public static void Disc(AvQuadBuffer b, float cx, float cy, float rad, Rgba col, int segments = 16)
    {
        int pairs = segments / 2;
        if (pairs < 1) pairs = 1;
        float step = Mathf.PI * 2f / (pairs * 2);
        for (int i = 0; i < pairs; i++)
        {
            float a0 = i * 2 * step, a1 = a0 + step, a2 = a1 + step;
            b.Add(
                cx, cy,
                cx + Mathf.Cos(a0) * rad, cy + Mathf.Sin(a0) * rad,
                cx + Mathf.Cos(a1) * rad, cy + Mathf.Sin(a1) * rad,
                cx + Mathf.Cos(a2) * rad, cy + Mathf.Sin(a2) * rad,
                col, col, col, col);
        }
    }

    public static void CloudFilled(AvQuadBuffer b, float cx, float cy, Rgba col)
    {
        Disc(b, cx - 7f, cy - 1f, 5f, col, 16);
        Disc(b, cx, cy + 3f, 7f, col, 16);
        Disc(b, cx + 8f, cy - 1f, 5f, col, 16);
        AvStrokes.Fill(b, cx - 7f, cy - 6f, 15f, 5f, col);
    }

    public static void DrawRegime(AvQuadBuffer b, float w, float h, WeatherRegimeType kind, bool snow, Rgba col)
    {
        float stroke = Mathf.Clamp(Mathf.Min(w, h) * 0.07f, 1.4f, 3.8f);
        if (kind == WeatherRegimeType.Clear)
        {
            float rad = 0.22f * w;
            Sun(b, 0.5f * w, 0.5f * h, rad, rad * 1.35f, rad * 1.8f, stroke, col);
            return;
        }

        if (kind == WeatherRegimeType.Fair || kind == WeatherRegimeType.Scattered)
        {
            float rad = (kind == WeatherRegimeType.Fair ? 0.18f : 0.14f) * w;
            Sun(b, 0.34f * w, 0.62f * h, rad, rad * 1.35f, rad * 1.8f, stroke, col);
        }

        for (int i = 2; i < CloudOutline.Length; i += 2)
            AvStrokes.Line(b, CloudOutline[i - 2] * w, CloudOutline[i - 1] * h, CloudOutline[i] * w, CloudOutline[i + 1] * h, stroke, col);

        if (kind == WeatherRegimeType.Broken)
            AvStrokes.Line(b, 0.3f * w, 0.12f * h, 0.73f * w, 0.12f * h, stroke, col);
        else if (kind == WeatherRegimeType.Overcast)
        {
            AvStrokes.Line(b, 0.18f * w, 0.14f * h, 0.82f * w, 0.14f * h, stroke, col);
            AvStrokes.Line(b, 0.29f * w, 0.06f * h, 0.71f * w, 0.06f * h, stroke, col);
        }
        else if (kind == WeatherRegimeType.RainSquall && snow)
        {
            float r = 0.08f * Mathf.Min(w, h);
            Flake(b, 0.3f * w, 0.14f * h, r, stroke, col);
            Flake(b, 0.5f * w, 0.14f * h, r, stroke, col);
            Flake(b, 0.7f * w, 0.14f * h, r, stroke, col);
        }
        else if (kind == WeatherRegimeType.RainSquall)
        {
            Drops(b, 0.53f * w, 0.24f * h, 0.21f * w, 0f, 0f, -0.07f * w, -0.20f * h, stroke, col);
        }
        else if (kind == WeatherRegimeType.Storm)
        {
            Bolt(b, 0.49f * w, 0.34f * h, 0.025f * w, 0.025f * h, stroke, col);
        }
    }
}

internal sealed class EnvOutlookStrip : EnvPart
{
    private const float H = 94f, Gap = 3f;
    private readonly int count;
    private readonly AvFrame[] cards;
    private readonly TMP_Text[] time, word, precipText;
    private readonly WeatherGlyph[] glyph;
    private readonly AvState[] state;
    private readonly bool[] cellSeen, lastNow, lastShowGlyph, lastSnow;
    private readonly WeatherRegimeType[] lastRegime;
    private readonly string[] lastTime, lastWord, lastPrecip;

    public EnvOutlookStrip(RectTransform parent, int cells) : base(parent, "OutlookStrip", null)
    {
        count = cells;
        cards = new AvFrame[cells];
        time = new TMP_Text[cells];
        word = new TMP_Text[cells];
        precipText = new TMP_Text[cells];
        glyph = new WeatherGlyph[cells];
        state = new AvState[cells];
        cellSeen = new bool[cells]; lastNow = new bool[cells]; lastShowGlyph = new bool[cells]; lastSnow = new bool[cells];
        lastRegime = new WeatherRegimeType[cells]; lastTime = new string[cells]; lastWord = new string[cells]; lastPrecip = new string[cells];

        for (int i = 0; i < cells; i++)
        {
            cards[i] = AvLay.Framed(Rect, "Cell" + i, default, Color.clear, Color.clear, 0f);
            cards[i].Radius = 0f;
            time[i] = Txt("Time" + i, AvTextRole.Micro, TextAlignmentOptions.Center, "ink-muted");
            glyph[i] = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 20f, 20f));
            word[i] = Txt("Word" + i, AvTextRole.Prose, TextAlignmentOptions.Center, "ink-dim", false, true);
            precipText[i] = Txt("Precipitation" + i, AvTextRole.DataSmall, TextAlignmentOptions.Center, "ink-dim", false, true);
            state[i] = AvState.Info;
        }
        Restyle();
    }

    public void Set(int i, string timeText, bool isNow, WeatherRegimeType regime, string wordText, float rainProbability, AvState s, bool showGlyph = true, bool snow = false)
    {
        if (i < 0 || i >= count) return;
        string nextTime = timeText ?? "";
        string nextWord = wordText ?? "";
        string nextPrecip = AvNum.Percent(Mathf.Clamp01(rainProbability));
        if (cellSeen[i] && lastNow[i] == isNow && lastRegime[i] == regime &&
            state[i] == s && lastShowGlyph[i] == showGlyph && lastSnow[i] == snow &&
            string.Equals(lastTime[i], nextTime, StringComparison.Ordinal) &&
            string.Equals(lastWord[i], nextWord, StringComparison.Ordinal) &&
            string.Equals(lastPrecip[i], nextPrecip, StringComparison.Ordinal))
            return;

        cellSeen[i] = true;
        lastNow[i] = isNow;
        lastRegime[i] = regime;
        lastShowGlyph[i] = showGlyph;
        lastSnow[i] = snow;
        lastTime[i] = nextTime;
        lastWord[i] = nextWord;
        lastPrecip[i] = nextPrecip;

        AvText.Set(time[i], nextTime);
        AvText.Set(word[i], nextWord);
        AvText.Set(precipText[i], nextPrecip);
        AvBind.Active(glyph[i].Rect, showGlyph);
        glyph[i].SetKind(regime, snow);
        state[i] = s;
        Tint(i);
    }

    private void Tint(int i)
    {
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        cards[i].Paint(lastNow[i] ? s3 : s2, Color.clear);
        cards[i].SetBottomBar(lastNow[i] ? 2f : 0f, AvInk.Select);
        time[i].color = lastNow[i] ? AvInk.Select : AvInk.Dim;
        bool alarm = state[i] == AvState.Caution || state[i] == AvState.Danger;
        Color c = alarm ? AvInk.State(state[i]) : lastNow[i] ? AvInk.Select : AvInk.Dim;
        glyph[i].SetColor(c);
        word[i].color = alarm ? c : AvInk.Ink;
    }

    public override float Measure(float width) => H;

    protected override void Layout(float w, float h)
    {
        float cw = AvFlowMath.ColumnWidth(w, count, Gap);
        for (int i = 0; i < count; i++)
        {
            float x = i * (cw + Gap);
            AvLay.Place(cards[i].rectTransform, x, 0f, cw, H);
            AvLay.Place(time[i], x + 4f, 8f, Mathf.Max(1f, cw - 8f), 14f);
            AvLay.Place(glyph[i].Rect, x + (cw - 20f) * 0.5f, 25f, 20f, 20f);
            AvLay.Place(word[i], x + 4f, 48f, Mathf.Max(1f, cw - 8f), 16f);
            AvLay.Place(precipText[i], x + 4f, 68f, Mathf.Max(1f, cw - 8f), 17f);
        }
    }

    protected override void OnRestyle()
    {
        if (state == null || glyph == null || glyph[count - 1] == null) return;
        for (int i = 0; i < count; i++) Tint(i);
    }
}

internal sealed class WeatherGlyph
{
    private readonly AvVector vector;
    private WeatherRegimeType kind = WeatherRegimeType.Clear;
    private bool snow, drawn;

    public RectTransform Rect { get; }

    private WeatherGlyph(RectTransform rect, AvVector vector)
    {
        Rect = rect;
        this.vector = vector;
    }

    public static WeatherGlyph Create(RectTransform parent, Rect area)
    {
        RectTransform rect = AvLay.Child(parent, "WeatherGlyph");
        AvLay.Place(rect, area.x, area.y, area.width, area.height);
        AvVector vec = AvVector.Create(rect, "Vector", 64);
        var glyph = new WeatherGlyph(rect, vec);
        glyph.Redraw(area.width, area.height);
        return glyph;
    }

    public void SetColor(Color color) => AvBind.Color(vector, color);

    public void SetKind(WeatherRegimeType value, bool snowing = false)
    {
        if (drawn && kind == value && snow == snowing) return;
        kind = value;
        snow = snowing;
        Rect r = Rect.rect;
        float w = r.width > 0f ? r.width : Rect.sizeDelta.x;
        float h = r.height > 0f ? r.height : Rect.sizeDelta.y;
        Redraw(w, h);
    }

    private void Redraw(float w, float h)
    {
        if (w <= 0f || h <= 0f) return;
        drawn = true;
        vector.Buffer.Clear();
        EnvWeatherArt.DrawRegime(vector.Buffer, w, h, kind, snow, new Rgba(1f, 1f, 1f, 1f));
        vector.Commit();
    }
}

internal sealed class EnvBaroGauge : EnvPart
{
    private readonly TMP_Text icon, key, value;
    private readonly AvGaugeGraphic dial;
    private AvState state = AvState.Ready;

    public EnvBaroGauge(RectTransform parent, string keyText) : base(parent, "BaroGauge " + keyText, "surface-inert")
    {
        MakeArt(DrawTicks, 24);
        icon = AvIcons.Make(Rect, AvIcon.Gauge, 14f, Color.white);
        key = Txt("Key", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "metric-key");
        key.text = keyText;
        value = Txt("Value", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "metric-value");
        var go = new GameObject("Dial", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        dial = go.AddComponent<AvGaugeGraphic>();
        dial.Shape = AvGaugeShape.Bar;
        dial.raycastTarget = false;
        Restyle();
    }

    public void Set(float v01, string text, AvState st = AvState.Ready)
    {
        dial.Value = v01;
        AvText.Set(value, text ?? "");
        if (st != state) { state = st; OnRestyle(); }
    }

    public override float Measure(float width) => 52f;

    protected override void Layout(float w, float h)
    {
        float inner = Mathf.Max(20f, w - 2f * Pad);
        AvLay.Place(icon, Pad, 9f, 14f, 14f);
        AvLay.Place(key, Pad + 18f, 8f, Mathf.Max(40f, inner * 0.45f - 18f), 16f);
        AvLay.Place(value, Pad + inner * 0.40f, 7f, inner * 0.60f, 18f);
        AvLay.Place((RectTransform)dial.transform, Pad, h - 16f, inner, 5f);
    }

    private void DrawTicks(EnvDraw c)
    {
        float inner = Mathf.Max(20f, PlacedW - 2f * Pad);
        float y = PlacedH - 9f;
        Color hair = AvInk.Hairline.WithAlpha(0.75f);
        Color dim = AvInk.Dim.WithAlpha(0.55f);
        const int segs = 12;
        for (int i = 0; i <= segs; i++)
        {
            float tx = Pad + inner * (i / (float)segs);
            bool major = i % 3 == 0;
            c.Line(tx, y, tx, y + (major ? 4f : 2.5f), major ? 1.1f : 0.8f, major ? dim : hair);
        }
    }

    protected override void OnRestyle()
    {
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        SetCardChrome(hair);
        Color fill = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        icon.color = state == AvState.Caution || state == AvState.Danger ? fill : AvStyleHost.FuiColor("select", AvTheme.Accent);
        dial.Track = AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline);
        dial.FillColor = fill;
        dial.FillEnd = Color.Lerp(fill, Color.white, 0.25f);
        dial.SetVerticesDirty();
    }
}
