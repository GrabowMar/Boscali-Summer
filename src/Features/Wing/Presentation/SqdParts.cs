using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class SqdTone
{
    public static Color Rail(AvState state)
    {
        switch (state)
        {
            case AvState.Ready: return AvTheme.RailReady;
            case AvState.Caution: return AvTheme.RailCaution;
            case AvState.Danger: return AvTheme.RailDanger;
            case AvState.Info: return AvTheme.RailInfo;
            default: return AvTheme.RailInert;
        }
    }

    public static Color Text(AvState state)
    {
        if (state == AvState.Info) return AvStyleHost.FuiInk("chip info", AvTheme.RailInfo);
        return AvStyleHost.FuiInk(state == AvState.Inert ? "row-value" : "row-value " + AvStates.Class(state), AvTheme.TextPrimary);
    }

    public static Color Select => AvStyleHost.FuiBorder("cell", AvTheme.Selected, "on");

    public static AvIcon Glyph(AvState state)
    {
        switch (state)
        {
            case AvState.Ready: return AvIcon.CircleCheck;
            case AvState.Caution: return AvIcon.AlertTriangle;
            case AvState.Danger: return AvIcon.AlertCircle;
            default: return AvIcon.Circle;
        }
    }

    public static AvGaugeGraphic MakeBar(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<AvGaugeGraphic>();
        g.Shape = AvGaugeShape.Bar;
        g.Track = AvTheme.Hairline;
        g.raycastTarget = false;
        return g;
    }

    public static AvGaugeGraphic MakeSegments(RectTransform parent, string name, int segments = 10, float gap = 1.5f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<AvGaugeGraphic>();
        g.Shape = AvGaugeShape.Segments;
        g.Segments = segments;
        g.SegmentGap = gap;
        g.Track = AvTheme.Hairline;
        g.raycastTarget = false;
        return g;
    }

    public static void SetBar(AvGaugeGraphic bar, float value, Color fill, Color? track = null)
    {
        if (bar == null) return;
        Color nextTrack = track ?? AvTheme.Hairline;
        Color nextEnd = bar.Shape == AvGaugeShape.Segments ? Color.Lerp(fill, Color.white, 0.25f) : fill;
        bool colorChanged = bar.FillColor != fill || bar.FillEnd != nextEnd || bar.Track != nextTrack;
        if (colorChanged)
        {
            bar.Track = nextTrack;
            bar.FillColor = fill;
            bar.FillEnd = nextEnd;
            bar.SetVerticesDirty();
        }
        bar.Value = value;
    }
}

internal sealed class AvPortrait : AvPart
{
    private readonly AvFrame frame;
    private readonly Image image;
    private readonly TMP_Text fallback;
    private readonly float height;
    private Vector2 area;
    private WingPilot shownPilot;
    private int pilotLook = int.MinValue, pilotFaction = int.MinValue;
    private bool pilotSet;

    public bool RaisedBack;
    public bool Reticle;

    public AvPortrait(RectTransform parent, string name, string fallbackWord = "NO VISUAL", float measuredHeight = AvGridTokens.Metric, float cornerRadius = 4f)
    {
        height = measuredHeight;
        Rect = AvLay.Child(parent, "Portrait " + name);
        frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = cornerRadius; frame.Stroke = 0f; AvLay.Fill(frame.rectTransform);
        var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        image = go.AddComponent<Image>();
        image.type = Image.Type.Simple; image.preserveAspect = true; image.raycastTarget = false; image.enabled = false;
        fallback = AvText.Make(Rect, "Fallback", AvTextRole.Micro, fallbackWord, TextAlignmentOptions.Center, true);
        Restyle();
    }

    public float Radius { get => frame.Radius; set { frame.Radius = value; frame.SetVerticesDirty(); } }

    public string Help { set { frame.raycastTarget = value != null; AvHelpTip.Attach(frame.gameObject, value); } }

