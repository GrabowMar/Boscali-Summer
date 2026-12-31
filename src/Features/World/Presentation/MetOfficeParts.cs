using System;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Presentation;

internal static class MetSkyFacts
{
    public static float Cover(SkyDef d, int layer) => layer switch
    {
        0 => d.HasHigh ? Mathf.Clamp01(d.Nominal.High.Cover) : 0f,
        1 => d.HasMid ? Mathf.Clamp01(d.Nominal.Mid.Cover) : 0f,
        _ => d.HasLow ? Mathf.Clamp01(Mathf.Max(d.Nominal.SheetCover, d.Nominal.CumulusCover)) : 0f,
    };

    public static float Base(SkyDef d, int layer) => layer == 0 ? d.Nominal.High.Base : layer == 1 ? d.Nominal.Mid.Base : d.Nominal.CloudBase;

    public static string Code(SkyDef d)
    {
        // A template that raises a storm structure names it in place of its cloud group.
        if ((d.Sets & Superstructures.SquallLineSet) != 0) return MfdStrings.Weather.SquallLineTile;
        if ((d.Sets & Superstructures.SupercellSet) != 0) return MfdStrings.Weather.SupercellTile;
        if ((d.Sets & Superstructures.StormEyeSet) != 0) return MfdStrings.Weather.EyewallTile;
        if ((d.Sets & Superstructures.LenticularSet) != 0) return MfdStrings.Weather.WaveTile;
        if ((d.Sets & Superstructures.FogBankSet) != 0) return MfdStrings.Weather.FogBankTile;
        for (int layer = 2; layer >= 0; layer--)
        {
            string group = MetOfficeText.LayerGroup(Cover(d, layer), Base(d, layer));
            if (group.Length > 0) return group;
        }
        return "SKC";
    }

    /// <summary>The sky pictures in the colours of the theme.</summary>
    public static SkyInk Ink()
    {
        Color dark = AvTheme.Unity(AvStyleHost.Palette.SurfaceSunken).WithAlpha(1f), light = AvInk.State(AvState.Info).WithAlpha(1f);
        return new SkyInk
        {
            Air = Color.Lerp(dark, light, 0.18f).ToRgba(), Haze = Color.Lerp(dark, light, 0.46f).ToRgba(), Cloud = AvInk.Ink.ToRgba(),
            Shade = Color.Lerp(AvInk.Ink, dark, 0.52f).ToRgba(), Rain = light.ToRgba(), Ground = AvInk.Hairline.WithAlpha(1f).ToRgba(),
        };
    }

    public static Color Tint(WeatherRegimeType cls) =>
        EnvDraw.StateColor(WeatherEnvView.RegimeState(cls));
}

internal sealed class MetSkyGallery : AvPart
{
    public const int Columns = 4, TileCount = 7;
    private readonly RectTransform[] artHost = new RectTransform[TileCount];
    private readonly AvVector[] art = new AvVector[TileCount];
    private readonly AvControl[] tile = new AvControl[TileCount];
    private readonly int[] sky = new int[TileCount];
    private int pinned = -1;
    private int count;
    private float placedTileW;
    private bool showValid, artValid, lastEnabled;
    private WeatherRegimeType lastCls, artCls;
    private int lastPinned, lastOverhead, artPinned;

    public AvControl Auto { get; }

    public MetSkyGallery(RectTransform parent, Action<int> pin, AvControl.Spec autoSpec)
    {
        Rect = AvLay.Child(parent, "Sky gallery");
        for (int i = 0; i < TileCount; i++)
        {
            int slot = i;
            sky[i] = -1;
            artHost[i] = AvLay.Child(Rect, "TileArtHost" + i);
            art[i] = AvVector.Create(artHost[i], "TileArt" + i, 900);
            tile[i] = AvControl.Make(Rect, new AvControl.Spec("", () => { if (sky[slot] >= 0) pin(sky[slot]); }));
        }
        Auto = AvControl.Make(Rect, autoSpec);
    }

