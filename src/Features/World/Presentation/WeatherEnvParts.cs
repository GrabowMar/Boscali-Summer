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
    private readonly string cardClass;
    private readonly List<KeyValuePair<TMP_Text, string>> tints = new List<KeyValuePair<TMP_Text, string>>(16);
    private Action<EnvDraw> drawArt;
    private AvHelpTip helpTip;
    protected AvVector Art;
    protected float PlacedW, PlacedH;

    protected EnvPart(RectTransform parent, string name, string cardVariant = "inert", bool hasBrackets = false)
    {
        Rect = AvLay.Child(parent, name);
        if (cardVariant == null) return;
        cardClass = "card " + cardVariant;
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(8f));
        AvLay.Fill(frame.rectTransform);
        frame.Bracket = hasBrackets ? 8f : 0f;
    }

    protected AvVector MakeArt(Action<EnvDraw> draw, int capacity = 64)
    {
        drawArt = draw;
        Art = AvVector.Create(Rect, "Art", capacity);
        return Art;
    }

    protected TMP_Text Txt(string name, AvTextRole role, TextAlignmentOptions align, string ink = "ink",
        bool wrap = false, bool fit = false)
    {
        TMP_Text t = AvText.Make(Rect, name, role, "", align, wrap);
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

    public void SetHelp(string text)
    {
        if (Art == null) return;
        string next = text ?? "";
        if (helpTip != null && string.Equals(helpTip.Text, next, StringComparison.Ordinal)) return;
        bool hasHelp = next.Length > 0;
        if (Art.raycastTarget != hasHelp) Art.raycastTarget = hasHelp;
        if (helpTip == null) helpTip = AvHelpTip.Attach(Art.gameObject, next);
        else helpTip.Text = next;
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
            frame.PaintCard(cardClass, AvTheme.Surface, AvTheme.Hairline);
            Color bracket = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            if (frame.BracketColor != bracket)
            {
                frame.BracketColor = bracket;
                frame.SetVerticesDirty();
            }
        }
        for (int i = 0; i < tints.Count; i++)
            if (tints[i].Value.Length > 0) tints[i].Key.color = AvStyleHost.FuiColor(tints[i].Value, AvInk.Ink);
        OnRestyle();
        Redraw();
    }
}

internal sealed class EnvSky
{
    public string Code = "", Word = "", Category = "", Metar = "";
    public WeatherRegimeType Regime;
    public bool Snow;
    public float Cover;
    public AvState State = AvState.Info, CategoryState = AvState.Info;
}

internal sealed class EnvConditionCard : EnvPart
{
    private readonly TMP_Text code, word, cover, catKey, catValue;
    private readonly WeatherGlyph glyph;
    private readonly Image rail, divider;
    private float coverFrac;
    private AvState state = AvState.Info, catState = AvState.Info;

