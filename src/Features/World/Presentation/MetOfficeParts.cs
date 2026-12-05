using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Presentation;

internal sealed class MetControlGrid : AvPart
{
    private readonly int columns;
    private readonly float rowHeight;
    public AvControl[] Controls { get; }

    public MetControlGrid(RectTransform parent, AvControl.Spec[] specs, int columns, float rowHeight)
    {
        Rect = AvLay.Child(parent, "ControlGrid");
        this.columns = Mathf.Max(1, columns);
        this.rowHeight = rowHeight;
        Controls = new AvControl[specs.Length];
        for (int i = 0; i < specs.Length; i++) Controls[i] = AvControl.Make(Rect, specs[i]);
    }

    private int Rows => (Controls.Length + columns - 1) / columns;

    public override float Measure(float width) => Rows * rowHeight + (Rows - 1) * MetOfficeLayout.CellGap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float cw = AvFlowMath.ColumnWidth(s.W, columns, MetOfficeLayout.CellGap);
        for (int i = 0; i < Controls.Length; i++)
            AvLay.Place(Controls[i].Rect, (i % columns) * (cw + MetOfficeLayout.CellGap), (i / columns) * (rowHeight + MetOfficeLayout.CellGap), cw, rowHeight);
    }

    public override void Restyle() { foreach (AvControl c in Controls) c.Restyle(); }
}

internal sealed class MetCard : AvPart
{
    private const float PadX = 10f, TitleTop = 6f, TitleH = 14f, BodyTop = 24f, BottomPad = 6f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text title, caption;
    private readonly List<AvPart> parts = new List<AvPart>(4);
    private readonly List<float> heights = new List<float>(4), gaps = new List<float>(4);
    private readonly AvTicker ticker;
    private AvControl headerControl;
    private float headerControlW;
    private AvState railState;
    private bool hasRail;
    private AvSlot lastSlot;
    private bool placed;

    public RectTransform Content => Rect;

    public MetCard(RectTransform parent, AvTicker ticker, string titleText)
    {
        this.ticker = ticker;
        Rect = AvLay.Child(parent, "Card " + titleText);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(8f));
        AvLay.Fill(frame.rectTransform);
        frame.Bracket = 8f;
        rail = AvLay.Solid(Rect, "HeroRail", Color.clear);
        rail.gameObject.SetActive(false);
        title = AvText.Make(Rect, "Title", AvTextRole.Label, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);
        caption = AvText.Make(Rect, "Caption", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(caption, false);
        Restyle();
    }

    public T Add<T>(T part, float height, float gapBefore = MetOfficeLayout.Gap) where T : AvPart
    {
        parts.Add(part); heights.Add(height); gaps.Add(parts.Count == 1 ? 0f : gapBefore);
        part.Parent = this;
        if (ticker != null) ticker.Register(part);
        Changed();
        return part;
    }

    public void SetCaption(string text) { if (AvText.Set(caption, text) && placed) Place(lastSlot); }

    public AvControl SetHeaderControl(AvControl.Spec spec, float width)
    {
        headerControl = AvControl.Make(Rect, spec);
        headerControlW = width;
        return headerControl;
    }

    public void SetRail(AvState state)
    {
        if (hasRail && railState == state) return;
        hasRail = true; railState = state; rail.gameObject.SetActive(true); Restyle();
    }

    public override float Measure(float width)
    {
        float h = BodyTop;
        for (int i = 0; i < parts.Count; i++) h += gaps[i] + heights[i];
        return h + BottomPad;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;
        float right = s.W - PadX;
        if (headerControl != null)
        {
            AvLay.Place(headerControl.Rect, right - headerControlW, 4f, headerControlW, 18f);
            right -= headerControlW + 6f;
        }
        float titleW = Mathf.Ceil(AvText.Width(title)) + 4f;
        AvLay.Place(title.rectTransform, PadX, TitleTop, titleW, TitleH);
        float capX = PadX + titleW + 6f;
        AvLay.Place(caption.rectTransform, capX, TitleTop, Mathf.Max(1f, right - capX), TitleH);
        AvLay.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
        float y = BodyTop;
        for (int i = 0; i < parts.Count; i++)
        {
            y += gaps[i];
            parts[i].Place(new AvSlot(PadX, y, s.W - PadX - 9f, heights[i]));
            y += heights[i];
        }
    }

