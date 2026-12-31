using System;
using System.Collections.Generic;
using Cysharp.Text;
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

/// <summary>
/// Base for the drawn parts of the Weather page and weather console: background frame, themed text labels, and vector art
/// that redraws when resized or restyled.
/// </summary>
internal abstract class EnvPart : AvPart
{
    protected const float Pad = 12f;
    private readonly AvFrame frame;
    private readonly string role;
    private readonly bool bordered;
    private readonly List<KeyValuePair<TMP_Text, string>> tints = new List<KeyValuePair<TMP_Text, string>>(16);
    private Action<EnvDraw> drawArt;
    protected AvVector Art;
    protected float PlacedW, PlacedH;

    protected EnvPart(RectTransform parent, string name, string surfaceRole = "surface", bool bordered = false)
    {
        Rect = AvLay.Child(parent, name);
        if (surfaceRole == null) return;
        role = surfaceRole;
        this.bordered = bordered;
        frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, bordered ? 1f : 0f);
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
        {
            frame.Paint(role == "surface-sunken" ? AvStyleHost.FuiColor(role, AvTheme.Ground) : Color.clear, Color.clear);
            frame.SetBottomBar(bordered ? 1f : 0f, AvInk.Hairline.WithAlpha(0.34f));
        }
        for (int i = 0; i < tints.Count; i++)
            if (tints[i].Value.Length > 0) tints[i].Key.color = AvStyleHost.FuiColor(tints[i].Value, AvInk.Ink);
        OnRestyle();
        Redraw();
    }
}

/// <summary>
/// The FLIGHT CATEGORY card at the top of the Weather page: VFR to LIFR rating, ceiling and visibility line, and active
/// hazards such as icing, wind shear or fog.
/// </summary>
internal sealed class EnvFlightCatCard : EnvPart
{
    private static readonly string[] HazardNames =
        { MfdStrings.Weather.Gusts, MfdStrings.Weather.Icing, MfdStrings.Weather.Shear, MfdStrings.Weather.Lightning, MfdStrings.Weather.Fog };
    private readonly TMP_Text key, category, ceiling, hazards;
    private readonly MfdPlateArt sky;
    private AvState categoryState, hazardState;
    private int shownHazards = -1;
    private ulong hazardsHash;

    public EnvFlightCatCard(RectTransform parent) : base(parent, "FlightCategoryCard")
    {
        sky = AvLay.Child(Rect, "Cloud cover").gameObject.AddComponent<MfdPlateArt>();
        MfdPlates.Apply(sky, MfdPlate.Cloud);
        key = Txt("Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink-dim");
        AvBind.Text(key, MfdStrings.Weather.FlightCategory);
        category = Txt("Category", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, fit: true);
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
            using (var sb = ZString.CreateStringBuilder())
            {
                if (mask == 0)
                {
                    sb.Append(MfdStrings.Weather.NoActiveHazards);
                }
                else
                {
                    bool any = false;
                    for (int i = 0; i < HazardNames.Length; i++)
                    {
                        if ((mask & (1 << i)) == 0) continue;
                        if (any) sb.Append("  ·  ");
                        sb.Append(HazardNames[i]);
                        any = true;
                    }
                }
                AvZString.Set(hazards, sb.AsArraySegment(), ref hazardsHash);
            }
            hazardState = lightning ? AvState.Danger : mask == 0 ? AvState.Inert : AvState.Caution;
        }
        ApplyInk();
    }

    public override float Measure(float width) => width < 310f ? 116f : 100f;

    protected override void Layout(float w, float h)
    {
        float imageW = w >= 390f && AvConsoleLook.Art && sky.texture != null ? h : 0f;
        sky.enabled = imageW > 0f;
        if (sky.enabled) AvLay.Place(sky.rectTransform, w - imageW, 6f, imageW - 6f, h - 12f);
        float textW = Mathf.Max(40f, w - 2f * Pad - imageW);
        AvLay.Place(key, Pad, 8f, textW, 17f);
        AvLay.Place(category, Pad, 24f, 86f, 38f);
        AvLay.Place(ceiling, Pad + 95f, 23f, Mathf.Max(55f, textW - 95f), 41f);
        AvLay.Place(hazards, Pad, 64f, textW, h - 68f);
    }

    private void ApplyInk()
    {
        AvBind.Color(category, categoryState == AvState.Inert ? AvInk.Dim : AvInk.State(categoryState));
        AvBind.Color(hazards, hazardState == AvState.Inert ? AvInk.Dim : AvInk.State(hazardState));
    }

    protected override void OnRestyle()
    {
        sky.color = MfdPlates.Tint(background: true);
        ApplyInk();
    }
}