    public void Set(Sprite sprite)
    {
        pilotSet = false;
        if (image.sprite != sprite) image.sprite = sprite;
        bool has = sprite != null;
        if (image.enabled != has) image.enabled = has;
        AvBind.Active(fallback, !has);
        PlaceImage();
    }

    public void SetPilot(WingPilot pilot)
    {
        int currentFaction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
        if (pilotSet && ReferenceEquals(pilot, shownPilot) && pilotLook == WingPilotRoster.LookVersion && pilotFaction == currentFaction) return;
        pilotSet = true; shownPilot = pilot; pilotLook = WingPilotRoster.LookVersion; pilotFaction = currentFaction;
        Sprite s = PilotPortrait.For(pilot);
        if (image.sprite != s) image.sprite = s;
        bool has = s != null;
        if (image.enabled != has) image.enabled = has;
        AvBind.Color(image, pilot != null ? Color.white : Color.white.WithAlpha(0.3f));
        AvBind.Active(fallback, !has);
        PlaceImage();
    }

    private void PlaceImage()
    {
        float w = area.x, h = area.y;
        Sprite sprite = image.sprite;
        if (sprite != null && sprite.rect.height > 0f && w > 0f && h > 0f)
        {
            float aspect = sprite.rect.width / sprite.rect.height;
            if (w / h > aspect) w = h * aspect; else h = w / aspect;
        }
        AvBind.Place((RectTransform)image.transform, 3f + (area.x - w) * .5f, 3f + (area.y - h) * .5f, w, h);
    }

    public override float Measure(float width) => height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        area = new Vector2(Mathf.Max(0f, s.W - 6f), Mathf.Max(0f, s.H - 6f));
        PlaceImage();
        AvBind.Place(fallback.rectTransform, 4f, 4f, s.W - 8f, s.H - 8f);
    }

    public override void Restyle()
    {
        Color fill = RaisedBack ? AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised) : AvStyleHost.FuiColor("inert", AvTheme.Hairline);
        frame.SetBracket(Reticle ? 5f : 0f, Reticle ? AvInk.Select.WithAlpha(0.55f) : Color.clear);
        frame.Paint(fill, Color.clear);
        AvBind.Color(fallback, AvInk.Muted);
    }
}

internal sealed class SqdProofStrip : AvPart
{
    private const float Height = 92f, Inset = 6f;
    private readonly AvFrame[] frames;
    private readonly Image[] images;
    private readonly bool[] hover;

    public SqdProofStrip(RectTransform parent, int count, Action<int> onPick, string help)
    {
        Rect = AvLay.Child(parent, "Proofs");
        frames = new AvFrame[count]; images = new Image[count]; hover = new bool[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            frames[i] = AvFrame.Add(Rect, "Proof " + i, default(AvChamfer)); frames[i].Radius = 4f;
            var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(frames[i].rectTransform, false);
            images[i] = go.AddComponent<Image>();
            images[i].preserveAspect = true; images[i].raycastTarget = false; images[i].enabled = false;
            AvLay.Fill((RectTransform)go.transform, Inset);
            AvHit hit = AvHit.On(frames[i]);
            hit.Hover = h => { hover[index] = h; Restyle(); };
            hit.Click = e => onPick?.Invoke(index);
            AvHelpTip.Attach(frames[i].gameObject, help);
        }
        Restyle();
    }

    public void Set(int index, Sprite sprite)
    {
        if (index < 0 || index >= images.Length || images[index].sprite == sprite) return;
        images[index].sprite = sprite; images[index].enabled = sprite != null;
    }