    public EnvConditionCard(RectTransform parent) : base(parent, "Condition card", "raised", true)
    {
        MakeArt(Paint, 8);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        divider = AvLay.Solid(Rect, "Divider", Color.clear);
        code = Txt("Code", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        glyph = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 44f, 44f));
        word = Txt("Word", AvTextRole.Title, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        cover = Txt("Cover", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim");
        catKey = Txt("CatKey", AvTextRole.Micro, TextAlignmentOptions.MidlineRight, "key");
        catKey.text = "FLT CAT";
        catValue = Txt("CatValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink", false, true);
        Restyle();
    }

    public void Set(EnvSky d)
    {
        AvText.Set(code, d.Code);
        AvText.Set(word, (d.State == AvState.Caution || d.State == AvState.Danger ? AvStates.Glyph(d.State) : "") + d.Word);
        AvText.Set(cover, d.Metar.Length > 0 ? d.Metar : AvNum.Percent(d.Cover) + " COVER");
        AvText.Set(catValue, (d.CategoryState == AvState.Caution || d.CategoryState == AvState.Danger ? AvStates.Glyph(d.CategoryState) : "") + d.Category);
        glyph.SetKind(d.Regime, d.Snow);
        coverFrac = Mathf.Clamp01(d.Cover);
        state = d.State; catState = d.CategoryState;
        Tint();
        Redraw();
    }

    public override float Measure(float width) => 68f;

    protected override void Layout(float w, float h)
    {
        AvLay.Place(rail.rectTransform, 0f, 0f, 3f, h);
        AvLay.Place(glyph.Rect, Pad + 4f, 12f, 44f, 44f);
        AvLay.Place(code, Pad + 58f, 12f, Mathf.Max(1f, 64f), 44f);
        float wx = Pad + 128f, catW = 84f, ww = w - wx - catW - Pad;
        AvLay.Place(word, wx, 12f, Mathf.Max(1f, ww), 26f);
        AvLay.Place(cover, wx, 40f, Mathf.Max(1f, ww), 16f);
        AvLay.Place(catKey, w - Pad - catW, 14f, Mathf.Max(1f, catW), 15f);
        AvLay.Place(catValue, w - Pad - catW, 30f, Mathf.Max(1f, catW), 20f);
        AvLay.Place(divider.rectTransform, Pad, 66f, w - 2f * Pad, 1f);
    }

    private void Paint(EnvDraw c)
    {
        float wx = Pad + 128f, catW = 84f, bw = PlacedW - wx - catW - Pad;
        if (bw <= 0f) return;
        c.Bar(wx, 58f, bw, 4f, coverFrac, EnvDraw.Track(), EnvDraw.StateColor(state));
    }

    private void Tint()
    {
        bool alarm = state == AvState.Caution || state == AvState.Danger;
        Color s = AvInk.State(state);
        rail.color = s;
        Color ink = alarm ? s : AvInk.Ink;
        glyph.SetColor(ink);
        word.color = ink;
        code.color = ink;
        bool catAlarm = catState == AvState.Caution || catState == AvState.Danger;
        catValue.color = catAlarm ? AvInk.State(catState) : AvInk.Ink;
        divider.color = AvInk.Hairline.WithAlpha(0.9f);
    }

    protected override void OnRestyle() => Tint();
}

internal sealed class EnvProfileData
{
    public float Base, Top, CameraAlt;
    public bool HasCamera;
    public AvState State = AvState.Info;
    public string Status = "";
}

internal sealed class EnvProfile : EnvPart
{
    private const float PlotX = 50f, LabelW = 122f, PlotTop = 14f, Height = 104f, BottomMargin = 14f;
    private const int MaxTicks = 7;
    private readonly TMP_Text[] ticks = new TMP_Text[MaxTicks];
    private readonly TMP_Text topLabel, baseLabel, camLabel, empty, status;
    private float plotBottom = Height - BottomMargin;
    private EnvProfileData d = new EnvProfileData();
    private float minAlt, maxAlt;
    private int tickCount;
    private readonly float[] tickAlt = new float[MaxTicks];

