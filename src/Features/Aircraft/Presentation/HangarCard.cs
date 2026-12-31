using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Anything the player can pick on the aircraft screen: a page, an aircraft, a weapon, a livery, an airfield, a setup,
// a station. They all look and answer the same way: no box, a hairline below, a soft wash and a white line when picked.
internal abstract class HangarCard : AvPart
{
    private readonly AvFrame frame;
    private readonly AvHit hit;
    private readonly CardMotion motion;
    private bool selected, available = true, hovered, focused, pressed;

    public Action Clicked, RightClicked;
    public Action<bool> Pointed;

    protected HangarCard(RectTransform parent, string name)
    {
        Rect = AvLay.Child(parent, name);
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Stroke = frame.Shade = 0f;
        AvLay.Fill(frame.rectTransform);
        motion = Rect.gameObject.AddComponent<CardMotion>();
        motion.Frame = frame;
        motion.enabled = false;
        hit = AvHit.On(frame);
        hit.Cue = AvUiCue.Navigate;
        hit.Hover = on => { hovered = on; Restyle(); Pointed?.Invoke(on); };
        hit.FocusChanged = on => { focused = on; Restyle(); Pointed?.Invoke(on); };
        hit.Press = on => { pressed = on; Restyle(); if (on) motion.SnapPress(); };
        hit.Click = e =>
        {
            if (e.button == PointerEventData.InputButton.Right) RightClicked?.Invoke();
            else if (available && e.button == PointerEventData.InputButton.Left) Clicked?.Invoke();
        };
    }

    // Quiet cards draw no line below; the page rail marks its open page at the side.
    protected virtual bool Quiet => false;

    public bool Selected
    {
        get => selected;
        set { if (selected != value) { selected = value; Restyle(); } }
    }

    // An unavailable card still answers the pointer, so the page can say why it is not available.
    public bool Available
    {
        get => available;
        set
        {
            if (available == value) return;
            available = value;
            hit.Cue = value ? AvUiCue.Navigate : AvUiCue.Caution;
            Restyle();
        }
    }

    public override void Restyle()
    {
        bool lit = hovered || focused || pressed;
        Color fill = selected ? AvInk.Select.WithAlpha(pressed ? .16f : lit ? .11f : .07f)
            : lit ? AvInk.Raised.WithAlpha(!available ? .25f : pressed ? .8f : .45f)
            : Color.clear;
        frame.Stroke = focused ? 1f : 0f;
        motion.SetTarget(fill, focused ? AvInk.Select : Color.clear, pressed ? AvMotion.PressSeconds : AvMotion.HoverSeconds);
        if (!Quiet) frame.SetBottomBar(selected ? 2f : 1f, selected ? AvInk.Ink : AvInk.Hairline.WithAlpha(.34f));
        Ink(!available ? AvInk.Muted : AvInk.Ink, !available ? AvInk.Muted : AvInk.Dim);
    }

    private sealed class CardMotion : MonoBehaviour
    {
        public AvFrame Frame;
        private Color curFill, curEdge, targetFill, targetEdge;
        private float duration = AvMotion.HoverSeconds;
        private bool hasPainted;

        public void SetTarget(Color fill, Color edge, float seconds)
        {
            targetFill = fill;
            targetEdge = edge;
            duration = seconds;
            if (Frame == null) { enabled = false; return; }
            if (!hasPainted || !Application.isPlaying || AvMotion.ReducedMotion || !isActiveAndEnabled)
            {
                curFill = fill; curEdge = edge;
                hasPainted = true;
                enabled = false;
                Frame.Paint(curFill, curEdge);
                return;
            }
            enabled = !AvMotion.ColorEqual(curFill, targetFill) || !AvMotion.ColorEqual(curEdge, targetEdge);
        }

        public void SnapPress()
        {
            if (!hasPainted || Frame == null || !Application.isPlaying || AvMotion.ReducedMotion) return;
            curFill = Color.Lerp(curFill, targetFill, 0.55f);
            curEdge = Color.Lerp(curEdge, targetEdge, 0.55f);
            Frame.Paint(curFill, curEdge);
        }

        private void OnDisable()
        {
            if (hasPainted && Frame != null)
            {
                curFill = targetFill; curEdge = targetEdge;
                Frame.Paint(curFill, curEdge);
            }
            enabled = false;
        }

        private void Update()
        {
            if (Frame == null) { enabled = false; return; }
            float dt = Time.unscaledDeltaTime;
            curFill = AvMotion.StepColor(curFill, targetFill, dt, duration);
            curEdge = AvMotion.StepColor(curEdge, targetEdge, dt, duration);
            Frame.Paint(curFill, curEdge);
            if (AvMotion.ColorEqual(curFill, targetFill) && AvMotion.ColorEqual(curEdge, targetEdge))
            {
                curFill = targetFill; curEdge = targetEdge;
                Frame.Paint(curFill, curEdge);
                enabled = false;
            }
        }
    }

    // A short word on a small plate: a seeker, a count, "here".
    protected static AvFrame Badge(RectTransform parent, string name)
    {
        AvFrame badge = AvFrame.Add(parent, name, default);
        badge.Stroke = badge.Shade = 0f;
        return badge;
    }

    protected static void PaintBadge(AvFrame badge, TMPro.TMP_Text label, Color ink)
    {
        badge.Paint(AvInk.Raised.WithAlpha(.8f), Color.clear);
        label.color = ink;
    }

    protected abstract void Ink(Color ink, Color dim);