    public override float Measure(float width) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float cell = AvFlowMath.ColumnWidth(s.W, frames.Length, AvGridTokens.Gap);
        for (int i = 0; i < frames.Length; i++) AvLay.Place(frames[i].rectTransform, i * (cell + AvGridTokens.Gap), 0f, cell, s.H);
    }

    public override void Restyle()
    {
        Color fill = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        Color idleBracket = AvInk.Frame.WithAlpha(0.45f);
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i].Stroke = hover[i] ? 1f : 0f;
            frames[i].SetBracket(hover[i] ? 4.5f : 3.5f, hover[i] ? picked : idleBracket);
            frames[i].SetLeftBar(hover[i] ? 2f : 0f, hover[i] ? picked : Color.clear);
            frames[i].Paint(fill, hover[i] ? picked : Color.clear);
        }
    }
}

internal sealed class SqdStatRow : AvPart
{
    private const float PadX = 12f, PadY = 8f, IconSize = 16f;

    private sealed class StatCell
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public Image Rail;
        public TMP_Text Key, Icon, Value, Unit;
        public AvGaugeGraphic Gauge;
        public AvHelpTip Tip;
        public AvState State = AvState.Ready;
    }

    private readonly StatCell[] cells;
    private AvSlot lastSlot;
    private bool placed;
    public float CellHeight = 62f;

    public SqdStatRow(RectTransform parent, params (string Key, AvIcon Icon)[] items)
    {
        Rect = AvLay.Child(parent, "StatRow");
        int n = items != null ? items.Length : 0;
        cells = new StatCell[n];
        for (int i = 0; i < n; i++)
        {
            string keyText = items[i].Key ?? "";
            var c = new StatCell { Rect = AvLay.Child(Rect, "Stat " + keyText) };
            c.Frame = AvFrame.Add(c.Rect, "Frame", default);
            c.Frame.Radius = 4f; c.Frame.Stroke = 0f; c.Frame.Bracket = 3.5f;
            AvLay.Fill(c.Frame.rectTransform);
            c.Rail = AvLay.Solid(c.Rect, "Rail", Color.clear);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Label, keyText);
            c.Icon = AvIcons.Make(c.Rect, items[i].Icon, IconSize, Color.white);
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.Display, "");
            c.Unit = AvText.Make(c.Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(c.Key, false);
            AvText.Fit(c.Value, false);
            AvText.Fit(c.Unit, false);

            c.Gauge = SqdTone.MakeSegments(c.Rect, "Gauge", 10, 1.5f);
            c.Gauge.gameObject.SetActive(false);

            cells[i] = c;
        }
        Restyle();
    }

    public static SqdStatRow AddTo(AvFlow flow, params (string Key, AvIcon Icon)[] items) =>
        flow.Add(new SqdStatRow(flow.Content, items));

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
        lastSlot = s;
        placed = true;
        for (int i = 0; i < cells.Length; i++) PlaceCell(i, s);
    }

    private void PlaceCell(int i, AvSlot s)
    {
        float w = AvFlowMath.ColumnWidth(s.W, cells.Length, 8f);
        StatCell c = cells[i];
        AvLay.Place(c.Rect, i * (w + 8f), 0f, w, s.H);
        AvLay.Place(c.Rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        float innerW = Mathf.Max(0f, w - 2f * PadX);
        AvLay.Place(c.Key.rectTransform, PadX, PadY, Mathf.Max(0f, innerW - IconSize - 4f), 14f);
        AvLay.Place(c.Icon.rectTransform, w - PadX - IconSize + 2f, PadY - 2f, IconSize, IconSize);
        bool hasUnit = c.Unit.text.Length > 0;
        bool hasGauge = c.Gauge.gameObject.activeSelf;
        if (hasGauge)
        {
            float unitW = hasUnit ? Mathf.Min(innerW * 0.45f, AvText.Width(c.Unit) + 4f) : 0f;
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, innerW - unitW - (hasUnit ? 6f : 0f)), 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineRight;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX + innerW - unitW, PadY + 21f, unitW, 16f);
            AvLay.Place((RectTransform)c.Gauge.transform, PadX, s.H - 10f, innerW, 5f);
        }
        else
        {
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, innerW, 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineLeft;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX, s.H - 22f, innerW, 16f);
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
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color stateInk = AvInk.State(c.State);
        c.Frame.Stroke = edge.a > 0f ? 1f : 0f;
        c.Frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
        Color bracketColor = c.State == AvState.Caution || c.State == AvState.Danger ? stateInk.WithAlpha(0.70f)
            : c.State == AvState.Ready ? select.WithAlpha(0.60f)
            : c.State == AvState.Info ? stateInk.WithAlpha(0.60f)
            : hairline.WithAlpha(0.55f);
        c.Frame.SetBracket(3.5f, bracketColor);
        c.Frame.Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
        c.Rail.color = c.State == AvState.Inert ? Color.clear : stateInk.WithAlpha(0.85f);
        c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        c.Icon.color = c.State == AvState.Caution || c.State == AvState.Danger ? stateInk.WithAlpha(0.80f)
            : c.State == AvState.Ready ? select.WithAlpha(0.75f)
            : c.State == AvState.Info ? stateInk.WithAlpha(0.75f)
            : AvInk.Muted.WithAlpha(0.72f);
        c.Value.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        c.Unit.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        Color fill = AvStyleHost.FuiFill("metric-fill", c.State, AvTheme.Accent);
        c.Gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        c.Gauge.FillColor = fill;
        c.Gauge.FillEnd = Color.Lerp(fill, Color.white, 0.25f);
        c.Gauge.SetVerticesDirty();
    }
}