    public EnvProfile(RectTransform parent) : base(parent, "Vertical profile")
    {
        MakeArt(Paint, 128);
        for (int i = 0; i < MaxTicks; i++)
            ticks[i] = Txt("Tick" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink-muted");
        topLabel = Txt("Top", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        baseLabel = Txt("Base", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        camLabel = Txt("Cam", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        empty = Txt("NoCam", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim");
        status = Txt("Status", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        Restyle();
    }

    public void Set(EnvProfileData data)
    {
        d = data;
        minAlt = data.HasCamera ? Mathf.Min(0f, data.CameraAlt - 150f) : 0f;
        float need = Mathf.Max(data.Top * 1.08f, data.HasCamera ? data.CameraAlt + 400f : 0f, 1500f);
        float step = need > 9000f ? 2500f : need > 4500f ? 1000f : 500f;
        maxAlt = Mathf.Ceil(need / step) * step;
        float tickStep = (maxAlt - minAlt) / 4f > 1250f ? 2500f : (maxAlt - minAlt) / 4f > 600f ? 1000f : 500f;
        tickCount = 0;
        for (float a = Mathf.Ceil(minAlt / tickStep) * tickStep; a <= maxAlt + 0.1f && tickCount < MaxTicks; a += tickStep)
            tickAlt[tickCount++] = a;

        AvText.Set(topLabel, "TOP " + AvNum.Fixed(data.Top, 0) + " M");
        AvText.Set(baseLabel, "BASE " + AvNum.Fixed(data.Base, 0) + " M");
        AvText.Set(camLabel, data.HasCamera ? "CAM " + AvNum.Signed(data.CameraAlt, 0) + " M" : "");
        AvText.Set(empty, data.HasCamera ? "" : "CAMERA UNAVAILABLE");
        bool alarm = data.State == AvState.Caution || data.State == AvState.Danger;
        AvText.Set(status, data.HasCamera ? (alarm ? AvStates.Glyph(data.State) : "") + data.Status : "");
        for (int i = 0; i < MaxTicks; i++)
        {
            AvText.Set(ticks[i], i < tickCount ? AvNum.Fixed(tickAlt[i], 0) : "");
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
        AvLay.Place(status, PlotX + 6f, 0f, Mathf.Max(1f, w - PlotX - LabelW - 12f), 14f);
        for (int i = 0; i < tickCount; i++) AvLay.Place(ticks[i], 2f, Y(tickAlt[i]) - 8f, Mathf.Max(1f, PlotX - 8f), 16f);

        float x = w - LabelW + 10f, lw = LabelW - Pad - 6f;
        float yTop = Y(d.Top), yBase = Y(d.Base), yCam = d.HasCamera ? Y(d.CameraAlt) : -100f;
        float[] want = { yTop, yBase, yCam };
        TMP_Text[] who = { topLabel, baseLabel, camLabel };
        int[] order = { 0, 1, 2 };
        Array.Sort(order, (a, b) => want[a].CompareTo(want[b]));
        float last = PlotTop - 8f - 17f;
        for (int k = 0; k < 3; k++)
        {
            int i = order[k];
            if (i == 2 && !d.HasCamera) continue;
            float y = Mathf.Max(want[i] - 8f, last + 17f);
            y = Mathf.Min(y, plotBottom - 8f - (2 - k) * 17f);
            AvLay.Place(who[i], x, y, Mathf.Max(1f, lw), 16f);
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
        Color grid = AvInk.Hairline.WithAlpha(0.8f);
        for (int i = 0; i < tickCount; i++) c.Line(x0, Y(tickAlt[i]), x1, Y(tickAlt[i]), 1f, grid);
        c.Line(x0, PlotTop - 4f, x0, plotBottom + 4f, 1f, AvInk.Frame);

        float yTop = Y(d.Top), yBase = Y(d.Base);
        Color cloud = AvInk.Dim;
        c.QuadV(x0 + 1f, yTop, x1 - x0 - 1f, Mathf.Max(2f, yBase - yTop), cloud.WithAlpha(0.10f), cloud.WithAlpha(0.34f));
        for (float x = x0 + 8f; x < x1 - 2f; x += 12f)
            c.Line(x, yTop + 3f, x, Mathf.Max(yTop + 3f, yBase - 3f), 1f, cloud.WithAlpha(0.10f));
        c.Line(x0, yTop, x1, yTop, 1.5f, cloud.WithAlpha(0.85f));
        c.Line(x0, yBase, x1, yBase, 1.5f, cloud.WithAlpha(0.85f));

        c.Line(x1, yTop, x1 + 6f, yTop, 1f, cloud.WithAlpha(0.6f));
        c.Line(x1, yBase, x1 + 6f, yBase, 1f, cloud.WithAlpha(0.6f));

        if (!d.HasCamera) return;
        Color s = EnvDraw.StateColor(d.State);
        float yc = Y(d.CameraAlt);
        c.Dashed(x0, yc, x1 - 16f, yc, 1.5f, 5f, 4f, s);
        float mx = x1 - 8f;
        c.Tri(mx - 8f, yc, mx + 6f, yc - 6f, mx + 6f, yc + 6f, s);
        c.Line(x1, yc, x1 + 6f, yc, 1f, s.WithAlpha(0.8f));
    }

    private void Tint()
    {
        Color s = EnvDraw.StateColor(d.State);
        camLabel.color = s;
        status.color = d.State == AvState.Caution || d.State == AvState.Danger ? s : AvInk.Dim;
    }

    protected override void OnRestyle() => Tint();
}

internal sealed class EnvSun
{
    public float Elevation, Azimuth, TimeOfDay, Sunrise, Sunset;
    public bool PolarDay, PolarNight;
    public string Light = "", Event = "";
    public AvState LightState = AvState.Info;
}

internal sealed class EnvSunCard : EnvPart
{
    private const float ArcW = 262f, DiagramH = 104f;
    private readonly TMP_Text elevKey, elev, azimuth, light, riseText, setText, evt;
    private EnvSun d = new EnvSun();

    public EnvSunCard(RectTransform parent) : base(parent, "Sun card")
    {
        MakeArt(Paint, 64);
        elevKey = Txt("ElevKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "key");
        elevKey.text = "SUN ELEVATION";
        elev = Txt("Elev", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        azimuth = Txt("Az", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        light = Txt("Light", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        riseText = Txt("Rise", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim");
        setText = Txt("Set", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink-dim");
        evt = Txt("Event", AvTextRole.ProseSmall, TextAlignmentOptions.TopLeft, "ink-dim", true);
        Restyle();
    }

    public static string Hhmm(float hour)
    {
        hour = ((hour % 24f) + 24f) % 24f;
        int h = (int)hour;
        int m = Mathf.Min(59, (int)((hour - h) * 60f));
        return AvNum.Fixed(h, 0).PadLeft(2, '0') + ":" + AvNum.Fixed(m, 0).PadLeft(2, '0');
    }

    public void Set(EnvSun data)
    {
        d = data;
        AvText.Set(elev, AvNum.Signed(data.Elevation, 1) + "°");
        AvText.Set(azimuth, "AZ " + AvNum.Fixed(data.Azimuth, 0).PadLeft(3, '0') + "°   T " + AvNum.Fixed(data.TimeOfDay, 1) + "H");
        AvText.Set(light, AvStates.Glyph(data.LightState) + data.Light);
        bool polar = data.PolarDay || data.PolarNight;
        AvText.Set(riseText, polar ? "" : "RISE " + Hhmm(data.Sunrise));
        AvText.Set(setText, polar ? "" : "SET " + Hhmm(data.Sunset));
        bool evChanged = evt.text != (data.Event ?? "");
        AvText.Set(evt, data.Event);
        light.color = data.LightState == AvState.Caution || data.LightState == AvState.Danger
            ? AvInk.State(data.LightState) : AvInk.Ink;
        Redraw();
        if (evChanged) Changed();
        if (PlacedW > 0f) Layout(PlacedW, Measure(PlacedW));
    }

    private float EventH(float width) => evt.text.Length == 0 ? 0f : AvText.Height(evt, width - 2f * Pad);

    public override float Measure(float width)
    {
        float e = EventH(width);
        return DiagramH + (e > 0f ? e + 8f : 0f) + 6f;
    }

    protected override void Layout(float w, float h)
    {
        float rx = ArcW + 16f, rw = w - rx - Pad;
        AvLay.Place(elevKey, rx, 10f, Mathf.Max(1f, rw), 15f);
        AvLay.Place(elev, rx, 25f, Mathf.Max(1f, rw), 32f);
        AvLay.Place(azimuth, rx, 59f, Mathf.Max(1f, rw), 16f);
        AvLay.Place(light, rx, 76f, Mathf.Max(1f, rw), 16f);
        AvLay.Place(riseText, Pad, 84f, Mathf.Max(1f, 118f), 16f);
        AvLay.Place(setText, Pad + ArcW - 118f, 84f, Mathf.Max(1f, 118f), 16f);
        float e = EventH(w);
        if (e > 0f) AvLay.Place(evt, Pad, DiagramH + 2f, Mathf.Max(1f, w - 2f * Pad), e);
        AvBind.Active(evt, e > 0f);
    }

    private void Paint(EnvDraw c)
    {
        Color dim = AvInk.Muted.WithAlpha(0.9f);
        Color track = EnvDraw.Track();
        Color day = AvInk.Key.WithAlpha(0.65f);
        Color ink = AvInk.Ink;
        float t = ((d.TimeOfDay % 24f) + 24f) % 24f;
        float cell = ArcW / 24f;
        for (int hour = 0; hour < 24; hour++)
        {
            bool daylight = d.PolarDay || (!d.PolarNight && hour + .5f >= d.Sunrise && hour + .5f < d.Sunset);
            c.Quad(Pad + hour * cell, 26f, cell - 2f, 32f, daylight ? day : track);
            c.Line(Pad + hour * cell, 62f, Pad + hour * cell, hour % 6 == 0 ? 72f : 67f, 1f, dim);
        }
        float cursor = Pad + t / 24f * ArcW;
        c.Line(cursor, 20f, cursor, 75f, 2f, ink);
        c.Quad(cursor - 3f, 17f, 6f, 4f, ink);
    }
}

internal sealed class EnvMoon
{
    public string Phase = "", Guidance = "";
    public float Lit, Glow;
    public bool Waxing = true, Moonless;
}

internal sealed class EnvMoonCard : EnvPart
{
    private const float DiagramH = 78f;
    private readonly TMP_Text key, phase, lit, glow, guidance;
    private EnvMoon d = new EnvMoon();

    public EnvMoonCard(RectTransform parent) : base(parent, "Moon card")
    {
        MakeArt(Paint, 8);
        key = Txt("Key", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "key");
        key.text = "PHASE";
        phase = Txt("Phase", AvTextRole.Title, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        lit = Txt("Lit", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink", false, true);
        glow = Txt("Glow", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        guidance = Txt("Guidance", AvTextRole.ProseSmall, TextAlignmentOptions.TopLeft, "ink-dim", true);
        Restyle();
    }

    public void Set(EnvMoon data)
    {
        d = data;
        AvText.Set(phase, data.Phase);
        AvText.Set(lit, AvNum.Percent(data.Lit) + " LIT");
        AvText.Set(glow, "MOONLIGHT " + AvNum.Percent(data.Glow) + (data.Moonless ? "  ·  LOW NATURAL LIGHT" : ""));
        bool changed = guidance.text != (data.Guidance ?? "");
        AvText.Set(guidance, data.Guidance);
        Redraw();
        if (changed) Changed();
        if (PlacedW > 0f) Layout(PlacedW, Measure(PlacedW));
    }

    private float GuideH(float width) => guidance.text.Length == 0 ? 0f : AvText.Height(guidance, width - 2f * Pad);

    public override float Measure(float width)
    {
        float g = GuideH(width);
        return DiagramH + (g > 0f ? g + 6f : 0f) + 6f;
    }

    protected override void Layout(float w, float h)
    {
        float x = Pad, rw = w - 2f * Pad;
        AvLay.Place(key, x, 8f, Mathf.Max(1f, rw), 15f);
        AvLay.Place(phase, x, 22f, Mathf.Max(1f, rw), 26f);
        AvLay.Place(lit, w - Pad - 92f, 48f, Mathf.Max(1f, 92f), 18f);
        AvLay.Place(glow, x, 48f, Mathf.Max(1f, rw - 96f), 18f);
        float g = GuideH(w);
        if (g > 0f) AvLay.Place(guidance, Pad, DiagramH + 2f, Mathf.Max(1f, w - 2f * Pad), g);
        AvBind.Active(guidance, g > 0f);
    }

    private void Paint(EnvDraw c)
    {
        float bw = PlacedW - 2f * Pad;
        if (bw > 0f) c.Bar(Pad, 71f, bw, 3f, d.Lit, EnvDraw.Track(), AvInk.Dim);
    }
}

internal sealed class EnvWind
{
    public float Kts, Turbulence;
    public int From, To;
    public string Cardinal = "", TurbWord = "", Advisory = "";
    public AvState State = AvState.Info, TurbState = AvState.Info;
}

internal sealed class EnvWindCard : EnvPart
{
    private const float DialR = 34f, DiagramH = 112f;
    private readonly TMP_Text north, speedKey, speed, bearings, turbKey, turbValue, advisory;
    private EnvWind d = new EnvWind();

    public EnvWindCard(RectTransform parent) : base(parent, "Wind card")
    {
        MakeArt(Paint, 32);
        north = Txt("North", AvTextRole.Micro, TextAlignmentOptions.Center, "key");
        north.text = "N  E  S  W  N";
        speedKey = Txt("SpeedKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "key");
        speedKey.text = "WIND";
        speed = Txt("Speed", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        bearings = Txt("Bearings", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        turbKey = Txt("TurbKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "key");
        turbKey.text = "TURBULENCE";
        turbValue = Txt("TurbValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink", false, true);
        advisory = Txt("Advisory", AvTextRole.ProseSmall, TextAlignmentOptions.TopLeft, "ink-dim", true);
        Restyle();
    }

    public void Set(EnvWind data)
    {
        d = data;
        AvText.Set(speed, AvNum.Fixed(data.Kts, 0) + " KT");
        AvText.Set(bearings, "FROM " + AvNum.Fixed(data.From, 0).PadLeft(3, '0') + "° " + data.Cardinal + "   TO " + AvNum.Fixed(data.To, 0).PadLeft(3, '0') + "°");
        AvText.Set(turbValue, AvStates.Glyph(data.TurbState) + data.TurbWord + "  " + AvNum.Fixed(data.Turbulence, 2));
        bool changed = advisory.text != "";
        AvText.Set(advisory, "");
        Tint();
        Redraw();
        if (changed) Changed();
        if (PlacedW > 0f) Layout(PlacedW, Measure(PlacedW));
    }

    private float AdvH(float width) => advisory.text.Length == 0 ? 0f : AvText.Height(advisory, width - 2f * Pad);

    public override float Measure(float width)
    {
        float a = AdvH(width);
        return DiagramH + (a > 0f ? a + 6f : 0f) + 6f;
    }

    protected override void Layout(float w, float h)
    {
        AvLay.Place(north, Pad, 8f, Mathf.Max(1f, 2f * DialR + 8f), 15f);
        float x = Pad + 2f * DialR + 24f, rw = w - x - Pad;
        AvLay.Place(speedKey, x, 8f, Mathf.Max(1f, rw), 15f);
        AvLay.Place(speed, x, 22f, Mathf.Max(1f, rw), 32f);
        AvLay.Place(bearings, x, 56f, Mathf.Max(1f, rw), 16f);
        AvLay.Place(turbKey, x, 80f, Mathf.Max(1f, rw * 0.45f), 15f);
        AvLay.Place(turbValue, x + rw * 0.45f, 78f, Mathf.Max(1f, rw * 0.55f), 18f);
        float a = AdvH(w);
        if (a > 0f) AvLay.Place(advisory, Pad, DiagramH + 2f, Mathf.Max(1f, w - 2f * Pad), a);
        AvBind.Active(advisory, a > 0f);
    }

    private void Paint(EnvDraw c)
    {
        Color ink = AvInk.Ink, dim = AvInk.Muted.WithAlpha(0.9f), track = EnvDraw.Track();
        float tapeW = 2f * DialR + 8f;
        c.Quad(Pad, 30f, tapeW, 34f, track);
        for (int i = 0; i <= 16; i++)
        {
            float at = Pad + i * tapeW / 16f;
            c.Line(at, 30f, at, i % 4 == 0 ? 41f : 36f, 1f, dim);
        }
        if (d.Kts >= 0.5f)
        {
            Color s = d.State == AvState.Caution || d.State == AvState.Danger ? AvInk.State(d.State) : ink;
            float at = Pad + Mathf.Repeat(d.From, 360f) / 360f * tapeW;
            c.Line(at, 27f, at, 70f, 2f, s);
            c.Quad(at - 3f, 68f, 6f, 4f, s);
        }
        float x = Pad + 2f * DialR + 24f, rw = PlacedW - x - Pad;
        if (rw > 0f)
            c.Bar(x, 98f, rw, 6f, Mathf.Clamp01(d.Turbulence / 0.8f), track, EnvDraw.StateColor(d.TurbState));
    }

    private void Tint()
    {
        bool alarm = d.State == AvState.Caution || d.State == AvState.Danger;
        Color ink = AvInk.Ink;
        advisory.color = alarm ? AvInk.State(d.State) : AvInk.Dim;
        bool ta = d.TurbState == AvState.Caution || d.TurbState == AvState.Danger;
        turbValue.color = ta ? AvInk.State(d.TurbState) : ink;
        speed.color = alarm ? AvInk.State(d.State) : ink;
    }

    protected override void OnRestyle() => Tint();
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

internal sealed class EnvStateRow : EnvPart
{
    public const int Sun = 1, Cloud = 2, Rain = 4, Storm = 8, Mist = 16;
    private static readonly string[] Names = { "SUN", "CLOUD", "RAIN", "STORM", "MIST" };
    private const float H = 58f;
    private readonly TMP_Text[] labels = new TMP_Text[5];
    private int mask;
    private AvState state = AvState.Info;
    private bool snow;

    public EnvStateRow(RectTransform parent) : base(parent, "State row")
    {
        MakeArt(Paint, 160);
        for (int i = 0; i < labels.Length; i++)
        {
            labels[i] = Txt("Label" + i, AvTextRole.Micro, TextAlignmentOptions.Center, "ink-dim", false, true);
            labels[i].text = Names[i];
        }
        Restyle();
    }

    public static int LitFor(WeatherRegimeType regime) => regime switch
    {
        WeatherRegimeType.Clear => Sun,
        WeatherRegimeType.Fair or WeatherRegimeType.Scattered => Sun | Cloud,
        WeatherRegimeType.RainSquall => Cloud | Rain,
        WeatherRegimeType.Storm => Rain | Storm,
        _ => Cloud,
    };

    public void SetSnow(bool value)
    {
        if (snow == value) return;
        snow = value;
        AvText.Set(labels[2], value ? "SNOW" : "RAIN");
    }

    public void Set(int litMask, AvState s)
    {
        if (litMask == mask && s == state) return;
        mask = litMask; state = s;
        Apply();
    }

    private void Apply()
    {
        bool alarm = state == AvState.Caution || state == AvState.Danger;
        Color onCol = alarm ? AvInk.State(state) : AvInk.Ink;
        Color offCol = AvInk.Dim;
        for (int i = 0; i < labels.Length; i++)
        {
            bool on = (mask & (1 << i)) != 0;
            string word = i == 2 && snow ? "SNOW" : Names[i];
            AvText.Set(labels[i], (on && alarm && i == 3 ? AvStates.Glyph(state) : "") + word);
            labels[i].color = on ? onCol : offCol;
        }
        Redraw();
    }

    public override float Measure(float width) => H;

    protected override void Layout(float w, float h)
    {
        float cw = w / labels.Length;
        for (int i = 0; i < labels.Length; i++) AvLay.Place(labels[i], i * cw + 2f, 38f, Mathf.Max(1f, cw - 4f), 16f);
    }

    protected override void OnRestyle()
    {
        if (labels[labels.Length - 1] == null) return;
        Apply();
    }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        float cw = w / labels.Length;
        bool alarm = state == AvState.Caution || state == AvState.Danger;
        Color lit = EnvDraw.StateColor(state);
        Color ink = AvInk.Ink;
        Color dim = AvInk.Dim.WithAlpha(0.6f);
        AvQuadBuffer b = c.Buffer;
        float h = c.Height;
        for (int i = 0; i < labels.Length; i++)
        {
            bool on = (mask & (1 << i)) != 0;
            float x = i * cw, cx = x + cw * 0.5f;
            Rgba col = (on ? (alarm ? lit : ink) : dim).ToRgba();
            if (on)
            {
                c.Quad(x + 3f, 3f, cw - 6f, H - 6f, lit.WithAlpha(0.14f));
                c.Quad(x + 3f, 3f, cw - 6f, 2f, lit);
            }
            switch (i)
            {
                case 0: EnvWeatherArt.Sun(b, cx, h - 22f, 6f, 9f, 13f, 1.6f, col); break;
                case 1: EnvWeatherArt.CloudFilled(b, cx, h - 22f, col); break;
                case 2:
                    EnvWeatherArt.CloudFilled(b, cx, h - 17f, col);
                    EnvWeatherArt.Drops(b, cx, h - 22f, 6f, 1.5f, -3f, -1.5f, -10f, 1.6f, col);
                    break;
                case 3:
                    EnvWeatherArt.CloudFilled(b, cx, h - 17f, col);
                    EnvWeatherArt.Bolt(b, cx, h - 22f, 1f, 1f, 1.8f, col);
                    break;
                default: EnvWeatherArt.Mist(b, cx, h - 22f, 1.8f, col); break;
            }
        }
    }
}

internal sealed class EnvOutlookStrip : EnvPart
{
    private const float H = 76f;
    private readonly int count;
    private readonly TMP_Text[] time, code;
    private readonly WeatherGlyph[] glyph;
    private readonly float[] rain;
    private readonly AvState[] state;
    private readonly bool[] cellSeen, lastNow, lastShowGlyph, lastSnow;
    private readonly WeatherRegimeType[] lastRegime;
    private readonly string[] lastTime, lastCode;
    private readonly int[] lastRainQ;
    private int nowIndex;

    public EnvOutlookStrip(RectTransform parent, int cells) : base(parent, "Outlook strip")
    {
        count = cells;
        time = new TMP_Text[cells]; code = new TMP_Text[cells];
        glyph = new WeatherGlyph[cells]; rain = new float[cells]; state = new AvState[cells];
        cellSeen = new bool[cells]; lastNow = new bool[cells]; lastShowGlyph = new bool[cells]; lastSnow = new bool[cells];
        lastRegime = new WeatherRegimeType[cells]; lastTime = new string[cells]; lastCode = new string[cells];
        lastRainQ = new int[cells];
        MakeArt(Paint, 32);
        for (int i = 0; i < cells; i++)
        {
            time[i] = Txt("Time" + i, AvTextRole.Micro, TextAlignmentOptions.Center, "ink-dim", false, true);
            code[i] = Txt("Code" + i, AvTextRole.Micro, TextAlignmentOptions.Center, "ink", false, true);
            glyph[i] = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 26f, 26f));
            state[i] = AvState.Info;
        }
        Restyle();
    }

    public void Set(int i, string timeText, bool isNow, WeatherRegimeType regime, string codeText, float rainProbability, AvState s, bool showGlyph = true, bool snow = false)
    {
        if (i < 0 || i >= count) return;
        float clampedRain = Mathf.Clamp01(rainProbability);
        int rainQ = AvBindMath.QuantizeStep(clampedRain, 0.01f);
        string nextTime = timeText ?? "";
        string nextCode = codeText ?? "";
        if (cellSeen[i] && lastNow[i] == isNow && lastRegime[i] == regime && lastRainQ[i] == rainQ &&
            state[i] == s && lastShowGlyph[i] == showGlyph && lastSnow[i] == snow &&
            string.Equals(lastTime[i], nextTime, StringComparison.Ordinal) &&
            string.Equals(lastCode[i], nextCode, StringComparison.Ordinal))
            return;

        cellSeen[i] = true;
        lastNow[i] = isNow;
        lastRegime[i] = regime;
        lastRainQ[i] = rainQ;
        lastShowGlyph[i] = showGlyph;
        lastSnow[i] = snow;
        lastTime[i] = nextTime;
        lastCode[i] = nextCode;

        AvText.Set(time[i], nextTime);
        bool alarm = s == AvState.Caution || s == AvState.Danger;
        AvText.Set(code[i], (alarm ? AvStates.Glyph(s) : "") + nextCode);
        AvBind.Active(glyph[i].Rect, showGlyph);
        glyph[i].SetKind(regime, snow);
        rain[i] = clampedRain;
        state[i] = s;
        if (isNow) nowIndex = i;
        Tint(i);
        Redraw();
    }

    private void Tint(int i)
    {
        bool alarm = state[i] == AvState.Caution || state[i] == AvState.Danger;
        Color c = alarm ? AvInk.State(state[i]) : (state[i] == AvState.Inert ? AvInk.Dim : AvInk.Ink);
        glyph[i].SetColor(c);
        code[i].color = c;
    }

    public override float Measure(float width) => H;

    protected override void Layout(float w, float h)
    {
        float cw = (w - 8f) / count;
        for (int i = 0; i < count; i++)
        {
            float x = 4f + i * cw;
            AvLay.Place(time[i], x, 5f, Mathf.Max(1f, cw), 16f);
            AvLay.Place(glyph[i].Rect, x + (cw - 26f) * 0.5f, 23f, 26f, 26f);
            AvLay.Place(code[i], x, 51f, Mathf.Max(1f, cw), 16f);
        }
    }

    protected override void OnRestyle()
    {
        if (state == null || glyph == null || glyph[count - 1] == null) return;
        for (int i = 0; i < count; i++) Tint(i);
    }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        float cw = (w - 8f) / count;
        Color track = EnvDraw.Track(), nowBg = AvInk.Ink.WithAlpha(0.08f), dim = AvInk.Dim;
        for (int i = 0; i < count; i++)
        {
            float x = 4f + i * cw;
            bool alarm = state[i] == AvState.Caution || state[i] == AvState.Danger;
            Color s = EnvDraw.StateColor(state[i]);
            if (i == nowIndex) c.Quad(x + 1f, 2f, cw - 2f, H - 4f, nowBg);
            c.Bar(x + 6f, H - 8f, cw - 12f, 3f, rain[i], track, alarm ? s : dim);
        }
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