    public void Show(WeatherRegimeType cls, int pinnedSky, int overheadSky, bool enabled)
    {
        bool dataChanged = !showValid || lastCls != cls || lastPinned != pinnedSky || lastOverhead != overheadSky || lastEnabled != enabled;
        if (!dataChanged) return;

        bool labelsDirty = !showValid || lastCls != cls || lastPinned != pinnedSky || lastOverhead != overheadSky;
        bool artDirty = !artValid || artCls != cls || artPinned != pinnedSky;
        showValid = true;
        lastCls = cls;
        lastPinned = pinnedSky;
        lastOverhead = overheadSky;
        lastEnabled = enabled;
        pinned = pinnedSky;

        if (labelsDirty)
        {
            int n = 0;
            for (int i = 0; i < SkyLibrary.Count && n < TileCount; i++)
            {
                if (SkyLibrary.ClassOf(i) != cls) continue;
                SkyDef d = SkyLibrary.Get(i);
                sky[n] = i;
                string flag = i == pinnedSky ? MfdStrings.Weather.PinnedTileSuffix : i == overheadSky ? MfdStrings.Weather.OverheadTileSuffix : "";
                string label = MfdStrings.Weather.SkyTile(TwoLines(d.Name), d.Number, MetSkyFacts.Code(d), flag);
                if (!string.Equals(tile[n].Label, label, StringComparison.Ordinal)) tile[n].Label = label;
                tile[n].Latched = i == pinnedSky;
                tile[n].Interactable = enabled;
                n++;
            }
            count = n;
            for (int i = 0; i < TileCount; i++)
            {
                bool active = i < count;
                if (!active) sky[i] = -1;
                AvBind.Active(tile[i], active);
                AvBind.Active(artHost[i], active);
            }
        }
        else
        {
            for (int i = 0; i < count; i++) tile[i].Interactable = enabled;
        }

        if (artDirty)
        {
            artValid = true;
            artCls = cls;
            artPinned = pinnedSky;
            PaintAll();
        }
    }

    private static string TwoLines(string name)
    {
        if (name.Length <= 16) return name;
        int best = -1;
        for (int i = 1; i < name.Length - 1; i++)
            if (name[i] == ' ' && (best < 0 || Math.Abs(i - name.Length / 2) < Math.Abs(best - name.Length / 2))) best = i;
        return best < 0 ? name : name.Substring(0, best) + "\n" + name.Substring(best + 1);
    }

    public override float Measure(float width) => MetOfficeLayout.Gallery;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float cw = AvFlowMath.ColumnWidth(s.W, Columns, MetOfficeLayout.CellGap);
        bool widthChanged = !Mathf.Approximately(placedTileW, cw);
        placedTileW = cw;
        for (int i = 0; i <= TileCount; i++)
        {
            float x = (i % Columns) * (cw + MetOfficeLayout.CellGap), y = (i / Columns) * (MetOfficeLayout.Tile + MetOfficeLayout.CellGap);
            if (i == TileCount) { AvBind.Place(Auto.Rect, x, y, cw, MetOfficeLayout.Tile); break; }
            AvBind.Place(artHost[i], x, y, cw, MetOfficeLayout.TileArt);
            AvBind.Place(tile[i].Rect, x, y + MetOfficeLayout.TileArt, cw, MetOfficeLayout.TileButton);
        }
        if (widthChanged) PaintAll();
    }

    private void PaintAll()
    {
        if (placedTileW <= 0f) return;
        for (int i = 0; i < count; i++) PaintSlot(i);
    }

    private void PaintSlot(int slot)
    {
        if (sky[slot] < 0 || placedTileW <= 0f) return;
        float w = placedTileW, h = MetOfficeLayout.TileArt;
        AvQuadBuffer buf = art[slot].Buffer;
        buf.Clear();
        var c = new EnvDraw(buf, h);
        SkyPicture.Card(buf, MetSkyFacts.Ink(), SkyLibrary.Get(sky[slot]), w, h);
        bool set = sky[slot] == pinned;
        Color edge = set ? AvInk.Key : AvInk.Hairline;
        float thick = set ? 2f : 1f;
        c.Quad(0f, 0f, w, thick, edge);
        c.Quad(0f, 0f, thick, h, edge);
        c.Quad(w - thick, 0f, thick, h, edge);
        art[slot].Commit();
    }

    public override void Restyle()
    {
        for (int i = 0; i < TileCount; i++) tile[i].Restyle();
        PaintAll();
        Auto.Restyle();
    }
}

internal sealed class MetSkyBody : EnvPart
{
    private const float HeadY = 40f, MetarY = 60f, MetarH = 22f, TileY = 87f, TileH = 56f, TileGap = 4f;
    private readonly TMP_Text code, word, whole, cover, head, metarKey, metarText;
    private readonly TMP_Text[] layerKey = new TMP_Text[3], layerBase = new TMP_Text[3], layerDetail = new TMP_Text[3];
    private readonly float[] layerCover = new float[3];
    private readonly WeatherGlyph glyph;
    private static readonly string[] LayerNames = { MfdStrings.Weather.High, MfdStrings.Weather.Mid, MfdStrings.Weather.Low };
    private AvState state = AvState.Info;
    private DirtyKey skyKey;
    private string lastSkyName, lastMetar;
    private readonly string[] lastLayerLabel = new string[3];
    private ulong codeHash, wordHash, coverHash, headHash;
    private readonly ulong[] layerBaseHash = new ulong[3], layerDetailHash = new ulong[3];

