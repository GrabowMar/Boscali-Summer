using System;

namespace BoscaliSummer.Core.Ui.Pure;

public readonly struct AvSlot
{
    public readonly float X, Y, W, H;
    public AvSlot(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
}

public static class AvGridTokens
{
    // Side is the margin left and right of a panel page, in line with the title in its header.
    public const float Pad = 8f, Side = 18f, Gap = 5f, Gutter = 0f;
    public const float RowDense = 24f, Row = 28f, ToolCell = 38f;
    public const float  ChipStrip = 18f, Metric = 50f, Footer = 64f;
    public const float IconInline = 14f, IconHead = 16f, IconTool = 20f;
}

public readonly struct MetricLine
{
    public readonly bool UnitOnTop;
    public readonly bool UnitByValue;
    public MetricLine(bool onTop, bool byValue) { UnitOnTop = onTop; UnitByValue = byValue; }
    public bool UnitShown => UnitOnTop || UnitByValue;
}

/// <summary>
/// Pure arithmetic of a page column: hands out slots from top to bottom with padding and gaps, splits a line into columns,
/// and decides where the unit of a metric tile goes.
/// </summary>
public sealed class AvFlowMath
{
    private readonly float pad, side, gap;
    private bool any;

    public AvFlowMath(float width, float pad = AvGridTokens.Pad, float gutter = AvGridTokens.Gutter, float gap = AvGridTokens.Gap, float side = -1f)
    {
        Width = width;
        this.pad = pad;
        this.side = side < 0f ? pad : side;
        this.gap = gap;
        Inner = System.Math.Max(0f, width - 2f * this.side - gutter);
        Y = pad;
    }

    public float Width { get; }
    public float Inner { get; }
    public float Y { get; private set; }
    public float ContentHeight => any ? Y - gap + pad : 0f;

    public AvSlot Take(float height)
    {
        var s = new AvSlot(side, Y, Inner, System.Math.Max(0f, height));
        Advance(s.H);
        return s;
    }

    public void Reset() { Y = pad; any = false; }

    public static float ColumnWidth(float inner, int columns, float gap)
    {
        columns = System.Math.Max(1, columns);
        return System.Math.Max(0f, (inner - gap * (columns - 1)) / columns);
    }

    public static MetricLine PlaceMetric(float avail, float keyW, float unitW, float valueW, float gap = 6f)
    {
        if (unitW <= 0.5f || avail <= 0f) return new MetricLine(false, false);
        if (keyW + unitW + gap <= avail) return new MetricLine(true, false);
        if (valueW + unitW + gap <= avail) return new MetricLine(false, true);
        return new MetricLine(false, false);
    }

    private void Advance(float h) { Y += h + gap; any = true; }
}

public static class AvGridMath
{
    public static int Columns(float width, float minCellWidth, float gap, int maxColumns)
    {
        int cap = System.Math.Max(1, maxColumns);
        if (minCellWidth <= 0f || width <= minCellWidth) return 1;
        float g = gap > 0f ? gap : 0f;
        int cols = (int)System.Math.Floor((width + g) / (minCellWidth + g));
        return System.Math.Clamp(cols, 1, cap);
    }

    public static float CellWidth(float totalWidth, int columns, float gap, int span = 1)
    {
        int cols = System.Math.Max(1, columns);
        int s = System.Math.Clamp(span, 1, cols);
        float g = gap > 0f ? gap : 0f;
        float colW = AvFlowMath.ColumnWidth(totalWidth, cols, g);
        return colW * s + g * (s - 1);
    }

    public static float CellX(float totalWidth, int columns, int colIndex, float gap)
    {
        int cols = System.Math.Max(1, columns);
        int c = System.Math.Clamp(colIndex, 0, cols - 1);
        float g = gap > 0f ? gap : 0f;
        return c * (AvFlowMath.ColumnWidth(totalWidth, cols, g) + g);
    }

    public static float GridHeight(int rowCount, float rowHeight, float gap)
    {
        if (rowCount <= 0 || rowHeight <= 0f) return 0f;
        float g = gap > 0f ? gap : 0f;
        return rowCount * rowHeight + (rowCount - 1) * g;
    }

    public static AvSlot SlotAt(float totalWidth, int columns, int colIndex, int span, float y, float rowHeight, float gap)
    {
        float x = CellX(totalWidth, columns, colIndex, gap);
        float w = CellWidth(totalWidth, columns, gap, span);
        return new AvSlot(x, y, w, rowHeight);
    }

    /// <summary>
    /// The height (y up) where a label covers none of the ones placed before it: under the one it would hit, and so on
    /// down. Each is passed at most once.
    /// </summary>
    public static float FreeRow<T>(T[] placed, int count, Func<T, (float X, float Y, float Width)> where, float x, float y, float width, float row)
    {
        for (int i = 0, moves = 0; i < count && moves < count; i++)
        {
            (float ox, float oy, float ow) = where(placed[i]);
            if (System.Math.Abs(oy - y) >= row * .95f || x >= ox + ow || ox >= x + width) continue;
            y = oy - row;
            moves++;
            i = -1; // it may now cover another
        }
        return y;
    }
}
