using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Interactive Kit v2 3D model turntable plate with mouse-drag orbit, angle &amp; scale readouts,
/// and 4 orthographic preset buttons.
/// </summary>
internal sealed class EncyclopediaPreviewPlate : AvPart
{
    private const float ControlBarH = 26f;
    private static readonly string[] PresetLabels = { "3-QTR", "PORT", "PLAN", "HEAD-ON" };

    private readonly float plateHeight;
    private readonly AvFrame frame;
    private readonly Image plateBack;
    private readonly RawImage raw;
    private readonly TMP_Text emptyLabel, angleLabel, spanLabel, dragHint;
    private readonly AvControl[] presetBtns = new AvControl[4];
    private readonly AvModelPreview preview;

    public EncyclopediaPreviewPlate(RectTransform parent, string name, float height, int texW = 768, int texH = 384)
    {
        plateHeight = height;
        Rect = AvLay.Child(parent, name);

        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 4f;
        AvLay.Fill(frame.rectTransform);

        plateBack = AvLay.Solid(Rect, "Back", AvTheme.SurfaceSunken);
        var rawGo = new GameObject("Render", typeof(RectTransform), typeof(CanvasRenderer));
        rawGo.transform.SetParent(Rect, false);
        raw = rawGo.AddComponent<RawImage>();
        raw.raycastTarget = true;

        var dragger = rawGo.AddComponent<OrbitDragHandler>();
        dragger.OnOrbit = OnDragOrbit;

        preview = new AvModelPreview(raw, texW, texH);

        emptyLabel = AvText.Make(Rect, "Empty", AvTextRole.Micro, MfdStrings.Overlays.No3dPlate, TextAlignmentOptions.Center);
        angleLabel = AvText.Make(Rect, "Angle", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft);
        spanLabel = AvText.Make(Rect, "Span", AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopRight);
        dragHint = AvText.Make(Rect, "DragHint", AvTextRole.Micro, MfdStrings.Overlays.DragToOrbit, TextAlignmentOptions.BottomRight);
        emptyLabel.raycastTarget = angleLabel.raycastTarget = spanLabel.raycastTarget = dragHint.raycastTarget = false;

        for (int i = 0; i < 4; i++)
        {
            var view = (AvModelPreview.PresetView)i;
            presetBtns[i] = AvControl.Make(Rect, new AvControl.Spec(PresetLabels[i], () => SetPreset(view), AvButtonStyle.Quiet));
            presetBtns[i].SingleLine();
            presetBtns[i].Cue = AvUiCue.Press;
        }

        Restyle();
        SyncReadouts();
    }

    public void ShowUnit(EncyclopediaUnitRecord unit, bool resetAngle = true)
    {
        bool ok = unit != null && preview.Load(unit.Prefab, resetAngle);
        raw.enabled = ok;
        AvBind.Active(emptyLabel, !ok);
        SyncReadouts();
    }

    public void Dispose() => preview.Dispose();

    private void SetPreset(AvModelPreview.PresetView view)
    {
        preview.Look(view);
        SyncReadouts();
    }

    private void OnDragOrbit(Vector2 delta)
    {
        if (!preview.HasModel) return;
        preview.Orbit(delta.x * 0.55f, delta.y * 0.42f);
        SyncReadouts();
    }

    private void SyncReadouts()
    {
        bool has = preview.HasModel;
        AvText.Set(angleLabel, has ? preview.AngleReadout : string.Empty);
        AvText.Set(spanLabel, has && preview.SpanMetres > 0.1f
            ? "FRAME " + preview.SpanMetres.ToString("0.0", CultureInfo.InvariantCulture) + " M"
            : string.Empty);
        AvBind.Active(dragHint, has);
        AvModelPreview.PresetView? active = preview.ActivePreset;
        for (int i = 0; i < presetBtns.Length; i++)
        {
            presetBtns[i].Interactable = has;
            presetBtns[i].Latched = has && active.HasValue && (int)active.Value == i;
        }
    }

    public override float Measure(float width) => plateHeight + ControlBarH + 6f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float innerW = Mathf.Max(20f, s.W - 2f);
        AvLay.Place(plateBack.rectTransform, 1f, 1f, innerW, plateHeight);
        AvLay.Place(raw.rectTransform, 1f, 1f, innerW, plateHeight);
        AvLay.Place(emptyLabel.rectTransform, 8f, (plateHeight - 20f) * 0.5f, innerW - 16f, 20f);
        AvLay.Place(angleLabel.rectTransform, 8f, 6f, innerW * 0.55f, 16f);
        AvLay.Place(spanLabel.rectTransform, innerW * 0.45f, 6f, innerW * 0.55f - 8f, 16f);
        AvLay.Place(dragHint.rectTransform, innerW * 0.5f, plateHeight - 19f, innerW * 0.5f - 8f, 16f);

        preview.SetAspect(innerW / Mathf.Max(20f, plateHeight));
        SyncReadouts();

        float btnY = plateHeight + 4f;
        float gap = 3f;
        float btnW = (innerW - 6f - gap * 3f) * 0.25f;
        for (int i = 0; i < 4; i++)
            AvLay.Place(presetBtns[i].Rect, 4f + i * (btnW + gap), btnY, btnW, ControlBarH - 2f);
    }

    public override void Restyle()
    {
        frame.Paint(AvInk.Inert, AvInk.Hairline);
        frame.BracketColor = AvInk.Key;
        plateBack.color = AvInk.Inert;
        emptyLabel.color = AvInk.Dim;
        angleLabel.color = AvInk.Key;
        spanLabel.color = AvInk.Dim;
        dragHint.color = AvInk.Dim.WithAlpha(0.75f);
        for (int i = 0; i < presetBtns.Length; i++) presetBtns[i].Restyle();
        preview.Render();
    }

    private sealed class OrbitDragHandler : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        public Action<Vector2> OnOrbit;
        public void OnPointerDown(PointerEventData eventData) { }
        public void OnDrag(PointerEventData eventData) => OnOrbit?.Invoke(eventData.delta);
    }
}

