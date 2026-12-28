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

/// <summary>
/// Framed picture box for a pilot portrait or squadron emblem in the cockpit pages; crops or fits the image and shows a
/// fallback word when there is none.
/// </summary>
internal sealed class AvPortrait : AvPart
{
    private const float FramePad = 2f;
    private readonly AvFrame frame;
    private readonly RectTransform viewport;
    private readonly Image image;
    private readonly TMP_Text fallback;
    private readonly float height;
    private Vector2 area;
    private WingPilot shownPilot;
    private int pilotLook = int.MinValue, pilotFaction = int.MinValue;
    private bool pilotSet;

    public bool RaisedBack;
    public bool Reticle;
    public bool Cover = true;

    public AvPortrait(RectTransform parent, string name, string fallbackWord = "No visual", float measuredHeight = AvGridTokens.Metric, float cornerRadius = 0f)
    {
        height = measuredHeight;
        Rect = AvLay.Child(parent, "Portrait " + name);
        frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = cornerRadius; frame.Stroke = 0f; AvLay.Fill(frame.rectTransform);
        viewport = AvLay.Child(Rect, "Viewport");
        viewport.gameObject.AddComponent<RectMask2D>();
        var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(viewport, false);
        image = go.AddComponent<Image>();
        image.type = Image.Type.Simple; image.preserveAspect = false; image.raycastTarget = false; image.enabled = false;
        fallback = AvText.Make(Rect, "Fallback", AvTextRole.Micro, fallbackWord, TextAlignmentOptions.Center, true);
        Restyle();
    }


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
        float areaW = area.x, areaH = area.y;
        float w = areaW, h = areaH, x = 0f, y = 0f;
        Sprite sprite = image.sprite;
        if (sprite != null && sprite.rect.width > 0f && sprite.rect.height > 0f && areaW > 0f && areaH > 0f)
        {
            float natW = sprite.rect.width;
            float natH = sprite.rect.height;
            float scale = Cover
                ? Mathf.Max(areaW / natW, areaH / natH)
                : Mathf.Min(areaW / natW, areaH / natH);
            w = natW * scale;
            h = natH * scale;
            x = (areaW - w) * 0.5f;
            // Bias slightly toward the upper third so tall portraits frame the pilot's face.
            y = Cover && h > areaH ? (areaH - h) * 0.28f : (areaH - h) * 0.5f;
        }
        AvBind.Place((RectTransform)image.transform, x, y, w, h);
    }

    public override float Measure(float width) => height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        area = new Vector2(Mathf.Max(0f, s.W - FramePad * 2f), Mathf.Max(0f, s.H - FramePad * 2f));
        AvLay.Place(viewport, FramePad, FramePad, area.x, area.y);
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
            frames[i] = AvFrame.Add(Rect, "Proof " + i, default(AvChamfer)); frames[i].Radius = 0f;
            var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(frames[i].rectTransform, false);
            images[i] = go.AddComponent<Image>();
            images[i].preserveAspect = true; images[i].raycastTarget = false; images[i].enabled = false;
            AvLay.Fill((RectTransform)go.transform, Inset);
            AvHit hit = AvHit.On(frames[i]);
            AvTip.Set(frames[i].rectTransform, help);
            hit.Hover = h => { hover[index] = h; Restyle(); };
            hit.Click = e => onPick?.Invoke(index);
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
        Color picked = AvInk.Select;
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i].SetBottomBar(hover[i] ? 2f : 0f, picked);
            frames[i].Paint(hover[i] ? AvInk.Raised : fill, Color.clear);
        }
    }
}

/// <summary>
/// Row of labelled figures on the PILOT page, such as fuel, score, deaths and next pick, each with an optional unit and
/// bar; wraps to fewer columns when narrow.
/// </summary>
internal sealed class SqdStatRow : AvPart
{
    private const float PadX = 9f, PadY = 6f, IconSize = 14f;

    private sealed class StatCell
    {
        public RectTransform Rect;
        public Image Rail;
        public TMP_Text Key, Icon, Value, Unit;
        public AvGaugeGraphic Gauge;
        public AvState State = AvState.Ready;
    }

    private readonly Image well;
    private readonly StatCell[] cells;
    private AvSlot lastSlot;
    private bool placed;
    public float CellHeight = 56f;

