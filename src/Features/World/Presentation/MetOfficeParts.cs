using System;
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

    public static Color Tint(WeatherRegimeType cls) =>
        EnvDraw.StateColor(WeatherEnvView.RegimeState(cls));
}

/// <summary>
/// The clickable sky tiles in the weather console, with a small cloud layer drawing on each; a click pins that sky, and
/// AUTO returns to mission weather.
/// </summary>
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
            art[i] = AvVector.Create(artHost[i], "TileArt" + i, 16);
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
        SkyDef d = SkyLibrary.Get(sky[slot]);
        Color tint = MetSkyFacts.Tint(d.Class), hair = AvInk.Hairline;
        Color sunken = AvTheme.Unity(AvStyleHost.Palette.SurfaceSunken);
        c.Quad(0f, 0f, w, h, sunken);
        for (int layer = 0; layer < 3; layer++)
        {
            float y = 10f + layer * 18f, cover = MetSkyFacts.Cover(d, layer);
            c.Quad(6f, y, w - 12f, 10f, hair.WithAlpha(0.5f));
            if (cover > 0.01f) c.Quad(6f, y, (w - 12f) * cover, 10f, tint.WithAlpha(0.35f + 0.55f * cover));
        }
        Color edge = sky[slot] == pinned ? AvInk.Key : hair;
        c.Quad(0f, 0f, w, 1f, edge);
        c.Quad(0f, 0f, 1f, h, edge);
        c.Quad(w - 1f, 0f, 1f, h, edge);
        art[slot].Commit();
    }

    public override void Restyle()
    {
        for (int i = 0; i < TileCount; i++) tile[i].Restyle();
        PaintAll();
        Auto.Restyle();
    }
}

/// <summary>
/// The SKY OVERHEAD card of the weather console: weather code and name, total cover, METAR line, and base and cover of the
/// high, middle and low cloud layers.
/// </summary>
internal sealed class MetSkyBody : EnvPart
{
    private const float HeadY = 44f, MetarY = 62f, TileY = 84f, TileH = 36f, TileGap = 4f;
    private readonly TMP_Text code, word, cover, coverCap, head, metarKey, metarText;
    private readonly TMP_Text[] layerKey = new TMP_Text[3], layerBase = new TMP_Text[3], layerDetail = new TMP_Text[3];
    private readonly float[] layerCover = new float[3];
    private readonly WeatherGlyph glyph;
    private static readonly string[] LayerNames = { MfdStrings.Weather.High, MfdStrings.Weather.Mid, MfdStrings.Weather.Low };
    private AvState state = AvState.Info;
    private DirtyKey skyKey;
    private string lastSkyName, lastMetar;
    private readonly string[] lastLayerLabel = new string[3];