/// <summary>
/// A single-value tile on the Weather page, used for visibility, rain, wind, sun, moon and air density; can show a fill bar
/// or a small wind compass rose.
/// </summary>
internal sealed class EnvKvTile : EnvPart
{
    private const float RoseSize = 42f, RoseReserve = 46f;
    private readonly bool hasBar, hasWindRose, kpiStyle, compact;
    private readonly TMP_Text headerIcon, key, val, unit, sub;
    private readonly AvGaugeGraphic ledGauge;
    private float frac, gaugeFrac = -1f;
    private AvState state = AvState.Ready, gaugeState = (AvState)(-1);
    private int windFromDeg, gaugeGen = -1;
    private bool windRoseDrawn;

    public EnvKvTile(RectTransform parent, string title, bool hasBar, AvIcon icon = AvIcon.None, bool windRose = false, bool kpiStyle = false, bool compact = false)
        : base(parent, "Kv " + title, "surface", bordered: true)
    {
        this.hasBar = hasBar;
        hasWindRose = windRose;
        this.kpiStyle = kpiStyle;
        this.compact = compact;
        if (hasWindRose) MakeArt(PaintWindRose, 80);
        else MakeArt(null, 4);
        if (icon != AvIcon.None)
            headerIcon = AvIcons.Make(Rect, icon, kpiStyle ? 18f : 12f, Color.white);
        key = Txt("Key", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-muted");
        AvText.Set(key, title);
        val = Txt("Val", compact ? AvTextRole.DataStrong : AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        AvText.Fit(val, false);
        unit = Txt("Unit", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim");
        AvText.Fit(unit, false);
        sub = Txt("Sub", compact ? AvTextRole.Micro : AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);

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

    public override float Measure(float width) => compact ? 60f : 74f;

    protected override void Layout(float w, float h)
    {
        float pad = compact ? 8f : Pad;
        float inner = Mathf.Max(20f, w - 2f * pad - (hasWindRose ? RoseReserve : 0f));
        if (headerIcon != null && kpiStyle)
        {
            AvLay.Place(key, pad, 8f, Mathf.Max(16f, inner - 22f), 14f);
            AvLay.Place(headerIcon, w - pad - 18f, 7f, 18f, 18f);
        }
        else if (headerIcon != null)
        {
            float ky = compact ? 5f : 10f;
            AvLay.Place(headerIcon, pad, ky + 1f, 12f, 12f);
            AvLay.Place(key, pad + 16f, ky, Mathf.Max(16f, inner - 16f), 14f);
        }
        else
        {
            AvLay.Place(key, pad, compact ? 5f : kpiStyle ? 8f : 10f, inner, 14f);
        }
        ArrangeVal();
        if (hasBar)
        {
            if (kpiStyle) AvLay.Place(sub, pad, 48f, inner, 14f);
            AvLay.Place((RectTransform)ledGauge.transform, pad, h - 9f, inner, 4f);
        }
        else
        {
            AvLay.Place(sub, pad, compact ? 41f : 50f, inner, compact ? 14f : 16f);
        }
    }

    private void ArrangeVal()
    {
        float pad = compact ? 8f : Pad;
        float inner = Mathf.Max(20f, PlacedW - 2f * pad - (hasWindRose ? RoseReserve : 0f));
        float gap = unit.text == "%" ? 2f : 5f;
        float uw = unit.text.Length > 0 ? Mathf.Min(inner * 0.45f, AvText.Width(unit) + 4f) : 0f;
        float vw = Mathf.Min(inner - uw - (kpiStyle && headerIcon != null && uw <= 0f ? 22f : 0f), AvText.Width(val) + gap);
        float vy = compact ? 21f : kpiStyle ? 22f : 25f;
        float vh = compact ? 18f : 26f;
        AvLay.Place(val, pad, vy, Mathf.Max(12f, vw), vh);
        unit.gameObject.SetActive(uw > 0f);
        if (uw > 0f) AvLay.Place(unit, pad + vw, compact ? vy + 2f : vy + 6f, uw, compact ? 15f : 18f);
    }

    protected override void OnRestyle() => ApplyColors();

    private void ApplyColors()
    {
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color stColor = state == AvState.Inert ? AvInk.Muted : AvInk.State(state);
        if (ledGauge != null)
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gaugeGen != gen || gaugeState != state || !Mathf.Approximately(gaugeFrac, frac))
            {
                gaugeGen = gen;
                gaugeState = state;
                gaugeFrac = frac;
                ledGauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                ledGauge.FillColor = ledGauge.FillEnd = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
                ledGauge.SetVerticesDirty();
            }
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

/// <summary>
/// The LOW, MODERATE, HIGH scale under Storm risk on the Weather page; fills to the risk percentage and owns the limits
/// between the three steps.
/// </summary>
internal sealed class EnvStormRiskBar : AvPart
{
    private static readonly string[] Words = { "Low", "Moderate", "High" };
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
    public AvState State = AvState.Info;
}

/// <summary>
/// The Cloud profile chart on the Weather page: a side view of cloud base and top with your camera's altitude, so you see
/// whether you are below, in or above cloud.
/// </summary>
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
    private ulong topHash, baseHash, camHash;
    private readonly ulong[] tickHash = new ulong[MaxTicks];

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

        var sb = ZString.CreateStringBuilder();
        try
        {
            sb.Append("Top ");
            WeatherZText.AppendFixed(ref sb, data.Top / 1000f, 1);
            sb.Append(" km");
            AvZString.SetAndClear(topLabel, ref sb, ref topHash);

            WeatherZText.AppendTemplateFixed(ref sb, MfdStrings.Weather.BaseKmText, "Base {0} km", data.Base / 1000f, 1);
            AvZString.SetAndClear(baseLabel, ref sb, ref baseHash);

            if (data.HasCamera)
                WeatherZText.AppendTemplateFixed(ref sb, MfdStrings.Weather.YouMText, "You {0} m", data.CameraAlt, 0);
            AvZString.SetAndClear(camLabel, ref sb, ref camHash);

            AvText.Set(empty, data.HasCamera ? "" : MfdStrings.Weather.CameraUnavailable);
            for (int i = 0; i < MaxTicks; i++)
            {
                if (i < tickCount)
                {
                    float km = tickAlt[i] / 1000f;
                    int dec = Mathf.Abs(km - Mathf.Round(km)) < 0.05f ? 0 : 1;
                    WeatherZText.AppendFixed(ref sb, km, dec);
                    if (i == 0) sb.Append(" km");
                }
                AvZString.SetAndClear(ticks[i], ref sb, ref tickHash[i]);
                AvBind.Active(ticks[i], i < tickCount);
            }
        }
        finally
        {
            sb.Dispose();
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
        using (var sb = ZString.CreateStringBuilder())
        {
            sb.Append(h, "00");
            sb.Append(':');
            sb.Append(m, "00");
            return sb.ToString();
        }
    }
}

internal static class WeatherZText
{
    public static void AppendFixed(ref Utf16ValueStringBuilder sb, double value, int decimals)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            sb.Append("--");
            return;
        }
        int d = decimals < 0 ? 0 : decimals > 3 ? 3 : decimals;
        double scale = 1.0;
        long divisor = 1;
        for (int i = 0; i < d; i++) { scale *= 10.0; divisor *= 10; }
        double scaled = System.Math.Round(System.Math.Abs(value) * scale, MidpointRounding.AwayFromZero);
        if (scaled > 9e14) scaled = 9e14;
        long total = (long)scaled;
        if (total != 0 && value < 0.0) sb.Append('-');
        long whole = total / divisor;
        long frac = total % divisor;
        sb.Append(whole);
        if (d > 0)
        {
            sb.Append('.');
            for (long p = divisor / 10; p >= 1; p /= 10)
                sb.Append((char)('0' + ((frac / p) % 10)));
        }
    }

    public static void AppendPercentWhole(ref Utf16ValueStringBuilder sb, float ratio)
    {
        if (float.IsNaN(ratio) || float.IsInfinity(ratio))
        {
            sb.Append('\u2014');
            return;
        }
        float clamped = ratio < 0f ? 0f : ratio > 1f ? 1f : ratio;
        sb.Append((int)System.Math.Round(clamped * 100f, MidpointRounding.AwayFromZero));
        sb.Append('%');
    }

    public static void AppendUpper(ref Utf16ValueStringBuilder sb, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        sb.EnsureCapacity(value.Length);
        for (int i = 0; i < value.Length; i++)
            sb.Append(char.ToUpperInvariant(value[i]));
    }

    public static void AppendTemplateFixed(ref Utf16ValueStringBuilder sb, string template, string fallback, double value, int decimals)
    {
        string fmt = string.IsNullOrEmpty(template) ? fallback : template;
        int slot = fmt.IndexOf("{0}", StringComparison.Ordinal);
        if (slot >= 0)
        {
            sb.Append(fmt, 0, slot);
            AppendFixed(ref sb, value, decimals);
            sb.Append(fmt, slot + 3, fmt.Length - (slot + 3));
        }
        else sb.Append(fmt);
    }

    public static void AppendTemplatePercentWhole(ref Utf16ValueStringBuilder sb, string template, string fallback, float ratio)
    {
        string fmt = string.IsNullOrEmpty(template) ? fallback : template;
        int slot = fmt.IndexOf("{0}", StringComparison.Ordinal);
        if (slot >= 0)
        {
            sb.Append(fmt, 0, slot);
            AppendPercentWhole(ref sb, ratio);
            sb.Append(fmt, slot + 3, fmt.Length - (slot + 3));
        }
        else sb.Append(fmt);
    }

    public static void AppendTemplateBaseKm(ref Utf16ValueStringBuilder sb, string template, string fallback, float metres)
    {
        string fmt = string.IsNullOrEmpty(template) ? fallback : template;
        int slot = fmt.IndexOf("{0}", StringComparison.Ordinal);
        if (slot >= 0)
        {
            sb.Append(fmt, 0, slot);
            AppendFixed(ref sb, metres / 1000f, 1);
            sb.Append(" KM");
            sb.Append(fmt, slot + 3, fmt.Length - (slot + 3));
        }
        else sb.Append(fmt);
    }

    public static void AppendTemplateUpper(ref Utf16ValueStringBuilder sb, string template, string fallback, string value)
    {
        string fmt = string.IsNullOrEmpty(template) ? fallback : template;
        int slot = fmt.IndexOf("{0}", StringComparison.Ordinal);
        if (slot >= 0)
        {
            sb.Append(fmt, 0, slot);
            AppendUpper(ref sb, value);
            sb.Append(fmt, slot + 3, fmt.Length - (slot + 3));
        }
        else sb.Append(fmt);
    }

    public static void AppendKmCardinal(ref Utf16ValueStringBuilder sb, string template, float km, string cardinal)
    {
        string fmt = string.IsNullOrEmpty(template) ? "{0} KM {1}" : template;
        for (int i = 0; i < fmt.Length; i++)
        {
            if (fmt[i] == '{' && i + 2 < fmt.Length && fmt[i + 2] == '}')
            {
                if (fmt[i + 1] == '0')
                {
                    AppendFixed(ref sb, km, 0);
                    i += 2;
                    continue;
                }
                if (fmt[i + 1] == '1')
                {
                    sb.Append(cardinal);
                    i += 2;
                    continue;
                }
            }
            sb.Append(fmt[i]);
        }
    }
}

/// <summary>
/// Line drawings for weather symbols: sun, cloud outline, raindrops, snowflakes and lightning bolt, and the right
/// combination for each kind of weather.
/// </summary>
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

/// <summary>
/// The row of forecast cells under Outlook on the Weather page, each with minutes from now, a weather symbol, a word and
/// the chance of rain or snow.
/// </summary>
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
    private readonly string[] lastTime, lastWord;
    private readonly int[] lastPrecipPct;
    private readonly ulong[] precipHash;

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
        lastRegime = new WeatherRegimeType[cells]; lastTime = new string[cells]; lastWord = new string[cells];
        lastPrecipPct = new int[cells]; precipHash = new ulong[cells];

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
        int nextPrecipPct = float.IsNaN(rainProbability)
            ? -1
            : (int)System.Math.Round((double)Mathf.Clamp01(rainProbability) * 100.0, MidpointRounding.AwayFromZero);
        if (cellSeen[i] && lastNow[i] == isNow && lastRegime[i] == regime &&
            state[i] == s && lastShowGlyph[i] == showGlyph && lastSnow[i] == snow &&
            lastPrecipPct[i] == nextPrecipPct &&
            string.Equals(lastTime[i], nextTime, StringComparison.Ordinal) &&
            string.Equals(lastWord[i], nextWord, StringComparison.Ordinal))
            return;

        cellSeen[i] = true;
        lastNow[i] = isNow;
        lastRegime[i] = regime;
        lastShowGlyph[i] = showGlyph;
        lastSnow[i] = snow;
        lastTime[i] = nextTime;
        lastWord[i] = nextWord;
        lastPrecipPct[i] = nextPrecipPct;

        AvText.Set(time[i], nextTime);
        AvText.Set(word[i], nextWord);
        using (var sb = ZString.CreateStringBuilder())
        {
            if (nextPrecipPct < 0) sb.Append("--%");
            else
            {
                sb.Append(nextPrecipPct);
                sb.Append('%');
            }
            AvZString.Set(precipText[i], sb.AsArraySegment(), ref precipHash[i]);
        }
        AvBind.Active(glyph[i].Rect, showGlyph);
        glyph[i].SetKind(regime, snow);
        state[i] = s;
        Tint(i);
    }