    public SqdStatRow(RectTransform parent, params (string Key, AvIcon Icon)[] items)
    {
        Rect = AvLay.Child(parent, "StatRow");
        well = AvLay.Solid(Rect, "Well", Color.clear);
        AvLay.Fill(well.rectTransform);
        int n = items != null ? items.Length : 0;
        cells = new StatCell[n];
        for (int i = 0; i < n; i++)
        {
            string keyText = items[i].Key ?? "";
            var c = new StatCell { Rect = AvLay.Child(Rect, "Stat " + keyText) };
            c.Rail = AvLay.Solid(c.Rect, "Rail", Color.clear);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Label, keyText);
            if (items[i].Icon != AvIcon.None) c.Icon = AvIcons.Make(c.Rect, items[i].Icon, IconSize, Color.white);
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.Display, "");
            c.Unit = AvText.Make(c.Rect, "Unit", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(c.Key, false);
            AvText.Fit(c.Value, false);
            AvText.Fit(c.Unit, false);

            c.Gauge = SqdTone.MakeSegments(c.Rect, "Gauge", 10, 1.5f);
            c.Gauge.enabled = false;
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
        if (c.Gauge.enabled != showGauge) c.Gauge.enabled = showGauge;
        AvBind.Active(c.Gauge, showGauge);
        if (showGauge)
        {
            if (!hadGauge) PaintGauge(c);
            c.Gauge.Value = fill01;
        }
        if ((changed || hadUnit != (c.Unit.text.Length > 0) || hadGauge != showGauge) && placed) PlaceCell(index, lastSlot);
        if (c.State != state)
        {
            c.State = state;
            RestyleCell(c);
        }
    }


    private int Columns(float width)
    {
        int fit = Mathf.Clamp(Mathf.FloorToInt(width / 105f), 1, Mathf.Max(1, cells.Length));
        return cells.Length == 4 && fit == 3 ? 2 : fit;
    }

    public override float Measure(float width)
    {
        int columns = Columns(width);
        return (cells.Length + columns - 1) / columns * CellHeight;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        placed = true;
        for (int i = 0; i < cells.Length; i++) PlaceCell(i, s);
    }

    private void PlaceCell(int i, AvSlot s)
    {
        int columns = Columns(s.W);
        float w = s.W / columns;
        StatCell c = cells[i];
        AvLay.Place(c.Rect, i % columns * w, i / columns * CellHeight, w, CellHeight);
        AvLay.Place(c.Rail.rectTransform, 0f, 7f, 1f, CellHeight - 14f);
        AvBind.Active(c.Rail, i % columns != 0);
        float innerW = Mathf.Max(0f, w - 2f * PadX);
        if (c.Icon != null)
        {
            AvLay.Place(c.Key.rectTransform, PadX, PadY, Mathf.Max(0f, innerW - IconSize - 4f), 14f);
            AvLay.Place(c.Icon.rectTransform, w - PadX - IconSize + 2f, PadY - 2f, IconSize, IconSize);
        }
        else
        {
            AvLay.Place(c.Key.rectTransform, PadX, PadY, innerW, 14f);
        }
        bool hasUnit = c.Unit.text.Length > 0;
        bool hasGauge = c.Gauge.gameObject.activeSelf;
        if (hasGauge)
        {
            float unitW = hasUnit ? Mathf.Min(innerW * 0.45f, AvText.Width(c.Unit) + 4f) : 0f;
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, Mathf.Max(0f, innerW - unitW - (hasUnit ? 6f : 0f)), 26f);
            c.Unit.alignment = TextAlignmentOptions.MidlineRight;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX + innerW - unitW, PadY + 21f, unitW, 16f);
            AvLay.Place((RectTransform)c.Gauge.transform, PadX, CellHeight - 7f, innerW, 3f);
        }
        else
        {
            float valueH = hasUnit ? 18f : Mathf.Min(26f, Mathf.Max(18f, CellHeight - (PadY + 13f) - 2f));
            AvLay.Place(c.Value.rectTransform, PadX, PadY + 13f, innerW, valueH);
            c.Unit.alignment = TextAlignmentOptions.MidlineLeft;
            c.Unit.gameObject.SetActive(hasUnit);
            if (hasUnit) AvLay.Place(c.Unit.rectTransform, PadX, CellHeight - 19f, innerW, 16f);
        }
    }

    public override void Restyle()
    {
        well.color = AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);
        for (int i = 0; i < cells.Length; i++) RestyleCell(cells[i]);
    }

    private static void RestyleCell(StatCell c)
    {
        Color select = AvInk.Select;
        Color stateInk = AvInk.State(c.State);
        c.Rail.color = AvInk.Hairline;
        c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.Disabled);
        if (c.Icon != null)
        {
            c.Icon.color = c.State == AvState.Caution || c.State == AvState.Danger ? stateInk.WithAlpha(0.80f)
                : c.State == AvState.Ready ? select.WithAlpha(0.75f)
                : c.State == AvState.Info ? stateInk.WithAlpha(0.75f)
                : AvInk.Muted.WithAlpha(0.72f);
        }
        c.Value.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
        c.Unit.color = c.State == AvState.Caution || c.State == AvState.Danger
            ? stateInk
            : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
        if (c.Gauge.gameObject.activeSelf) PaintGauge(c);
    }

    private static void PaintGauge(StatCell c)
    {
        Color track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        Color fill = AvStyleHost.FuiFill("metric-fill", c.State, AvTheme.Accent);
        if (c.Gauge.Track == track && c.Gauge.FillColor == fill && c.Gauge.FillEnd == fill) return;
        c.Gauge.Track = track;
        c.Gauge.FillColor = fill;
        c.Gauge.FillEnd = fill;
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

    public SqdStudioStepper(RectTransform parent, AvIcon icon, string labelText, Func<string> valueText, Action onMinus, Action onPlus, float valueMax = 78f)
    {
        Rect = AvLay.Child(parent, "StudioStepper " + labelText);
        chrome = new AvRowChrome(Rect, default, withRail: true);
        chrome.Frame.Radius = 0f;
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
        Color picked = AvInk.Select;
        Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);

        chrome.PaintCustom(hover ? raised : surface, Color.clear, hover ? picked : Color.clear);
        badge.color = hover ? picked : AvInk.Dim;
        stepper.Restyle();
    }
}