internal sealed class SqdStudioStepper : AvPart
{
    private const float PadX = 8f, PadY = 3f, IconSize = 14f;
    private readonly AvRowChrome chrome;
    private readonly TMP_Text badge;
    private readonly AvStepper stepper;
    private bool hover;

    public AvControl Minus => stepper.Minus;
    public AvControl Plus => stepper.Plus;

    public SqdStudioStepper(RectTransform parent, AvIcon icon, string labelText, Func<string> valueText, Action onMinus, Action onPlus, float valueMax = 78f)
    {
        Rect = AvLay.Child(parent, "StudioStepper " + labelText);
        chrome = new AvRowChrome(Rect, default, withRail: true);
        chrome.Frame.Radius = 4f;
        badge = AvIcons.Make(Rect, icon, IconSize, Color.white);
        stepper = new AvStepper(Rect, labelText, valueText, onMinus, onPlus) { Parent = this, ValueMax = valueMax };
        AvHit hit = AvHit.On(chrome.Frame);
        hit.Hover = h => { hover = h; Restyle(); };
        Restyle();
    }

    public void Refresh() => stepper.Refresh();

    public override float Measure(float width) => stepper.Measure(Mathf.Max(60f, width - PadX - IconSize - 10f)) + 2f * PadY;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        chrome.Place(s.H, railWidth: 2.5f);
        AvLay.Place(badge.rectTransform, PadX, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        float sx = PadX + IconSize + 6f;
        stepper.Place(new AvSlot(sx, PadY, Mathf.Max(60f, s.W - sx - PadX), Mathf.Max(20f, s.H - 2f * PadY)));
    }

    public override void Restyle()
    {
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        chrome.Frame.SetBracket(3.5f, hover ? picked.WithAlpha(0.75f) : AvInk.Frame.WithAlpha(0.4f));
        chrome.PaintCustom(hover ? Color.Lerp(surface, raised, 0.45f) : surface, hover ? picked.WithAlpha(0.35f) : Color.clear,
            hover ? picked : picked.WithAlpha(0.6f));
        badge.color = hover ? picked : picked.WithAlpha(0.8f);
        stepper.Restyle();
    }
}

internal sealed class SqdAceEmptyView : AvPart
{
    private const float Pad = 10f, ArtW = 68f, ArtH = 50f, MinH = 62f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly AvVector reticle;
    private readonly TMP_Text title, sub;
    private float width = 320f;