    private void Tint(int i)
    {
        AvRowChrome.Flat(cards[i], lastNow[i]);
        time[i].color = lastNow[i] ? AvInk.Ink : AvInk.Dim;
        bool alarm = state[i] == AvState.Caution || state[i] == AvState.Danger;
        Color c = alarm ? AvInk.State(state[i]) : lastNow[i] ? AvInk.Ink : AvInk.Dim;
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

internal sealed class EnvCameraAirStrip : EnvPart
{
    private const float H = 34f;
    private readonly TMP_Text label, temp;
    private AvState state = AvState.Info;

    public EnvCameraAirStrip(RectTransform parent) : base(parent, "CameraAirStrip", "surface")
    {
        label = Txt("Label", AvTextRole.Head, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        temp = Txt("Temp", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink", false, true);
        Restyle();
    }

    public void Set(string text, string temperature, AvState st)
    {
        AvText.Set(label, text ?? string.Empty);
        AvText.Set(temp, temperature ?? string.Empty);
        if (state != st)
        {
            state = st;
            ApplyColors();
        }
    }

    public override float Measure(float width) => H;

    protected override void Layout(float w, float h)
    {
        float tempW = 58f;
        float labelW = Mathf.Max(60f, w - 2f * Pad - tempW - 8f);
        AvLay.Place(label, Pad, 0f, labelW, h);
        AvLay.Place(temp, w - Pad - tempW, 0f, tempW, h);
    }

    protected override void OnRestyle() => ApplyColors();

    private void ApplyColors()
    {
        label.color = AvInk.Ink;
        temp.color = state == AvState.Caution || state == AvState.Danger ? AvInk.State(state) : AvInk.Ink;
    }
}