internal sealed class SqdAceEmptyView : AvPart
{
    private readonly AvFrame frame;
    private readonly MfdPlateArt art;
    private readonly TMP_Text icon, title, hint;

    public SqdAceEmptyView(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "AceEmpty");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Shade = 0.04f;
        frame.raycastTarget = false;
        AvLay.Fill(frame.rectTransform);
        art = AvLay.Child(Rect, "Art").gameObject.AddComponent<MfdPlateArt>();
        MfdPlates.Apply(art, MfdPlate.Flight);
        icon = AvIcons.Make(Rect, AvIcon.Skull, 16f, Color.white);
        icon.raycastTarget = false;
        title = AvText.Make(Rect, "Status", AvTextRole.Head, MfdStrings.Squadron.NoAceWingsOnRecord, TextAlignmentOptions.MidlineLeft);
        title.raycastTarget = false;
        AvText.Fit(title, false);
        hint = AvText.Make(Rect, "Hint", AvTextRole.ProseSmall, MfdStrings.Squadron.NoAceWingsHint, TextAlignmentOptions.TopLeft, wrap: true);
        hint.raycastTarget = false;
        Restyle();
    }

    public override float Measure(float width) => 56f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float artW = s.W >= 320f && AvConsoleLook.Art && art.texture != null ? 74f : 0f;
        art.enabled = artW > 0f;
        if (art.enabled) AvLay.Place(art.rectTransform, s.W - artW - 2f, 2f, artW, s.H - 4f);
        float textW = Mathf.Max(60f, s.W - 44f - artW);
        AvLay.Place(icon.rectTransform, 12f, 12f, 16f, 16f);
        AvLay.Place(title.rectTransform, 34f, 9f, textW, 20f);
        AvLay.Place(hint.rectTransform, 34f, 29f, textW, s.H - 34f);
    }

    public override void Restyle()
    {
        frame.Paint(AvInk.Surface.WithAlpha(0.75f), AvInk.Hairline.WithAlpha(0.55f));
        frame.SetLeftBar(2f, AvInk.Select.WithAlpha(0.65f));
        frame.SetBracket(5f, AvInk.Select.WithAlpha(0.45f));
        art.color = MfdPlates.Tint(background: true).WithAlpha(0.32f);
        icon.color = AvInk.Select.WithAlpha(0.85f);
        title.color = AvInk.Dim;
        hint.color = AvInk.Muted;
    }
}