    public MetSkyBody(RectTransform parent) : base(parent, "Sky now", null)
    {
        MakeArt(Paint, 32);
        glyph = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 40f, 40f));
        code = Txt("Code", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        word = Txt("Word", AvTextRole.Title, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        cover = Txt("Cover", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink");
        coverCap = Txt("CoverCap", AvTextRole.Micro, TextAlignmentOptions.MidlineRight, "ink-muted");
        coverCap.text = MfdStrings.Weather.Cover;
        head = Txt("Head", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        metarKey = Txt("MetarKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "info");
        metarKey.text = MfdStrings.Weather.Metar;
        metarText = Txt("Metar", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        for (int i = 0; i < 3; i++)
        {
            layerKey[i] = Txt("LayerKey" + i, AvTextRole.DataStrong, TextAlignmentOptions.MidlineLeft, i == 0 ? "info" : "caution", false, true);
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
        AvText.Set(code, m.Captured ? AvStates.Glyph(state) + regime.Code : "—");
        AvText.Set(word, m.Captured ? regime.Name.ToUpperInvariant() : MfdStrings.Weather.NoSkyYet);
        AvText.Set(cover, m.Captured ? MetOfficeText.Cover(m.Cover) : "");
        AvText.Set(head, !m.Captured ? MetOfficeRules.Waiting : MetOfficeText.SkyHead(m.SkyNumber, m.SkyName.ToUpperInvariant()) + (m.PinnedSky >= 0 ? " · SET BY HOST" : " · MISSION WEATHER"));
        AvText.Set(metarText, m.Metar.Length > 0 ? m.Metar : "—");
        glyph.SetKind(m.Class);
        for (int i = 0; i < 3; i++)
        {
            MetLayer l = m.Layers[i];
            lastLayerLabel[i] = l.Label;
            layerCover[i] = l.Present ? Mathf.Clamp01(l.Cover) : 0f;
            AvText.Set(layerKey[i], string.IsNullOrEmpty(l.Label) ? LayerNames[i] : l.Label);
            AvText.Set(layerBase[i], l.Present ? MetOfficeText.BaseKm(l.BaseMetres) : "—");
            string oktas = l.Present ? WeatherMetar.Oktas(l.Cover) : "";
            AvText.Set(layerDetail[i], l.Present ? (oktas.Length > 0 ? oktas : "CLR") + " " + MetOfficeText.Cover(l.Cover) : "");
        }
        Tint();
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        AvLay.Place(glyph.Rect, 0f, 0f, 40f, 40f);
        AvLay.Place(code, 46f, 0f, 84f, 40f);
        AvLay.Place(word, 132f, 0f, Mathf.Max(1f, w - 132f - 58f), 40f);
        AvLay.Place(cover, w - 56f, 2f, 56f, 18f);
        AvLay.Place(coverCap, w - 56f, 20f, 56f, 15f);
        AvLay.Place(head, 0f, HeadY, w, 16f);
        AvLay.Place(metarKey, 6f, MetarY, 44f, 19f);
        AvLay.Place(metarText, 52f, MetarY, Mathf.Max(1f, w - 56f), 19f);
        float tw = (w - 2f * TileGap) / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x = i * (tw + TileGap);
            AvLay.Place(layerKey[i], x + 5f, TileY + 2f, 34f, 16f);
            AvLay.Place(layerBase[i], x + 40f, TileY + 2f, tw - 45f, 16f);
            AvLay.Place(layerDetail[i], x + 5f, TileY + 18f, tw - 10f, 15f);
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
        Color info = AvInk.State(AvState.Info), caution = AvInk.State(AvState.Caution);
        c.Quad(0f, MetarY, w, 19f, sunken);
        c.Quad(0f, MetarY, 2f, 19f, info);
        float tw = (w - 2f * TileGap) / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x = i * (tw + TileGap);
            c.Quad(x, TileY, tw, TileH, sunken);
            c.Quad(x, TileY, tw, 1f, hair); c.Quad(x, TileY + TileH - 1f, tw, 1f, hair);
            c.Quad(x, TileY, 1f, TileH, hair); c.Quad(x + tw - 1f, TileY, 1f, TileH, hair);
            c.Bar(x + 5f, TileY + TileH - 5f, tw - 10f, 3f, layerCover[i], track, i == 0 ? info : caution);
        }
    }
}

/// <summary>
/// The list of nearest weather fronts in the console's WIND &amp; FRONTS card, each with its chart symbol, distance in
/// kilometres and compass direction.
/// </summary>
internal sealed class MetFrontsBody : EnvPart
{
    private const int Rows = MetOfficeModel.MaxFronts;
    private const float RowH = 20f, WordW = 150f;
    private readonly TMP_Text[] word = new TMP_Text[Rows], where = new TMP_Text[Rows];
    private readonly MetFrontKind[] kind = new MetFrontKind[Rows];
    private readonly bool[] used = new bool[Rows];
    private readonly int[] order = new int[MetOfficeModel.MaxFronts];
    private readonly float[] dist = new float[MetOfficeModel.MaxFronts];
    private readonly float[] rowDist = new float[Rows];
    private readonly string[] rowCardinal = new string[Rows];
    private DirtyKey frontsKey;

    public MetFrontsBody(RectTransform parent) : base(parent, "Next fronts", null)
    {
        MakeArt(Paint, 192);
        for (int r = 0; r < Rows; r++)
        {
            string ink = r == 0 ? "ink" : "ink-dim";
            word[r] = Txt("Word" + r, AvTextRole.Head, TextAlignmentOptions.MidlineLeft, ink, false, true);
            where[r] = Txt("Where" + r, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, ink, false, true);
        }
        Restyle();
    }

    public override float Measure(float width) => Rows * RowH;

    public void Set(MetOfficeModel m)
    {
        int n = MetChartMath.NextFronts(m, order, dist);
        int h = HashCode.Combine(m.Captured, n);
        bool cardChanged = false;
        for (int r = 0; r < n; r++)
        {
            MetFront f = m.Fronts[order[r]];
            MetChartMath.Nearest(m.CamX, m.CamZ, f, out float d, out float bearing);
            rowDist[r] = d;
            string card = WeatherWords.Cardinal(bearing);
            if (!string.Equals(rowCardinal[r], card, StringComparison.Ordinal))
            {
                rowCardinal[r] = card;
                cardChanged = true;
            }
            h = HashCode.Combine(h, (int)f.Kind, AvBindMath.QuantizeInt(d));
        }
        if (!frontsKey.Changed(h) && !cardChanged) return;

        for (int r = 0; r < Rows; r++)
        {
            used[r] = r < n;
            if (r < n)
            {
                MetFront f = m.Fronts[order[r]];
                kind[r] = f.Kind;
                AvText.Set(word[r], MetOfficeText.FrontWord(f.Kind));
                AvText.Set(where[r], MfdStrings.Weather.Km(AvNum.Fixed(rowDist[r], 0), rowCardinal[r]));
            }
            else
            {
                rowCardinal[r] = null;
                AvText.Set(word[r], r == 0 && m.Captured ? MfdStrings.Weather.NoFrontNear : "");
                AvText.Set(where[r], "");
            }
        }
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        for (int r = 0; r < Rows; r++)
        {
            float y = r * RowH;
            AvLay.Place(word[r], 30f, y, WordW, RowH - 1f);
            AvLay.Place(where[r], 30f + WordW + 4f, y, Mathf.Max(1f, w - WordW - 34f), RowH - 1f);
        }
    }

    private void Paint(EnvDraw c)
    {
        for (int r = 0; r < Rows; r++)
            if (used[r]) MetFrontGlyph.Draw(c, kind[r], 0f, r * RowH - 1f);
    }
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

/// <summary>
/// The ALONG THE WIND bar at the bottom of the weather console: coloured blocks of coming and past weather with front
/// marks, upwind and downwind of the camera.
/// </summary>
internal sealed class MetStripBody : EnvPart
{
    private const float Range = MetOfficeTapeFill.ReachKm, LabelTop = 0f, BlockY = 15f, BlockH = 20f, AxisY = 40f, MetaY = 59f, NamedBlock = 120f;
    private static readonly int[] AxisAt = { -150, -100, -50, 0, 50, 100, 150 };
    private readonly TMP_Text[] blockLabel = new TMP_Text[MetOfficeModel.MaxBlocks], markLabel = new TMP_Text[MetOfficeModel.MaxMarks], axisLabel = new TMP_Text[AxisAt.Length];
    private readonly TMP_Text meta;
    private readonly MetBlock[] blocks = new MetBlock[MetOfficeModel.MaxBlocks];
    private readonly MetMark[] marks = new MetMark[MetOfficeModel.MaxMarks];
    private int blockCount, markCount;
    private DirtyKey stripKey;
    private string lastStoryName;
    private readonly string[] lastBlockCode = new string[MetOfficeModel.MaxBlocks];
    private readonly string[] lastBlockName = new string[MetOfficeModel.MaxBlocks];
    private readonly string[] lastMarkLabel = new string[MetOfficeModel.MaxMarks];

    public MetStripBody(RectTransform parent) : base(parent, "Wind strip", null)
    {
        MakeArt(Paint, 64);
        for (int i = 0; i < blockLabel.Length; i++) blockLabel[i] = Txt("Block" + i, AvTextRole.DataSmall, TextAlignmentOptions.Center, "ink", false, true);
        for (int i = 0; i < markLabel.Length; i++) markLabel[i] = Txt("Mark" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "caution", false, true);
        for (int i = 0; i < axisLabel.Length; i++)
        {
            int km = AxisAt[i];
            axisLabel[i] = Txt("Axis" + i, AvTextRole.Micro, TextAlignmentOptions.Center, km == 0 ? "key" : "ink-muted");
            if (i == 0) axisLabel[i].alignment = TextAlignmentOptions.MidlineLeft; else if (i == AxisAt.Length - 1) axisLabel[i].alignment = TextAlignmentOptions.MidlineRight;
            axisLabel[i].text = km == 0 ? MfdStrings.Weather.You : i == 0 ? MfdStrings.Weather.Value150KmDownwind : i == AxisAt.Length - 1 ? MfdStrings.Weather.Upwind150Km : MfdStrings.Weather.KmFormat(Math.Abs(km));
        }
        meta = Txt("Meta", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        Restyle();
    }

    public override float Measure(float width) => 75f;
    private static float X(float km, float w) => (Mathf.Clamp(km, -Range, Range) + Range) / (2f * Range) * w;

    public void Set(MetOfficeModel m)
    {
        int h = HashCode.Combine(m.Captured, m.PinnedSky >= 0, m.BlockCount, m.MarkCount);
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
        AvText.Set(meta, !m.Captured ? "" : m.PinnedSky >= 0 ? MfdStrings.Weather.SkySetByTheHostOneSky : MfdStrings.Weather.Pattern(m.StoryName.ToUpperInvariant()));
        Arrange();
        Redraw();
    }

    protected override void Layout(float w, float h)
    {
        for (int i = 0; i < axisLabel.Length; i++)
        {
            float lw = i == 0 || i == AxisAt.Length - 1 ? 110f : 50f;
            AvBind.Place(axisLabel[i].rectTransform, i == 0 ? 0f : i == AxisAt.Length - 1 ? w - lw : X(AxisAt[i], w) - lw * 0.5f, AxisY + 3f, lw, 14f);
        }
        AvBind.Place(meta.rectTransform, 0f, MetaY, w, 15f);
        Arrange();
    }

    private void Arrange()
    {
        float w = PlacedW;
        if (w <= 0f) return;
        for (int i = 0; i < blockLabel.Length; i++)
        {
            MetBlock b = i < blockCount ? blocks[i] : default;
            float x0 = X(b.FromKm, w), bw = X(b.ToKm, w) - x0;
            bool on = i < blockCount && bw >= 30f;
            AvBind.Active(blockLabel[i], on);
            if (!on) continue;
            AvText.Set(blockLabel[i], bw >= NamedBlock && !string.IsNullOrEmpty(b.Name) ? b.Name + " · " + b.Code : b.Code ?? "");
            AvBind.Place(blockLabel[i].rectTransform, x0, BlockY, bw, BlockH);
        }
        for (int i = 0; i < markLabel.Length; i++)
        {
            bool on = i < markCount;
            AvBind.Active(markLabel[i], on);
            if (on) AvBind.Place(markLabel[i].rectTransform, Mathf.Min(X(marks[i].AtKm, w) + 6f, w - 60f), LabelTop, 60f, 15f);
        }
    }

    private void Paint(EnvDraw c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        Color hair = AvInk.Hairline, key = AvInk.Key, ground = AvInk.Ground;
        c.Quad(0f, BlockY, w, BlockH, hair.WithAlpha(0.35f));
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
            c.Quad(x - 0.65f, LabelTop + 1f, 1.3f, BlockH + 14f, col);
            c.Tri(x - 4f, LabelTop + 1f, x + 4f, LabelTop + 1f, x, LabelTop + 7f, col);
        }
        float nx = X(0f, w);
        c.Quad(nx - 0.8f, LabelTop + 1f, 1.6f, BlockH + 18f, key);
        c.Tri(nx - 4f, LabelTop, nx + 4f, LabelTop, nx, LabelTop + 6f, key);
        c.Quad(0f, AxisY, w, 1f, hair);
        Color muted = AvInk.Muted;
        for (int i = 0; i < AxisAt.Length; i++) c.Quad(X(AxisAt[i], w) - 0.4f, AxisY, 0.8f, 4f, muted);
    }
}
