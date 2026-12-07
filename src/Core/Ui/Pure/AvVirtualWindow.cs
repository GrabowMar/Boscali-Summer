using System;

namespace BoscaliSummer.Core.Ui.Pure;

public readonly struct AvWindowRange
{
    public readonly int First;
    public readonly int Last;
    public readonly float OffsetY;
    public readonly float TotalHeight;
    public readonly float ClampedScroll;

    public AvWindowRange(int first, int last, float offsetY, float totalHeight, float clampedScroll)
    {
        First = first;
        Last = last;
        OffsetY = offsetY;
        TotalHeight = totalHeight;
        ClampedScroll = clampedScroll;
    }

    public int VisibleCount => Last > First ? Last - First : 0;
}

public static class AvVirtualWindow
{
    public static float TotalHeight(int count, float rowHeight, float gap = 0f)
    {
        if (count <= 0 || rowHeight <= 0f) return 0f;
        float g = gap > 0f ? gap : 0f;
        return count * rowHeight + (count - 1) * g;
    }

    public static float ClampScroll(float scrollY, float contentHeight, float viewportHeight)
    {
        float maxScroll = System.Math.Max(0f, contentHeight - System.Math.Max(0f, viewportHeight));
        if (float.IsNaN(scrollY) || scrollY <= 0f) return 0f;
        return scrollY > maxScroll ? maxScroll : scrollY;
    }

    public static AvWindowRange Compute(
        int count, float rowHeight, float gap, float scrollY, float viewportHeight, int overscan = 1)
    {
        float total = TotalHeight(count, rowHeight, gap);
        float clamped = ClampScroll(scrollY, total, viewportHeight);
        if (count <= 0 || rowHeight <= 0f || viewportHeight <= 0f)
            return new AvWindowRange(0, 0, 0f, total, clamped);

        float stride = rowHeight + (gap > 0f ? gap : 0f);
        if (stride <= 0f) return new AvWindowRange(0, count, 0f, total, clamped);

        int extra = overscan > 0 ? overscan : 0;
        int first = (int)System.Math.Floor(clamped / stride) - extra;
        if (first < 0) first = 0;

        int last = (int)System.Math.Ceiling((clamped + viewportHeight) / stride) + extra;
        if (last > count) last = count;
        if (last < first) last = first;

        return new AvWindowRange(first, last, first * stride, total, clamped);
    }
}