    public MetSkyBody(RectTransform parent) : base(parent, "Sky now", null)
    {
        MakeArt(Paint, 32);
        glyph = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 40f, 40f));
        code = Txt("Code", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        word = Txt("Word", AvTextRole.Title, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        cover = Txt("Cover", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink");
        whole = Txt("Whole", AvTextRole.Micro, TextAlignmentOptions.MidlineRight, "ink-muted");
        AvBind.Text(whole, MfdStrings.Weather.WholeSky);
        head = Txt("Head", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        metarKey = Txt("MetarKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "info");
        AvBind.Text(metarKey, MfdStrings.Weather.OverYou);
        metarText = Txt("Metar", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        for (int i = 0; i < 3; i++)
        {
            layerKey[i] = Txt("LayerKey" + i, AvTextRole.DataStrong, TextAlignmentOptions.MidlineLeft, "info", false, true);
            layerBase[i] = Txt("LayerBase" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink", false, true);
            layerDetail[i] = Txt("LayerDetail" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-muted", false, true);
        }
        Restyle();
    }

    public override float Measure(float width) => MetOfficeLayout.SkyCard - MetOfficeLayout.CardChrome;
    public AvState RailState => state;

    public void Set(MetOfficeModel m)
    {
        int h = HashCode.Combine(m.Captured, (int)m.Class, m.PinnedSky >= 0, m.SkyNumber, AvBindMath.QuantizeStep(m.Cover, 0.01f));
        bool strDiff = !string.Equals(lastSkyName, m.SkyName, StringComparison.Ordinal) ||
                       !string.Equals(lastMetar, m.Metar, StringComparison.Ordinal);
        for (int i = 0; i < 3; i++)
        {
            MetLayer l = m.Layers[i];
            h = HashCode.Combine(h, l.Present, AvBindMath.QuantizeStep(l.Cover, 0.01f), AvBindMath.QuantizeStep(l.BaseMetres, 10f));
            if (!string.Equals(lastLayerLabel[i], l.Label, StringComparison.Ordinal)) strDiff = true;
        }
        if (!skyKey.Changed(h) && !strDiff) return;

        lastSkyName = m.SkyName;
        lastMetar = m.Metar;
        RegimeSnapshot regime = RegimeSnapshot.FromType(m.Class);
        state = m.Captured ? WeatherEnvView.RegimeState(m.Class) : AvState.Inert;
        var sb = ZString.CreateStringBuilder();
        try
        {
            if (m.Captured)
            {
                sb.Append(AvStates.Glyph(state));
                sb.Append(regime.Code);
            }
            else sb.Append('\u2014');
            AvZString.SetAndClear(code, ref sb, ref codeHash);

            if (m.Captured) WeatherZText.AppendUpper(ref sb, regime.Name);
            else sb.Append(MfdStrings.Weather.NoSkyYet);
            AvZString.SetAndClear(word, ref sb, ref wordHash);

            if (m.Captured) WeatherZText.AppendTemplatePercentWhole(ref sb, MfdStrings.Weather.CoverOverText, "{0} cover", m.Cover);
            AvZString.SetAndClear(cover, ref sb, ref coverHash);

            if (!m.Captured)
            {
                sb.Append(MetOfficeRules.Waiting);
            }
            else
            {
                if (m.SkyNumber > 0)
                {
                    sb.Append('#');
                    sb.Append(m.SkyNumber);
                    sb.Append(' ');
                }
                WeatherZText.AppendUpper(ref sb, m.SkyName);
                sb.Append(m.PinnedSky >= 0 ? " · SET BY HOST" : " · MISSION WEATHER");
            }
            AvZString.SetAndClear(head, ref sb, ref headHash);

            AvText.Set(metarText, m.Metar.Length > 0 ? m.Metar : "—");
            glyph.SetKind(m.Class);
            for (int i = 0; i < 3; i++)
            {
                MetLayer l = m.Layers[i];
                lastLayerLabel[i] = l.Label;
                layerCover[i] = l.Present ? Mathf.Clamp01(l.Cover) : 0f;
                AvText.Set(layerKey[i], string.IsNullOrEmpty(l.Label) ? LayerNames[i] : l.Label);

                if (l.Present)
                {
                    WeatherZText.AppendFixed(ref sb, l.BaseMetres / 1000f, 1);
                    sb.Append(" KM");
                }
                else sb.Append('\u2014');
                AvZString.SetAndClear(layerBase[i], ref sb, ref layerBaseHash[i]);

                if (l.Present)
                {
                    string oktas = WeatherMetar.Oktas(l.Cover);
                    sb.Append(oktas.Length > 0 ? oktas : "CLR");
                    sb.Append(' ');
                    WeatherZText.AppendPercentWhole(ref sb, l.Cover);
                }
                else if (m.Captured)
                {
                    sb.Append(MfdStrings.Weather.ClearUpper);
                }
                AvZString.SetAndClear(layerDetail[i], ref sb, ref layerDetailHash[i]);
            }
        }
        finally
        {
            sb.Dispose();
        }
        Tint();
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        AvLay.Place(glyph.Rect, 0f, 0f, 40f, 40f);
        AvLay.Place(code, 46f, 0f, 84f, 40f);
        AvLay.Place(word, 132f, 0f, Mathf.Max(1f, w - 132f - 86f), 40f);
        AvLay.Place(whole, w - 84f, 0f, 84f, 40f);
        AvLay.Place(head, 0f, HeadY, w, 16f);
        AvLay.Place(metarKey, 8f, MetarY, 116f, MetarH);
        AvLay.Place(metarText, 128f, MetarY, Mathf.Max(1f, w - 128f - 92f), MetarH);
        AvLay.Place(cover, w - 90f, MetarY, 84f, MetarH);
        float tw = (w - 2f * TileGap) / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x = i * (tw + TileGap);
            AvLay.Place(layerKey[i], x + 7f, TileY + 5f, 40f, 18f);
            AvLay.Place(layerBase[i], x + 48f, TileY + 5f, tw - 55f, 18f);
            AvLay.Place(layerDetail[i], x + 7f, TileY + 24f, tw - 14f, 16f);
        }
    }

    private void Tint()
    {
        bool alarm = state == AvState.Caution || state == AvState.Danger;
        Color ink = alarm ? AvInk.State(state) : AvInk.Ink;
        glyph.SetColor(ink);
        word.color = ink;
        code.color = ink;
    }

    protected override void OnRestyle() { if (glyph != null) Tint(); }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        Color sunken = AvTheme.Unity(AvStyleHost.Palette.SurfaceSunken), hair = AvInk.Hairline, track = EnvDraw.Track();
        Color info = AvInk.State(AvState.Info);
        c.Quad(0f, MetarY, w, MetarH, sunken);
        c.Quad(0f, MetarY, 2f, MetarH, info);
        float tw = (w - 2f * TileGap) / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x = i * (tw + TileGap);
            c.Quad(x, TileY, tw, TileH, sunken);
            c.Quad(x, TileY, tw, 1f, hair); c.Quad(x, TileY + TileH - 1f, tw, 1f, hair);
            c.Quad(x, TileY, 1f, TileH, hair); c.Quad(x + tw - 1f, TileY, 1f, TileH, hair);
            c.Bar(x + 7f, TileY + TileH - 11f, tw - 14f, 5f, layerCover[i], track, info);
        }
    }
}

/// <summary>The wind on a compass rose with the storms around the camera, and beside it the fronts and the nearest storms in words.</summary>
internal sealed class MetWindBody : EnvPart
{
    private const int Rows = 6, Dots = 24;
    private const float Rose = MetOfficeLayout.RoseSize, TextX = Rose + 14f, RowY = 22f, RowH = 17f, GlyphW = 32f, WhereW = 72f, TopW = 78f;
    private readonly TMP_Text windText, north;
    private readonly TMP_Text[] word = new TMP_Text[Rows], where = new TMP_Text[Rows], top = new TMP_Text[Rows];
    private readonly MetFrontKind[] kind = new MetFrontKind[Rows];
    private readonly MetStorm[] storms = new MetStorm[Dots];
    private readonly int[] order = new int[MetOfficeModel.MaxFronts];
    private readonly float[] dist = new float[MetOfficeModel.MaxFronts];
    private int fronts, stormRowAt, shownStorms, stormCount, windFrom;
    private bool blowing;
    private DirtyKey key;
    private ulong windTextHash;
    private readonly ulong[] whereHash = new ulong[Rows], topHash = new ulong[Rows];

    public MetWindBody(RectTransform parent) : base(parent, "Wind and storms", null)
    {
        MakeArt(Paint, 420);
        windText = Txt("Wind", AvTextRole.DataStrong, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        north = Txt("North", AvTextRole.Micro, TextAlignmentOptions.Center, "ink");
        AvBind.Text(north, "N");
        for (int r = 0; r < Rows; r++)
        {
            word[r] = Txt("Word" + r, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
            where[r] = Txt("Where" + r, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink", false, true);
            top[r] = Txt("Top" + r, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, "ink-dim", false, true);
        }
        Restyle();
    }

    public override float Measure(float width) => RowY + Rows * RowH;

    public void Set(MetOfficeModel m)
    {
        int n = MetChartMath.NextFronts(m, order, dist);
        int h = HashCode.Combine(m.Captured, n, m.StormCount, m.WindFromDeg, AvBindMath.QuantizeStep(m.WindMps, 0.2f));
        for (int i = 0; i < n; i++) h = HashCode.Combine(h, (int)m.Fronts[order[i]].Kind, AvBindMath.QuantizeInt(dist[i]));
        for (int i = 0; i < m.StormCount && i < Dots; i++) h = HashCode.Combine(h, AvBindMath.QuantizeInt(m.Storms[i].DistKm), AvBindMath.QuantizeInt(m.Storms[i].BearingDeg));
        if (!key.Changed(h)) return;

        windFrom = m.WindFromDeg;
        blowing = m.Captured && m.WindMps >= 0.3f;
        fronts = Mathf.Min(n, Rows - 1);
        stormRowAt = Mathf.Max(1, fronts);
        stormCount = m.Captured ? Mathf.Min(m.StormCount, Dots) : 0;
        Array.Copy(m.Storms, storms, stormCount);
        shownStorms = Mathf.Min(stormCount, Rows - stormRowAt);

        var sb = ZString.CreateStringBuilder();
        try
        {
            if (m.Captured)
            {
                if (!(m.WindMps >= 0.3f) || float.IsInfinity(m.WindMps))
                {
                    sb.Append("WIND CALM");
                }
                else
                {
                    sb.Append("WIND ");
                    sb.Append(m.WindFromDeg, "000");
                    sb.Append("° · ");
                    WeatherZText.AppendFixed(ref sb, m.WindMps, 0);
                    sb.Append(" M/S ");
                    WeatherZText.AppendFixed(ref sb, m.WindMps * 1.943844f, 0);
                    sb.Append(" KT");
                }
            }
            AvZString.SetAndClear(windText, ref sb, ref windTextHash);

            for (int r = 0; r < fronts; r++)
            {
                MetFront f = m.Fronts[order[r]];
                MetChartMath.Nearest(m.CamX, m.CamZ, f, out float d, out float bearing);
                kind[r] = f.Kind;
                AvText.Set(word[r], MetOfficeText.FrontWord(f.Kind));
                AvZString.SetAndClear(where[r], ref sb, ref whereHash[r]);
                WeatherZText.AppendKmCardinal(ref sb, MfdStrings.Weather.KmText, d, WeatherWords.Cardinal(bearing));
                AvZString.SetAndClear(top[r], ref sb, ref topHash[r]);
            }
            if (fronts == 0)
            {
                AvText.Set(word[0], m.Captured ? MfdStrings.Weather.NoFrontNear : "");
                AvZString.SetAndClear(where[0], ref sb, ref whereHash[0]);
                AvZString.SetAndClear(top[0], ref sb, ref topHash[0]);
            }
            for (int r = stormRowAt; r < Rows; r++)
            {
                int i = r - stormRowAt;
                if (i < shownStorms)
                {
                    AvText.Set(word[r], MfdStrings.Weather.StormRow);
                    WeatherZText.AppendKmCardinal(ref sb, MfdStrings.Weather.KmText, storms[i].DistKm, WeatherWords.Cardinal(storms[i].BearingDeg));
                    AvZString.SetAndClear(where[r], ref sb, ref whereHash[r]);
                    WeatherZText.AppendTemplateBaseKm(ref sb, MfdStrings.Weather.TopKmText, "Top {0}", storms[i].TopMetres);
                    AvZString.SetAndClear(top[r], ref sb, ref topHash[r]);
                }
                else
                {
                    AvText.Set(word[r], i == 0 && m.Captured ? MfdStrings.Weather.NoStormNear : "");
                    AvZString.SetAndClear(where[r], ref sb, ref whereHash[r]);
                    AvZString.SetAndClear(top[r], ref sb, ref topHash[r]);
                }
            }
        }
        finally
        {
            sb.Dispose();
        }
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        AvLay.Place(windText, TextX, 0f, Mathf.Max(1f, w - TextX), 20f);
        AvLay.Place(north, 0.5f * Rose - 8f, 0f, 16f, 14f);
        for (int r = 0; r < Rows; r++)
        {
            float y = RowY + r * RowH;
            AvLay.Place(word[r], TextX + GlyphW, y, Mathf.Max(1f, w - TextX - GlyphW - TopW), RowH);
            AvLay.Place(where[r], w - TopW - WhereW, y, WhereW, RowH);
            AvLay.Place(top[r], w - TopW, y, TopW, RowH);
        }
    }

    private void Paint(EnvDraw c)
    {
        const float middle = 0.5f * Rose, rim = middle - 6f;
        Color hair = AvInk.Hairline, muted = AvInk.Muted, danger = AvInk.State(AvState.Danger), caution = AvInk.State(AvState.Caution);
        c.Arc(middle, middle, rim, 12f, 168f, 32, 1f, hair);
        c.Arc(middle, middle, rim, 168f, 372f, 40, 1f, hair);
        c.Arc(middle, middle, 0.5f * rim, 0f, 360f, 36, 1f, hair);
        for (int i = 1; i < 12; i++)
        {
            WeatherMath.HeadingToVector(i * 30f, out float x, out float z);
            float inner = i % 3 == 0 ? rim - 7f : rim - 4f;
            c.Line(middle + x * inner, middle - z * inner, middle + x * rim, middle - z * rim, 1f, muted);
        }
        // Storms by bearing; the inner ring is 50 km away, the outer one 100 km and more.
        for (int i = stormCount - 1; i >= 0; i--)
        {
            WeatherMath.HeadingToVector(storms[i].BearingDeg, out float x, out float z);
            float r = Mathf.Min(1f, storms[i].DistKm / 100f) * rim;
            Dot(c, middle + x * r, middle - z * r, storms[i].Anvil ? 3.6f : 2.6f, storms[i].Anvil ? danger : caution);
        }
        if (blowing)
        {
            WeatherMath.HeadingToVector(windFrom, out float x, out float z);
            Color key = AvInk.Key;
            float tip = 0.62f * rim, tail = 0.94f * rim;
            c.Line(middle + x * tail, middle - z * tail, middle - x * tip, middle + z * tip, 2f, key);
            float bx = middle - x * (tip - 4f), by = middle + z * (tip - 4f);
            c.Tri(bx + z * 5f, by + x * 5f, bx - z * 5f, by - x * 5f, middle - x * (tip + 8f), middle + z * (tip + 8f), key);
        }
        for (int r = 0; r < fronts; r++) MetFrontGlyph.Draw(c, kind[r], TextX, RowY + r * RowH - 2f);
        for (int r = stormRowAt; r < stormRowAt + shownStorms; r++)
        {
            bool anvil = storms[r - stormRowAt].Anvil;
            float y = RowY + (r + 0.5f) * RowH, x = TextX + 14f;
            // A tower alone, or one that wears an anvil: the shape says it without the colour.
            c.Quad(x - 3f, y - 4f, 6f, 9f, anvil ? danger : caution);
            if (anvil) c.Quad(x - 9f, y - 6f, 18f, 3f, danger);
        }
    }

    private static void Dot(EnvDraw c, float x, float y, float r, Color col) => c.Arc(x, y, 0.5f * r, 0f, 360f, 10, r, col);
}

internal static class MetFrontGlyph
{
    public static Color Ink(MetFrontKind kind) => kind switch
    {
        MetFrontKind.Warm => AvInk.State(AvState.Caution),
        MetFrontKind.Squall => AvInk.State(AvState.Danger),
        MetFrontKind.Occluded => AvInk.Dim,
        _ => AvInk.State(AvState.Info),
    };

    public static void Draw(EnvDraw c, MetFrontKind kind, float x, float y)
    {
        Color col = Ink(kind);
        float b = y + 13f;
        if (kind == MetFrontKind.Squall) { c.Dashed(x + 1f, y + 8f, x + 27f, y + 8f, 1.4f, 6f, 3f, col); return; }
        c.Line(x + 1f, b, x + 27f, b, 1.5f, col);
        if (kind == MetFrontKind.Warm || kind == MetFrontKind.Occluded)
        {
            Color arcCol = kind == MetFrontKind.Occluded ? AvInk.State(AvState.Caution) : col;
            for (float cx = x + 7f; cx < x + 26f; cx += 12f) c.Arc(cx, b, 4f, 0f, 180f, 12, 1.6f, arcCol);
        }
        if (kind == MetFrontKind.Cold)
            for (float cx = x + 7f; cx < x + 26f; cx += 12f) c.Tri(cx - 4f, b, cx + 4f, b, cx, b - 7f, col);
        if (kind == MetFrontKind.Occluded) c.Tri(x + 15f, b, x + 23f, b, x + 19f, b - 7f, AvInk.State(AvState.Info));
    }
}

internal sealed class MetStripBody : EnvPart
{
    private const float Range = MetOfficeTapeFill.ReachKm, ArtH = MetOfficeLayout.StripArt, BlockY = ArtH, BlockH = MetOfficeLayout.StripBand, AxisY = BlockY + BlockH, MetaY = AxisY + MetOfficeLayout.StripAxis,
        HighMetres = 14000f, LeftEdge = 46f, NamedBlock = 120f;
    private static readonly int[] AxisAt = { -150, -100, -50, 0, 50, 100, 150 };
    private readonly TMP_Text[] blockLabel = new TMP_Text[MetOfficeModel.MaxBlocks], markLabel = new TMP_Text[MetOfficeModel.MaxMarks], axisLabel = new TMP_Text[AxisAt.Length];
    private readonly TMP_Text meta;
    private readonly TMP_Text[] heightLabel = new TMP_Text[3];
    private MetOfficeModel shown;
    private readonly MetBlock[] blocks = new MetBlock[MetOfficeModel.MaxBlocks];
    private readonly MetMark[] marks = new MetMark[MetOfficeModel.MaxMarks];
    private int blockCount, markCount;
    private DirtyKey stripKey;
    private string lastStoryName;
    private readonly string[] lastBlockCode = new string[MetOfficeModel.MaxBlocks];
    private readonly string[] lastBlockName = new string[MetOfficeModel.MaxBlocks];
    private readonly string[] lastMarkLabel = new string[MetOfficeModel.MaxMarks];
    private ulong metaHash;
    private readonly ulong[] blockLabelHash = new ulong[MetOfficeModel.MaxBlocks];

    public MetStripBody(RectTransform parent) : base(parent, "Wind strip", null)
    {
        MakeArt(Paint, 3200);
        for (int i = 0; i < blockLabel.Length; i++) blockLabel[i] = Txt("Block" + i, AvTextRole.DataSmall, TextAlignmentOptions.Center, "ink", false, true);
        for (int i = 0; i < markLabel.Length; i++) markLabel[i] = Txt("Mark" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "caution", false, true);
        for (int i = 0; i < axisLabel.Length; i++)
        {
            int km = AxisAt[i];
            axisLabel[i] = Txt("Axis" + i, AvTextRole.Micro, TextAlignmentOptions.Center, km == 0 ? "key" : "ink-muted");
            if (i == 0) axisLabel[i].alignment = TextAlignmentOptions.MidlineLeft; else if (i == AxisAt.Length - 1) axisLabel[i].alignment = TextAlignmentOptions.MidlineRight;
            AvBind.Text(axisLabel[i], km == 0 ? MfdStrings.Weather.You : i == 0 ? MfdStrings.Weather.Value150KmDownwind : i == AxisAt.Length - 1 ? MfdStrings.Weather.Upwind150Km : MfdStrings.Weather.KmFormat(Math.Abs(km)));
        }
        for (int i = 0; i < heightLabel.Length; i++)
        {
            heightLabel[i] = Txt("Height" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineRight, "ink-muted");
            AvBind.Text(heightLabel[i], i == 2 ? MfdStrings.Weather.KmFormat(10) : i == 1 ? "5" : "0");
        }
        meta = Txt("Meta", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        Restyle();
    }

    public override float Measure(float width) => MetOfficeLayout.StripBody;
    private static float X(float km, float w) => LeftEdge + (Mathf.Clamp(km, -Range, Range) + Range) / (2f * Range) * (w - LeftEdge);
    private static float HeightY(int i) => ArtH - 5000f * i / HighMetres * ArtH;

    public void Set(MetOfficeModel m)
    {
        shown = m;
        // The picture slides a pixel at a time: about 280 m.
        int h = HashCode.Combine(m.Captured, m.PinnedSky, m.BlockCount, m.MarkCount, AvBindMath.QuantizeStep(m.TapeMetres, 560f), m.StormCount, m.LayoutSalt);
        for (int i = 0; i < m.StormCount; i++) h = HashCode.Combine(h, AvBindMath.QuantizeInt(m.Storms[i].AlongKm), AvBindMath.QuantizeStep(m.Storms[i].TopMetres, 200f));
        bool strDiff = !string.Equals(lastStoryName, m.StoryName, StringComparison.Ordinal);
        for (int i = 0; i < m.BlockCount; i++)
        {
            MetBlock b = m.Blocks[i];
            h = HashCode.Combine(h, AvBindMath.QuantizeStep(b.FromKm, 0.25f), AvBindMath.QuantizeStep(b.ToKm, 0.25f), (int)b.Class);
            if (!string.Equals(lastBlockCode[i], b.Code, StringComparison.Ordinal) ||
                !string.Equals(lastBlockName[i], b.Name, StringComparison.Ordinal)) strDiff = true;
        }
        for (int i = 0; i < m.MarkCount; i++)
        {
            MetMark mk = m.Marks[i];
            h = HashCode.Combine(h, AvBindMath.QuantizeStep(mk.AtKm, 0.25f), (int)mk.Kind);
            if (!string.Equals(lastMarkLabel[i], mk.Label, StringComparison.Ordinal)) strDiff = true;
        }
        if (!stripKey.Changed(h) && !strDiff) return;

        lastStoryName = m.StoryName;
        blockCount = m.BlockCount;
        for (int i = 0; i < blockCount; i++)
        {
            blocks[i] = m.Blocks[i];
            lastBlockCode[i] = blocks[i].Code;
            lastBlockName[i] = blocks[i].Name;
        }
        markCount = m.MarkCount;
        for (int i = 0; i < markCount; i++)
        {
            marks[i] = m.Marks[i];
            lastMarkLabel[i] = marks[i].Label;
        }
        for (int i = 0; i < markLabel.Length; i++)
            AvText.Set(markLabel[i], i < markCount ? marks[i].Label ?? "" : "");
        var sb = ZString.CreateStringBuilder();
        try
        {
            if (m.Captured)
            {
                if (m.PinnedSky >= 0) sb.Append(MfdStrings.Weather.SkySetByTheHostOneSky);
                else WeatherZText.AppendTemplateUpper(ref sb, MfdStrings.Weather.PatternText, "Pattern · {0}", m.StoryName);
            }
            AvZString.SetAndClear(meta, ref sb, ref metaHash);
        }
        finally
        {
            sb.Dispose();
        }
        Arrange();
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        for (int i = 0; i < axisLabel.Length; i++)
        {
            float lw = i == 0 || i == AxisAt.Length - 1 ? 110f : 50f;
            AvBind.Place(axisLabel[i].rectTransform, i == 0 ? LeftEdge : i == AxisAt.Length - 1 ? w - lw : X(AxisAt[i], w) - lw * 0.5f, AxisY + 3f, lw, 14f);
        }
        for (int i = 0; i < heightLabel.Length; i++) AvBind.Place(heightLabel[i].rectTransform, 0f, Mathf.Min(HeightY(i) - 8f, ArtH - 15f), LeftEdge - 6f, 16f);
        AvBind.Place(meta.rectTransform, 0f, MetaY - 3f, w, 15f); // clear of the card's lower frame
        Arrange();
    }

    private void Arrange()
    {
        float w = PlacedW;
        if (w <= 0f) return;
        var sb = ZString.CreateStringBuilder();
        try
        {
            for (int i = 0; i < blockLabel.Length; i++)
            {
                MetBlock b = i < blockCount ? blocks[i] : default;
                float x0 = X(b.FromKm, w), bw = X(b.ToKm, w) - x0;
                bool on = i < blockCount && bw >= 30f;
                AvBind.Active(blockLabel[i], on);
                if (!on) continue;
                if (bw >= NamedBlock && !string.IsNullOrEmpty(b.Name))
                {
                    sb.Append(b.Name);
                    sb.Append(" · ");
                    sb.Append(b.Code);
                }
                else
                {
                    sb.Append(b.Code);
                }
                AvZString.SetAndClear(blockLabel[i], ref sb, ref blockLabelHash[i]);
                AvBind.Place(blockLabel[i].rectTransform, x0, BlockY, bw, BlockH);
            }
        }
        finally
        {
            sb.Dispose();
        }
        for (int i = 0; i < markLabel.Length; i++)
        {
            bool on = i < markCount;
            AvBind.Active(markLabel[i], on);
            if (on) AvBind.Place(markLabel[i].rectTransform, Mathf.Min(X(marks[i].AtKm, w) + 6f, w - 60f), 2f, 60f, 15f);
        }
    }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        Color hair = AvInk.Hairline, key = AvInk.Key, ground = AvInk.Ground;
        if (shown != null && shown.HasProfile) SkyPicture.Strip(c.Buffer, MetSkyFacts.Ink(), shown, LeftEdge, c.Height - ArtH, w - LeftEdge, ArtH);
        else c.Quad(LeftEdge, 0f, w - LeftEdge, ArtH, AvTheme.Unity(AvStyleHost.Palette.SurfaceSunken));
        for (int i = 1; i < heightLabel.Length; i++) c.Quad(LeftEdge, HeightY(i), w - LeftEdge, 1f, AvInk.Ink.WithAlpha(0.12f));
        c.Quad(LeftEdge, BlockY, w - LeftEdge, BlockH, hair.WithAlpha(0.35f));
        for (int i = 0; i < blockCount; i++)
        {
            MetBlock b = blocks[i];
            float x0 = X(b.FromKm, w), x1 = X(b.ToKm, w);
            c.Quad(x0, BlockY, Mathf.Max(0f, x1 - x0), BlockH, MetSkyFacts.Tint(b.Class).WithAlpha(0.45f));
            c.Quad(x1 - 1f, BlockY, 1f, BlockH, ground);
        }
        for (int i = 0; i < markCount; i++)
        {
            MetMark mk = marks[i];
            float x = X(mk.AtKm, w);
            Color col = MetFrontGlyph.Ink(mk.Kind);
            c.Quad(x - 0.65f, 1f, 1.3f, ArtH + BlockH - 1f, col);
            c.Tri(x - 4f, 1f, x + 4f, 1f, x, 7f, col);
        }
        float nx = X(0f, w);
        c.Quad(nx - 0.8f, 1f, 1.6f, ArtH + BlockH + 3f, key);
        c.Tri(nx - 5f, 0f, nx + 5f, 0f, nx, 8f, key);
        c.Quad(LeftEdge, AxisY, w - LeftEdge, 1f, hair);
        Color muted = AvInk.Muted;
        for (int i = 0; i < AxisAt.Length; i++) c.Quad(X(AxisAt[i], w) - 0.4f, AxisY, 0.8f, 4f, muted);
    }
}
