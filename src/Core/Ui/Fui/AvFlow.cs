using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Stacks widgets down a panel page in lines and columns, shares spare height among growing ones, and redoes the layout
/// when a widget changes size, is hidden or the theme changes.
/// </summary>
public sealed class AvFlow
{
    private static readonly ProfilerMarker RelayoutMarker = new ProfilerMarker("NOA.UI.Relayout");
    private readonly List<AvPart[]> lines = new List<AvPart[]>(32);
    private readonly List<int> lineColumns = new List<int>(32);
    private AvFlowMath math;
    private readonly float gutter, side;
    private const int MaxSuspects = 64;
    private readonly List<AvPart> suspects = new List<AvPart>(8);
    private bool pending, tickHooked;
    private Canvas pageCanvas;
    private long measuredPass;
    private int styleGen = -1;
    private float[] heights = Array.Empty<float>(), grow = Array.Empty<float>();
    private bool[] live = Array.Empty<bool>();
    private int sweep;

    public AvFlow(RectTransform content, AvTicker ticker, float width, float gutter = AvGridTokens.Gutter, float side = AvGridTokens.Pad)
    {
        Content = content; Ticker = ticker; Width = width; this.gutter = gutter; this.side = side;
        math = new AvFlowMath(width, AvGridTokens.Pad, gutter, side: side);
        HookTicks();
    }

    internal AvPart Host;

    public RectTransform Content { get; }
    public AvTicker Ticker { get; }
    public float Width { get; private set; }
    public float Inner => math.Inner;
    public float ContentHeight { get; private set; }
    public bool Grows { get; private set; }
    internal event Action HeightChanged;

    private float viewport;

    public float ViewportHeight
    {
        get => viewport;
        set { if (Mathf.Abs(value - viewport) < 0.5f) return; viewport = value; RequestRelayout(); }
    }

    public T Add<T>(T part, float growWeight) where T : AvPart { part.Grow = growWeight; return Add(part); }

    public T Add<T>(T part) where T : AvPart
    {
        lines.Add(new AvPart[] { part }); lineColumns.Add(1);
        Adopt(part);
        RequestRelayout();
        return part;
    }

    // A stepper's label starts at its left edge, so beside another stepper it needs a wider gap than a button does.
    private static float ColumnGap(AvPart[] line) => line.Length > 1 && line[1] is AvStepper ? 12f : AvGridTokens.Gap;

    public void Row(params AvPart[] parts)
    {
        lines.Add(parts); lineColumns.Add(parts.Length);
        foreach (AvPart p in parts) Adopt(p);
        RequestRelayout();
    }

    public AvCellGrid Grid(int columns) => new AvCellGrid(this, System.Math.Max(1, columns));

    public AvSection Section(AvIcon icon, string title, string caption = null) => Add(new AvSection(Content, icon, title, caption));

    public AvButtons Buttons(params AvControl.Spec[] specs) => Add(new AvButtons(Content, specs));

    internal void AppendToGrid(AvPart part, int columns)
    {
        Adopt(part);
        int last = lines.Count - 1;
        if (last >= 0 && lineColumns[last] == columns && lines[last].Length < columns && lines[last][0] is AvCell == part is AvCell)
        {
            AvPart[] grown = new AvPart[lines[last].Length + 1];
            lines[last].CopyTo(grown, 0); grown[grown.Length - 1] = part;
            lines[last] = grown;
        }
        else { lines.Add(new[] { part }); lineColumns.Add(columns); }
        RequestRelayout();
    }

    private void Adopt(AvPart part)
    {
        if (part == null) return;
        part.Owner = this;
        if (Ticker != null) Ticker.Register(part);
    }

    public void RequestRelayout()
    {
        pending = true;
        if (Ticker == null) Relayout();
    }

    internal void MarkChanged(AvPart part)
    {
        if (Ticker == null) { if (Moved(part)) Relayout(); return; }
        if (pending || suspects.Contains(part)) return;
        if (suspects.Count >= MaxSuspects) { pending = true; return; }
        suspects.Add(part);
    }

    private void HookTicks()
    {
        if (tickHooked || Ticker == null) return;
        tickHooked = true;
        Ticker.Add(-1, AvTickRate.Fast, FastTick);
    }

    private void FastTick()
    {
        if (!Visible()) return;
        if (styleGen != AvStyleHost.FuiGeneration)
        {
            styleGen = AvStyleHost.FuiGeneration;
            pending = true;
        }
        if (!pending && suspects.Count > 0)
            for (int i = 0; i < suspects.Count && !pending; i++) pending = Moved(suspects[i]);
        suspects.Clear();
        if (pending)
        {
            sweep = 0;
            Relayout();
            return;
        }
        if (++sweep >= 5)
        {
            sweep = 0;
            if (AnyShownDrift()) Relayout();
        }
    }

    private bool AnyShownDrift()
    {
        for (int i = 0; i < lines.Count; i++)
        {
            AvPart[] line = lines[i];
            for (int j = 0; j < line.Length; j++)
            {
                AvPart p = line[j];
                if (p != null && p.PlacedWidth >= 0f && p.Shown != p.PlacedShown) return true;
            }
        }
        return false;
    }