    public override void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("card inert");
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.Surface), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
        frame.SetVerticesDirty();
        title.color = EnvInk.Role("key");
        caption.color = EnvInk.Role("ink-muted");
        if (hasRail) rail.color = EnvInk.State(railState == AvState.Info ? AvState.Ready : railState);
        if (headerControl != null) headerControl.Restyle();
    }
}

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
        for (int layer = 2; layer >= 0; layer--)
        {
            string group = MetOfficeText.LayerGroup(Cover(d, layer), Base(d, layer));
            if (group.Length > 0) return group;
        }
        return "SKC";
    }

    public static Color Tint(WeatherRegimeType cls)
    {
        AvState s = WeatherEnvView.RegimeState(cls);
        return EnvInk.State(s == AvState.Info ? AvState.Ready : s);
    }
}

internal sealed class MetSkyGallery : AvPart
{
    public const int Columns = 4, TileCount = 7;
    private readonly EnvGraphic[] art = new EnvGraphic[TileCount];
    private readonly AvControl[] tile = new AvControl[TileCount];
    private readonly int[] sky = new int[TileCount];
    private int pinned = -1;

    public AvControl Auto { get; }

    public MetSkyGallery(RectTransform parent, Action<int> pin, AvControl.Spec autoSpec)
    {
        Rect = AvLay.Child(parent, "Sky gallery");
        for (int i = 0; i < TileCount; i++)
        {
            int slot = i;
            sky[i] = -1;
            art[i] = EnvGraphic.Create(Rect, "TileArt" + i);
            art[i].Draw = c => Paint(c, slot);
            tile[i] = AvControl.Make(Rect, new AvControl.Spec("", () => { if (sky[slot] >= 0) pin(sky[slot]); }));
        }
        Auto = AvControl.Make(Rect, autoSpec);
    }

    public void Show(WeatherRegimeType cls, int pinnedSky, int overheadSky, bool enabled, string help)
    {
        pinned = pinnedSky;
        int n = 0;
        for (int i = 0; i < SkyLibrary.Count && n < TileCount; i++)
        {
            if (SkyLibrary.ClassOf(i) != cls) continue;
            SkyDef d = SkyLibrary.Get(i);
            sky[n] = i;
            string flag = i == pinnedSky ? " · SET" : i == overheadSky ? " · OVERHEAD" : "";
            string label = TwoLines(d.Name) + "\n#" + d.Number + " · " + MetSkyFacts.Code(d) + flag;
            if (tile[n].Label != label) tile[n].Label = label;
            tile[n].Latched = i == pinnedSky;
            tile[n].Interactable = enabled;
            tile[n].Help = help;
            n++;
        }
        for (int i = 0; i < TileCount; i++)
        {
            if (i >= n) sky[i] = -1;
            tile[i].gameObject.SetActive(i < n);
            art[i].gameObject.SetActive(i < n);
            art[i].SetVerticesDirty();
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
        for (int i = 0; i <= TileCount; i++)
        {
            float x = (i % Columns) * (cw + MetOfficeLayout.CellGap), y = (i / Columns) * (MetOfficeLayout.Tile + MetOfficeLayout.CellGap);
            if (i == TileCount) { AvLay.Place(Auto.Rect, x, y, cw, MetOfficeLayout.Tile); break; }
            AvLay.Place(art[i].rectTransform, x, y, cw, MetOfficeLayout.TileArt);
            AvLay.Place(tile[i].Rect, x, y + MetOfficeLayout.TileArt, cw, MetOfficeLayout.TileButton);
        }
    }

    private void Paint(EnvCanvas c, int slot)
    {
        if (sky[slot] < 0) return;
        float w = art[slot].rectTransform.rect.width, h = MetOfficeLayout.TileArt;
        if (w <= 0f) return;
        SkyDef d = SkyLibrary.Get(sky[slot]);
        Color tint = MetSkyFacts.Tint(d.Class), hair = EnvInk.Role("hairline");
        c.Quad(0f, 0f, w, h, EnvInk.Role("surface-sunken"));
        for (int layer = 0; layer < 3; layer++)
        {
            float y = 10f + layer * 18f, cover = MetSkyFacts.Cover(d, layer);
            c.Quad(6f, y, w - 12f, 10f, EnvInk.Alpha(hair, 0.5f));
            if (cover > 0.01f) c.Quad(6f, y, (w - 12f) * cover, 10f, EnvInk.Alpha(tint, 0.35f + 0.55f * cover));
        }
        Color edge = sky[slot] == pinned ? EnvInk.Role("key") : hair;
        c.Quad(0f, 0f, w, 1f, edge); c.Quad(0f, 0f, 1f, h, edge); c.Quad(w - 1f, 0f, 1f, h, edge);
    }

    public override void Restyle()
    {
        for (int i = 0; i < TileCount; i++) { tile[i].Restyle(); art[i].SetVerticesDirty(); }
        Auto.Restyle();
    }
}

internal sealed class MetSkyBody : EnvPart
{
    private const float HeadY = 44f, MetarY = 62f, TileY = 84f, TileH = 36f, TileGap = 4f;
    private readonly TMP_Text code, word, cover, coverCap, head, metarKey, metarText;
    private readonly TMP_Text[] layerKey = new TMP_Text[3], layerBase = new TMP_Text[3], layerDetail = new TMP_Text[3];
    private readonly float[] layerCover = new float[3];
    private readonly WeatherGlyph glyph;
    private static readonly string[] LayerNames = { "HIGH", "MID", "LOW" };
    private AvState state = AvState.Info;