    public SqdAceEmptyView(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "AceEmpty");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 3.5f;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        reticle = AvVector.Create(Rect, "TargetWings", 96);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, "NO ACE WINGS ON RECORD", TextAlignmentOptions.TopLeft);
        AvText.Fit(title, false);
        sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall,
            "Aces are filed here as you meet them. An ace kill earns +1 skill point.",
            TextAlignmentOptions.TopLeft, true);
        Restyle();
    }

    private float TextW(float w) => Mathf.Max(80f, w - Pad - ArtW - 12f - Pad);

    public override float Measure(float width) => Mathf.Max(MinH, Pad + 18f + 2f + AvText.Height(sub, TextW(width)) + Pad);

    public override void Place(AvSlot s)
    {
        base.Place(s);
        width = s.W;
        AvLay.Place(rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        float tx = Pad + ArtW + 12f, tw = TextW(s.W);
        AvLay.Place(title.rectTransform, tx, Pad, tw, 18f);
        AvLay.Place(sub.rectTransform, tx, Pad + 20f, tw, Mathf.Max(16f, s.H - Pad - 20f - Pad));
        DrawReticle(s.H);
    }

    private void DrawReticle(float h)
    {
        AvQuadBuffer b = reticle.Buffer;
        b.Clear();
        float cx = Pad + ArtW * 0.5f;
        float cy = h * 0.5f;
        Rgba ringC = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.75f).ToRgba();
        Rgba brkC = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.65f).ToRgba();
        Rgba wingC = AvStyleHost.FuiColor("caution", AvTheme.RailCaution).WithAlpha(0.60f).ToRgba();
        Rgba pipC = AvStyleHost.FuiColor("danger", AvTheme.RailDanger).WithAlpha(0.70f).ToRgba();

        AvStrokes.Bracket(b, Pad + 4f, cy - ArtH * 0.5f + 2f, ArtW - 8f, ArtH - 4f, 7f, 1.1f, brkC);
        AvStrokes.DashedRing(b, cx, cy, 19f, 16, 0.55f, 0.9f, ringC);
        AvStrokes.Line(b, cx - 24f, cy, cx - 14f, cy, 0.9f, ringC);
        AvStrokes.Line(b, cx + 14f, cy, cx + 24f, cy, 0.9f, ringC);
        AvStrokes.Line(b, cx, cy + 14f, cx, cy + 22f, 0.9f, ringC);
        AvStrokes.Line(b, cx, cy - 22f, cx, cy - 14f, 0.9f, ringC);

        // Swept target-wings silhouette inside the optical sight
        AvStrokes.Line(b, cx, cy + 9f, cx - 13f, cy - 4f, 1.4f, wingC);
        AvStrokes.Line(b, cx - 13f, cy - 4f, cx - 4f, cy - 2f, 1.2f, wingC);
        AvStrokes.Line(b, cx - 4f, cy - 2f, cx - 5f, cy - 8f, 1.2f, wingC);
        AvStrokes.Line(b, cx - 5f, cy - 8f, cx, cy - 5.5f, 1.2f, wingC);
        AvStrokes.Line(b, cx, cy - 5.5f, cx + 5f, cy - 8f, 1.2f, wingC);
        AvStrokes.Line(b, cx + 5f, cy - 8f, cx + 4f, cy - 2f, 1.2f, wingC);
        AvStrokes.Line(b, cx + 4f, cy - 2f, cx + 13f, cy - 4f, 1.2f, wingC);
        AvStrokes.Line(b, cx + 13f, cy - 4f, cx, cy + 9f, 1.4f, wingC);
        AvStrokes.Diamond(b, cx, cy + 1f, 3f, 1.1f, pipC);
        reticle.Commit();
    }

    public override void Restyle()
    {
        frame.SetBracket(3.5f, AvInk.Frame.WithAlpha(0.55f));
        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);
        rail.color = AvInk.Hairline;
        title.color = AvInk.Ink;
        sub.color = AvInk.Dim;
        if (width > 0f) DrawReticle(Measure(width));
    }
}