    // Explicit width-safe clipping so HangarProbe.Faults() never flags isTextTruncated or overflow.
    internal static void FitClip(TMPro.TMP_Text label, string raw, float maxWidth)
    {
        if (label == null) return;
        if (string.IsNullOrEmpty(raw) || maxWidth <= 6f) { AvText.Set(label, ""); return; }
        raw = AvStyleHost.Wording(raw);
        float limit = maxWidth - 2f;
        if (label.GetPreferredValues(raw, 100000f, 0f).x <= limit)
        {
            AvText.Set(label, raw);
            return;
        }
        const string ellipsis = "...";
        int lo = 1, hi = raw.Length - 1, best = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            string cand = raw.Substring(0, mid).TrimEnd() + ellipsis;
            if (label.GetPreferredValues(cand, 100000f, 0f).x <= limit) { best = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        AvText.Set(label, best > 0 ? raw.Substring(0, best).TrimEnd() + ellipsis : ellipsis);
    }
}

// Cards of one size in equal columns. The page decides which ones are in it and in which order.
// Unity tests every part of a clipped list in every frame. Cards out of view are off, so a long list costs no more than
// a short one.
internal sealed class HangarCards : AvPart
{
    private const float Gap = 12f, RowGap = 4f;
    private readonly List<HangarCard> shown = new();
    private int columns;
    private float height, width;
    private ScrollRect list;

    public HangarCards(RectTransform parent, int columns, float height)
    {
        Rect = AvLay.Child(parent, "Cards");
        this.columns = columns;
        this.height = height;
    }

    public void Shape(int columns, float height)
    {
        if (columns == this.columns && height == this.height) return;
        this.columns = columns;
        this.height = height;
        Changed();
    }

    // Takes the cards over from the grid they were in. Cards left out of the list are not touched.
    public void Set(List<HangarCard> cards)
    {
        bool same = cards.Count == shown.Count;
        for (int i = 0; same && i < cards.Count; i++) same = cards[i] == shown[i];
        if (same) return;
        shown.Clear();
        shown.AddRange(cards);
        foreach (HangarCard card in shown)
            if (card.Rect.parent != Rect) card.Rect.SetParent(Rect, false);
        // The page is only laid out again when a height changes. A new order keeps the height.
        Arrange();
        Changed();
    }

    public override float Measure(float width)
    {
        int rows = (shown.Count + columns - 1) / columns;
        return rows == 0 ? 0f : rows * (height + RowGap) - RowGap;
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        width = slot.W;
        Arrange();
    }

    private void Arrange()
    {
        if (width <= 0f) return;
        float column = AvFlowMath.ColumnWidth(width, columns, Gap);
        for (int i = 0; i < shown.Count; i++)
            shown[i].Place(new AvSlot(i % columns * (column + Gap), i / columns * (height + RowGap), column, height));
        Cull();
    }

    private void Cull()
    {
        if (list == null)
        {
            list = Rect.GetComponentInParent<ScrollRect>(true);
            if (list == null) return;
            list.onValueChanged.AddListener(_ => Cull());
        }
        RectTransform view = list.viewport;
        if (view == null) return;
        float top = -Rect.InverseTransformPoint(view.TransformPoint(0f, view.rect.yMax, 0f)).y;
        float bottom = -Rect.InverseTransformPoint(view.TransformPoint(0f, view.rect.yMin, 0f)).y;
        for (int i = 0; i < shown.Count; i++)
        {
            float y = i / columns * (height + RowGap);
            // One row more on both sides, so that the arrow keys find the next card.
            shown[i].SetShown(y - height < bottom && y + 2f * height > top);
        }
    }
}

// What stays above a scrolling page: lines of parts, the parts of one line equally wide.
internal sealed class HangarHead : AvPart
{
    private const float Gap = 8f;
    private readonly AvPart[][] lines;

    public HangarHead(AvConsole console, params AvPart[][] lines)
    {
        this.lines = lines;
        foreach (AvPart[] line in lines)
            foreach (AvPart part in line) console.Ticker.Register(part);
        console.HeaderBand(this);
    }

    private static float Tall(AvPart[] line, float width)
    {
        float tall = 0f, column = AvFlowMath.ColumnWidth(width, line.Length, Gap);
        foreach (AvPart part in line) if (part.Shown) tall = Mathf.Max(tall, part.Measure(column));
        return tall;
    }

    public override float Measure(float width)
    {
        float sum = 0f;
        foreach (AvPart[] line in lines)
        {
            float tall = Tall(line, width);
            if (tall > 0f) sum += tall + Gap;
        }
        return Mathf.Max(0f, sum - Gap);
    }

    public override void Place(AvSlot slot)
    {
        float y = slot.Y;
        foreach (AvPart[] line in lines)
        {
            float tall = Tall(line, slot.W), column = AvFlowMath.ColumnWidth(slot.W, line.Length, Gap);
            for (int i = 0; i < line.Length; i++) line[i].Place(new AvSlot(slot.X + i * (column + Gap), y, column, tall));
            if (tall > 0f) y += tall + Gap;
        }
    }
}

// The built-in pages. They reach the player's setup through the console that owns the screen.
internal abstract class HangarPage : IHangarPage
{
    protected AvConsole Console;
    protected AircraftSelectionMenu Menu;
    protected AvFlow Flow;

    protected static HangarConsole Model => HangarConsole.Live;
    protected void ToTop() { if (Scroller != null) Scroller.verticalNormalizedPosition = 1f; }
    protected AvSmoothScroll Scroller => Flow.Content.GetComponentInParent<AvSmoothScroll>(true);

    public void Build(AvConsole console, AircraftSelectionMenu menu)
    {
        Console = console;
        Menu = menu;
        Flow = console.Page(0);
        Create();
    }

    protected abstract void Create();
    public abstract void Refresh();
    public virtual void Close() { }
    // Return true when Escape was consumed by an in-page popup, confirmation, or filter.
    public virtual bool HandleEscape() => false;
}