    public MetSkyBody(RectTransform parent) : base(parent, "Sky now", null)
    {
        MakeArt(Paint);
        glyph = WeatherGlyph.Create(Rect, new Rect(0f, 0f, 40f, 40f));
        code = Txt("Code", AvTextRole.Display, TextAlignmentOptions.MidlineLeft, "ink");
        word = Txt("Word", AvTextRole.Title, TextAlignmentOptions.MidlineLeft, "ink", false, true);
        cover = Txt("Cover", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight, "ink");
        coverCap = Txt("CoverCap", AvTextRole.Micro, TextAlignmentOptions.MidlineRight, "ink-muted");
        coverCap.text = "COVER";
        head = Txt("Head", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        metarKey = Txt("MetarKey", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "info");
        metarKey.text = "METAR";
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
        RegimeSnapshot regime = RegimeSnapshot.FromType(m.Class);
        state = m.Captured ? WeatherEnvView.RegimeState(m.Class) : AvState.Inert;
        AvText.Set(code, m.Captured ? AvStates.Glyph(state) + regime.Code : "—");
        AvText.Set(word, m.Captured ? regime.Name.ToUpperInvariant() : "NO SKY YET");
        AvText.Set(cover, m.Captured ? MetOfficeText.Cover(m.Cover) : "");
        AvText.Set(head, !m.Captured ? MetOfficeRules.Waiting : MetOfficeText.SkyHead(m.SkyNumber, m.SkyName.ToUpperInvariant()) + (m.PinnedSky >= 0 ? " · SET BY HOST" : " · MISSION WEATHER"));
        AvText.Set(metarText, m.Metar.Length > 0 ? m.Metar : "—");
        glyph.SetKind(m.Class);
        for (int i = 0; i < 3; i++)
        {
            MetLayer l = m.Layers[i];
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
        AvLay.Place(glyph.rectTransform, 0f, 0f, 40f, 40f);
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
        Color s = EnvInk.State(state);
        glyph.color = alarm ? s : EnvInk.Role("ink");
        word.color = alarm ? s : EnvInk.Role("ink");
        code.color = alarm ? s : EnvInk.Role("ink");
        glyph.SetVerticesDirty();
    }

    protected override void OnRestyle() { if (glyph != null) Tint(); }

    private void Paint(EnvCanvas c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        Color sunken = EnvInk.Role("surface-sunken"), hair = EnvInk.Role("hairline");
        c.Quad(0f, MetarY, w, 19f, sunken);
        c.Quad(0f, MetarY, 2f, 19f, EnvInk.Role("info"));
        float tw = (w - 2f * TileGap) / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x = i * (tw + TileGap);
            c.Quad(x, TileY, tw, TileH, sunken);
            c.Quad(x, TileY, tw, 1f, hair); c.Quad(x, TileY + TileH - 1f, tw, 1f, hair);
            c.Quad(x, TileY, 1f, TileH, hair); c.Quad(x + tw - 1f, TileY, 1f, TileH, hair);
            c.Bar(x + 5f, TileY + TileH - 5f, tw - 10f, 3f, layerCover[i], EnvInk.Track(), EnvInk.Role(i == 0 ? "info" : "caution"), -1f, Color.clear);
        }
    }
}

internal sealed class MetFrontsBody : EnvPart
{
    private const int Rows = MetOfficeModel.MaxFronts;
    private const float RowH = 20f, WordW = 150f;
    private readonly TMP_Text[] word = new TMP_Text[Rows], where = new TMP_Text[Rows];
    private readonly MetFrontKind[] kind = new MetFrontKind[Rows];
    private readonly bool[] used = new bool[Rows];
    private readonly int[] order = new int[MetOfficeModel.MaxFronts];
    private readonly float[] dist = new float[MetOfficeModel.MaxFronts];