    internal void EnsureLayout(float width)
    {
        width = Mathf.Max(0f, width);
        if (Mathf.Abs(width - Width) > 0.5f)
        {
            Width = width;
            math = new AvFlowMath(width, AvGridTokens.Pad, gutter, side: side);
            pending = true;
        }
        if (styleGen != AvStyleHost.FuiGeneration)
        {
            styleGen = AvStyleHost.FuiGeneration;
            pending = true;
        }
        if (!pending && suspects.Count > 0)
            for (int i = 0; i < suspects.Count && !pending; i++) pending = Moved(suspects[i]);
        if (!pending && (Ticker == null || Ticker.LayoutPass == 0 || measuredPass != Ticker.LayoutPass) && AnyShownDrift())
            pending = true;
        suspects.Clear();
        if (pending) Relayout();
        measuredPass = Ticker != null ? Ticker.LayoutPass : 0;
    }

    private bool Visible()
    {
        if (Content == null || !Content.gameObject.activeInHierarchy) return false;
        if (pageCanvas == null) pageCanvas = Content.GetComponentInParent<Canvas>();
        return pageCanvas == null || pageCanvas.enabled;
    }

    private static bool Moved(AvPart p)
    {
        if (p == null || p.PlacedWidth < 0f) return false;
        bool shown = p.Shown;
        if (shown != p.PlacedShown) return true;
        return shown && Mathf.Abs(p.Measure(p.PlacedWidth) - p.PlacedHeight) > 0.5f;
    }

    public void Relayout()
    {
        using (RelayoutMarker.Auto())
        {
            pending = false;
            suspects.Clear();
            float before = ContentHeight;

            if (heights.Length < lines.Count)
            {
                heights = new float[lines.Count];
                live = new bool[lines.Count];
                grow = new float[lines.Count];
            }
            float natural = 2f * AvGridTokens.Pad - AvGridTokens.Gap, weights = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                AvPart[] line = lines[i];
                int cols = lineColumns[i];
                float w = cols == 1 ? math.Inner : AvFlowMath.ColumnWidth(math.Inner, cols, ColumnGap(line));
                float h = 0f;
                bool any = false;
                grow[i] = 0f;
                foreach (AvPart p in line)
                {
                    bool shown = p.Shown;
                    p.PlacedShown = shown; p.PlacedWidth = w;
                    if (!shown) { p.PlacedHeight = 0f; continue; }
                    any = true;
                    float ph = p.Measure(w);
                    p.PlacedHeight = ph;
                    h = Mathf.Max(h, ph);
                    grow[i] = Mathf.Max(grow[i], p.Grow);
                }
                live[i] = any; heights[i] = h;
                if (!any) continue;
                natural += h + AvGridTokens.Gap;
                weights += grow[i];
            }
            Grows = weights > 0f;
            float extra = viewport > 0f && weights > 0f ? Mathf.Max(0f, viewport - natural) : 0f;
            math.Reset();
            for (int i = 0; i < lines.Count; i++)
            {
                if (!live[i]) continue;
                AvPart[] line = lines[i];
                int cols = lineColumns[i];
                float h = heights[i] + (extra > 0f ? extra * grow[i] / weights : 0f);
                if (cols == 1) line[0].Place(math.Take(h));
                else
                {
                    AvSlot row = math.Take(h);
                    float gap = ColumnGap(line), columnWidth = AvFlowMath.ColumnWidth(row.W, cols, gap);
                    for (int c = 0; c < line.Length; c++)
                        if (line[c].PlacedShown) line[c].Place(new AvSlot(row.X + c * (columnWidth + gap), row.Y, columnWidth, row.H));
                }
            }
            ContentHeight = math.ContentHeight;
            styleGen = AvStyleHost.FuiGeneration;
            Vector2 curSize = Content.sizeDelta;
            if (Mathf.Abs(curSize.x - Width) > 0.001f || Mathf.Abs(curSize.y - ContentHeight) > 0.001f)
                Content.sizeDelta = new Vector2(Width, ContentHeight);
            if (Mathf.Abs(ContentHeight - before) > 0.5f)
            {
                Host?.Changed();
                HeightChanged?.Invoke();
            }
        }
    }
}

public sealed class AvCellGrid
{
    private readonly AvFlow flow;
    private readonly int columns;
    internal AvCellGrid(AvFlow flow, int columns) { this.flow = flow; this.columns = columns; }

    public AvCell Toggle(string title, string sub, Func<bool> get, Action<bool> set,
        AvIcon icon = AvIcon.None, string onWord = null, string offWord = null)
    {
        var cell = AvCell.Toggle(flow.Content, title, sub, get, set, onWord, offWord, icon);
        flow.AppendToGrid(cell, columns);
        return cell;
    }

    public void Add(AvPart p) => flow.AppendToGrid(p, columns);
}