/// <summary>
/// Comparative telemetry bar grid for Encyclopedia unit recognition cards.
/// Displays 1 or 2 columns of shelf-normalized progress bars with exact value, unit, and rank (#1/N).
/// </summary>
internal sealed class EncyclopediaSpecGrid : AvPart
{
    private const int MaxRows = 8;
    private const float RowH = 26f;
    private const float RowGap = 4f;
    private const float ColGap = 14f;

    private readonly bool twoColumns;
    private readonly TMP_Text[] labels = new TMP_Text[MaxRows];
    private readonly TMP_Text[] values = new TMP_Text[MaxRows];
    private readonly TMP_Text[] ranks = new TMP_Text[MaxRows];
    private readonly Image[] tracks = new Image[MaxRows];
    private readonly Image[] fills = new Image[MaxRows];
    private readonly float[] shares = new float[MaxRows];
    private int count;
    private AvSlot lastSlot;

    public EncyclopediaSpecGrid(RectTransform parent, string name, bool twoColumnLayout)
    {
        twoColumns = twoColumnLayout;
        Rect = AvLay.Child(parent, name);
        for (int i = 0; i < MaxRows; i++)
        {
            labels[i] = AvText.Make(Rect, "L" + i, AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopLeft, false);
            values[i] = AvText.Make(Rect, "V" + i, AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.TopRight, false);
            ranks[i] = AvText.Make(Rect, "R" + i, AvTextRole.Micro, string.Empty, TextAlignmentOptions.TopRight, false);
            labels[i].overflowMode = TextOverflowModes.Ellipsis;
            AvText.Fit(values[i], false);
            AvText.Fit(ranks[i], false);
            tracks[i] = AvLay.Solid(Rect, "T" + i, AvTheme.Hairline);
            fills[i] = AvLay.Solid(Rect, "F" + i, Color.clear);
            SetRowActive(i, false);
        }
        Restyle();
    }

    public void Bind(EncyclopediaLibrary lib, int shelf, EncyclopediaUnitRecord unit, int maxItems = MaxRows)
    {
        int prev = count;
        count = 0;
        if (unit != null && unit.Figures != null)
        {
            int limit = Mathf.Min(Mathf.Min(MaxRows, maxItems), unit.Figures.Length);
            for (int i = 0; i < limit; i++)
            {
                EncyclopediaFigure fig = unit.Figures[i];
                AvText.Set(labels[i], fig.Label);
                AvText.Set(values[i], fig.Unit.Length > 0 ? fig.Text + " " + fig.Unit : fig.Text);
                AvText.Set(ranks[i], lib.Rank(shelf, i, fig.Value));
                shares[i] = lib.Share(shelf, i, fig.Value);
                SetRowActive(i, true);
                count++;
            }
        }
        for (int i = count; i < MaxRows; i++) SetRowActive(i, false);
        if (prev != count) Changed();
        else if (lastSlot.W > 20f) Place(lastSlot);
    }

    private void SetRowActive(int i, bool active)
    {
        AvBind.Active(labels[i], active);
        AvBind.Active(values[i], active);
        AvBind.Active(ranks[i], active);
        AvBind.Active(tracks[i], active);
        AvBind.Active(fills[i], active);
    }

    public override float Measure(float width)
    {
        if (count <= 0) return 0f;
        int cols = twoColumns && width >= 460f ? 2 : 1;
        int rows = (count + cols - 1) / cols;
        return rows * RowH + Mathf.Max(0, rows - 1) * RowGap;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        if (count <= 0) return;
        int cols = twoColumns && s.W >= 460f ? 2 : 1;
        float colW = cols == 2 ? (s.W - ColGap) * 0.5f : s.W;
        int rowsPerCol = (count + cols - 1) / cols;

        for (int i = 0; i < count; i++)
        {
            int col = cols == 2 ? i / rowsPerCol : 0;
            int row = cols == 2 ? i % rowsPerCol : i;
            float x = col * (colW + ColGap);
            float y = row * (RowH + RowGap);

            float rankW = string.IsNullOrEmpty(ranks[i].text) ? 0f : 40f;
            float valW = 86f;
            float labW = Mathf.Max(40f, colW - valW - rankW - 6f);
            AvLay.Place(labels[i].rectTransform, x, y, labW, 16f);
            AvLay.Place(values[i].rectTransform, x + colW - rankW - valW - 2f, y, valW, 16f);
            AvLay.Place(ranks[i].rectTransform, x + colW - rankW, y + 1f, rankW, 15f);

            float barY = y + 19f;
            AvLay.Place(tracks[i].rectTransform, x, barY, colW, 3f);
            AvLay.Place(fills[i].rectTransform, x, barY, colW * shares[i], 3f);
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < MaxRows; i++)
        {
            labels[i].color = AvInk.Dim;
            values[i].color = AvInk.Ink;
            ranks[i].color = AvInk.Key;
            tracks[i].color = AvInk.Hairline.WithAlpha(0.55f);
            fills[i].color = AvInk.Select;
        }
    }
}