    public MetFrontsBody(RectTransform parent) : base(parent, "Next fronts", null)
    {
        MakeArt(Paint);
        for (int r = 0; r < Rows; r++)
        {
            string ink = r == 0 ? "ink" : "ink-dim";
            word[r] = Txt("Word" + r, AvTextRole.Head, TextAlignmentOptions.MidlineLeft, ink, false, true);
            where[r] = Txt("Where" + r, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, ink, false, true);
        }
        Restyle();
    }

    public override float Measure(float width) => MetOfficeLayout.FrontsBody;

    public void Set(MetOfficeModel m)
    {
        int n = MetChartMath.NextFronts(m, order, dist);
        for (int r = 0; r < Rows; r++)
        {
            used[r] = r < n;
            if (r < n)
            {
                MetFront f = m.Fronts[order[r]];
                MetChartMath.Nearest(m.CamX, m.CamZ, f, out float d, out float bearing);
                kind[r] = f.Kind;
                AvText.Set(word[r], MetOfficeText.FrontWord(f.Kind));
                AvText.Set(where[r], MetOfficeText.Where(d, bearing));
            }
            else
            {
                AvText.Set(word[r], r == 0 && m.Captured ? "NO FRONT NEAR" : "");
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

    private void Paint(EnvCanvas c)
    {
        for (int r = 0; r < Rows; r++)
            if (used[r]) MetFrontGlyph.Draw(c, kind[r], 0f, r * RowH - 1f);
    }
}

internal static class MetFrontGlyph
{
    public static Color Ink(MetFrontKind kind) => EnvInk.Role(kind switch
    {
        MetFrontKind.Warm => "caution",
        MetFrontKind.Squall => "danger",
        MetFrontKind.Occluded => "ink-dim",
        _ => "info",
    });

    public static void Draw(EnvCanvas c, MetFrontKind kind, float x, float y)
    {
        Color col = Ink(kind);
        float b = y + 13f;
        if (kind == MetFrontKind.Squall) { c.Dashed(x + 1f, y + 8f, x + 27f, y + 8f, 1.4f, 6f, 3f, col); return; }
        c.Line(x + 1f, b, x + 27f, b, 1.5f, col);
        if (kind == MetFrontKind.Warm || kind == MetFrontKind.Occluded)
            for (float cx = x + 7f; cx < x + 26f; cx += 12f) c.Arc(cx, b, 4f, 4f, 0f, 180f, 1.6f, kind == MetFrontKind.Occluded ? EnvInk.Role("caution") : col);
        if (kind == MetFrontKind.Cold)
            for (float cx = x + 7f; cx < x + 26f; cx += 12f) c.Tri(cx - 4f, b, cx + 4f, b, cx, b - 7f, col);
        if (kind == MetFrontKind.Occluded) c.Tri(x + 15f, b, x + 23f, b, x + 19f, b - 7f, EnvInk.Role("info"));
    }
}

internal sealed class MetStripBody : EnvPart
{
    private const float Range = MetOfficeTapeFill.ReachKm, LabelTop = MetOfficeLayout.StripTop, BlockY = LabelTop + 15f, BlockH = 20f, AxisY = BlockY + BlockH + 5f, NamedBlock = 120f;
    private static readonly int[] AxisAt = { -150, -100, -50, 0, 50, 100, 150 };
    private readonly TMP_Text[] blockLabel = new TMP_Text[MetOfficeModel.MaxBlocks], markLabel = new TMP_Text[MetOfficeModel.MaxMarks], axisLabel = new TMP_Text[AxisAt.Length];
    private readonly TMP_Text meta;
    private MetOfficeModel model;

    public MetStripBody(RectTransform parent) : base(parent, "Wind strip", null)
    {
        MakeArt(Paint);
        for (int i = 0; i < blockLabel.Length; i++) blockLabel[i] = Txt("Block" + i, AvTextRole.DataSmall, TextAlignmentOptions.Center, "ink", false, true);
        for (int i = 0; i < markLabel.Length; i++) markLabel[i] = Txt("Mark" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft, "caution", false, true);
        for (int i = 0; i < axisLabel.Length; i++)
        {
            int km = AxisAt[i];
            axisLabel[i] = Txt("Axis" + i, AvTextRole.Micro, TextAlignmentOptions.Center, km == 0 ? "key" : "ink-muted");
            if (i == 0) axisLabel[i].alignment = TextAlignmentOptions.MidlineLeft; else if (i == AxisAt.Length - 1) axisLabel[i].alignment = TextAlignmentOptions.MidlineRight;
            axisLabel[i].text = km == 0 ? "YOU" : i == 0 ? "150 KM DOWNWIND" : i == AxisAt.Length - 1 ? "UPWIND 150 KM" : Math.Abs(km) + " KM";
        }
        meta = Txt("Meta", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "ink-dim", false, true);
        Restyle();
    }

    public override float Measure(float width) => MetOfficeLayout.StripBody;
    private static float X(float km, float w) => (Mathf.Clamp(km, -Range, Range) + Range) / (2f * Range) * w;

    public void Set(MetOfficeModel m)
    {
        model = m;
        for (int i = 0; i < markLabel.Length; i++) AvText.Set(markLabel[i], i < m.MarkCount ? m.Marks[i].Label ?? "" : "");
        AvText.Set(meta, !m.Captured ? "" : m.PinnedSky >= 0 ? "SKY SET BY THE HOST · ONE SKY EVERYWHERE, NO FRONTS" : "PATTERN · " + m.StoryName.ToUpperInvariant());
        Arrange();
        Redraw();
    }

    protected override void Layout(float w, float h) => Arrange();

    private void Arrange()
    {
        float w = PlacedW;
        if (w <= 0f) return;
        for (int i = 0; i < blockLabel.Length; i++)
        {
            MetBlock b = model != null && i < model.BlockCount ? model.Blocks[i] : default;
            float x0 = X(b.FromKm, w), bw = X(b.ToKm, w) - x0;
            bool on = model != null && i < model.BlockCount && bw >= 30f;
            blockLabel[i].gameObject.SetActive(on);
            if (!on) continue;
            AvText.Set(blockLabel[i], bw >= NamedBlock && !string.IsNullOrEmpty(b.Name) ? b.Name + " · " + b.Code : b.Code ?? "");
            AvLay.Place(blockLabel[i], x0, BlockY, bw, BlockH);
        }
        for (int i = 0; i < markLabel.Length; i++)
        {
            bool on = model != null && i < model.MarkCount;
            markLabel[i].gameObject.SetActive(on);
            if (on) AvLay.Place(markLabel[i], Mathf.Min(X(model.Marks[i].AtKm, w) + 6f, w - 60f), LabelTop - 2f, 60f, 16f);
        }
        for (int i = 0; i < axisLabel.Length; i++)
        {
            float lw = i == 0 || i == AxisAt.Length - 1 ? 110f : 50f;
            AvLay.Place(axisLabel[i], i == 0 ? 0f : i == AxisAt.Length - 1 ? w - lw : X(AxisAt[i], w) - lw * 0.5f, AxisY + 4f, lw, 15f);
        }
        AvLay.Place(meta, 0f, MetOfficeLayout.StripTop + MetOfficeLayout.StripArt, w, MetOfficeLayout.StripMeta);
    }

    private void Paint(EnvCanvas c)
    {
        float w = PlacedW;
        if (w <= 0f) return;
        Color hair = EnvInk.Role("hairline"), key = EnvInk.Role("key");
        c.Quad(0f, BlockY, w, BlockH, EnvInk.Alpha(hair, 0.35f));
        if (model != null)
        {
            for (int i = 0; i < model.BlockCount; i++)
            {
                MetBlock b = model.Blocks[i];
                float x0 = X(b.FromKm, w), x1 = X(b.ToKm, w);
                c.Quad(x0, BlockY, Mathf.Max(0f, x1 - x0), BlockH, EnvInk.Alpha(MetSkyFacts.Tint(b.Class), 0.45f));
                c.Quad(x1 - 1f, BlockY, 1f, BlockH, EnvInk.Role("ground"));
            }
            for (int i = 0; i < model.MarkCount; i++)
            {
                MetMark mk = model.Marks[i];
                float x = X(mk.AtKm, w);
                Color col = MetFrontGlyph.Ink(mk.Kind);
                c.Quad(x - 0.65f, LabelTop + 1f, 1.3f, BlockH + 14f, col);
                c.Tri(x - 4f, LabelTop + 1f, x + 4f, LabelTop + 1f, x, LabelTop + 7f, col);
            }
        }
        float nx = X(0f, w);
        c.Quad(nx - 0.8f, LabelTop + 1f, 1.6f, BlockH + 18f, key);
        c.Tri(nx - 4f, LabelTop - 3f, nx + 4f, LabelTop - 3f, nx, LabelTop + 3f, key);
        c.Quad(0f, AxisY, w, 1f, hair);
        for (int i = 0; i < AxisAt.Length; i++) c.Quad(X(AxisAt[i], w) - 0.4f, AxisY, 0.8f, 4f, EnvInk.Role("ink-muted"));
    }
}
