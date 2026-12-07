using System;

namespace BoscaliSummer.Core.Ui.Pure;

public readonly struct AvSlot
{
    public readonly float X, Y, W, H;
    public AvSlot(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
}

public static class AvGridTokens
{
    public const float Pad = 8f, Gap = 5f, Gutter = 0f;
    public const float RowDense = 24f, Row = 28f, ToolCell = 38f;
    public const float Tab = 30f, Header = 32f, ChipStrip = 18f, Metric = 50f, Footer = 64f;
    public const float IconInline = 14f, IconHead = 16f, IconTool = 20f;
}

public readonly struct MetricLine
{
    public readonly bool UnitOnTop;
    public readonly bool UnitByValue;
    public MetricLine(bool onTop, bool byValue) { UnitOnTop = onTop; UnitByValue = byValue; }
    public bool UnitShown => UnitOnTop || UnitByValue;
}

public sealed class AvFlowMath
{
    private readonly float pad, gap;
    private bool any;

    public AvFlowMath(float width, float pad = AvGridTokens.Pad, float gutter = AvGridTokens.Gutter, float gap = AvGridTokens.Gap)
    {
        Width = width;
        this.pad = pad;
        this.gap = gap;
        Inner = System.Math.Max(0f, width - 2f * pad - gutter);
        Y = pad;
    }

    public float Width { get; }
    public float Inner { get; }
    public float Y { get; private set; }
    public float ContentHeight => any ? Y - gap + pad : 0f;

    public AvSlot Take(float height)
    {
        var s = new AvSlot(pad, Y, Inner, System.Math.Max(0f, height));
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

public readonly struct AvRect
{
    public readonly float X;
    public readonly float Y;
    public readonly float Width;
    public readonly float Height;

    public AvRect(float x, float y, float width, float height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public float Bottom => Y - Height;
    public float Right => X + Width;

    public override string ToString() =>
        "(" + X.ToString("0.##") + ", " + Y.ToString("0.##") + ", " +
        Width.ToString("0.##") + " x " + Height.ToString("0.##") + ")";
}

public struct AvGridSpec
{
    public float Module;
    public float Margin;
    public float Gutter;
    public float TopReserve;
    public float BottomReserve;

    public static AvGridSpec Default => new AvGridSpec
    {
        Module = 8f,
        Margin = 8f,
        Gutter = 8f,
        TopReserve = 0f,
        BottomReserve = 0f,
    };
}

public struct AvRegions
{
    public AvRect Panel;
    public AvRect Map;
    public AvRect Rail;
    public AvRect Content;
}

public static class AvGrid
{
    public static float Snap(float v, float module)
    {
        if (module <= 0f) return v;
        return (float)(System.Math.Round((double)v / module, MidpointRounding.AwayFromZero) * module);
    }

    public static AvRect SnapRect(AvRect r, float module)
    {
        if (module <= 0f) return r;
        float left = Snap(r.X, module);
        float right = Snap(r.Right, module);
        float top = Snap(r.Y, module);
        float bottom = Snap(r.Bottom, module);

        float width = System.Math.Max(0f, right - left);
        float height = System.Math.Max(0f, top - bottom);
        return new AvRect(left, top, width, height);
    }

    public static AvRegions Resolve(float canvasW, float canvasH, float panelWidth, float railWidth, AvGridSpec spec)
    {
        float mod = spec.Module > 0f ? spec.Module : 8f;
        float halfW = canvasW * 0.5f;
        float halfH = canvasH * 0.5f;

        float leftBound = Snap(-halfW + spec.Margin, mod);
        float rightBound = Snap(halfW - spec.Margin, mod);
        float topBound = Snap(halfH - spec.Margin - spec.TopReserve, mod);
        float bottomBound = Snap(-halfH + spec.Margin + spec.BottomReserve, mod);

        float totalW = System.Math.Max(0f, rightBound - leftBound);
        float totalH = System.Math.Max(0f, topBound - bottomBound);
        var content = new AvRect(leftBound, topBound, totalW, totalH);

        float snappedPanelW = Snap(panelWidth, mod);
        float panelRight = System.Math.Min(rightBound, leftBound + snappedPanelW);
        panelRight = Snap(panelRight, mod);
        float actualPanelW = System.Math.Max(0f, panelRight - leftBound);
        var panel = new AvRect(leftBound, topBound, actualPanelW, totalH);

        float snappedRailW = Snap(railWidth, mod);
        float railLeft = System.Math.Max(panelRight, rightBound - snappedRailW);
        railLeft = Snap(railLeft, mod);
        float actualRailW = System.Math.Max(0f, rightBound - railLeft);
        var rail = new AvRect(railLeft, topBound, actualRailW, totalH);

        float gutter = Snap(spec.Gutter, mod);
        float mapLeft = Snap(panelRight + gutter, mod);
        float mapRight = Snap(railLeft - gutter, mod);

        float mapW = System.Math.Max(0f, mapRight - mapLeft);
        var map = new AvRect(mapLeft, topBound, mapW, totalH);

        return new AvRegions
        {
            Panel = SnapRect(panel, mod),
            Map = SnapRect(map, mod),
            Rail = SnapRect(rail, mod),
            Content = SnapRect(content, mod),
        };
    }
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
}
