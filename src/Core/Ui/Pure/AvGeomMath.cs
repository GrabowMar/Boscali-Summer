using System;
using SysMath = System.Math;

namespace BoscaliSummer.Core.Ui.Pure;

public struct AvV2
{
    public float X, Y;
    public AvV2(float x, float y) { X = x; Y = y; }
}

public struct AvChamfer
{
    public float TL, TR, BR, BL;
    public static AvChamfer All(float c) => new AvChamfer { TL = c, TR = c, BR = c, BL = c };
    public static AvChamfer Diagonal(float c) => new AvChamfer { TR = c, BL = c };
}

public static class AvMeshMath
{
    public static int SegmentsLit(int segments, float value01)
    {
        if (segments <= 0 || float.IsNaN(value01)) return 0;
        float v = value01 < 0 ? 0 : value01 > 1 ? 1 : value01;
        return SysMath.Min(segments, (int)SysMath.Floor(v * segments + 1e-4f));
    }
}

/// <summary>Zero-allocation pure-C# geometry helpers for chamfered polygons, mitered borders, and corner brackets.</summary>
public static class AvGeomMath
{
    public const float DefaultStroke = 1.0f;
    private const float TwoMinusSqrt2 = 0.58578643763f;

    public static AvChamfer ClampChamfer(AvChamfer chamfer, float width, float height)
    {
        if (width <= 0f || height <= 0f) return default;
        float tl = chamfer.TL > 0f ? chamfer.TL : 0f;
        float tr = chamfer.TR > 0f ? chamfer.TR : 0f;
        float br = chamfer.BR > 0f ? chamfer.BR : 0f;
        float bl = chamfer.BL > 0f ? chamfer.BL : 0f;

        float scale = 1f;
        if (tl + tr > width) scale = SysMath.Min(scale, width / (tl + tr));
        if (bl + br > width) scale = SysMath.Min(scale, width / (bl + br));
        if (tl + bl > height) scale = SysMath.Min(scale, height / (tl + bl));
        if (tr + br > height) scale = SysMath.Min(scale, height / (tr + br));

        if (scale < 1f)
        {
            tl *= scale;
            tr *= scale;
            br *= scale;
            bl *= scale;
        }

        if (tl + tr > width) tr = SysMath.Max(0f, width - tl);
        if (bl + br > width) br = SysMath.Max(0f, width - bl);
        if (tl + bl > height) bl = SysMath.Max(0f, height - tl);
        if (tr + br > height) br = SysMath.Max(0f, height - tr);

        return new AvChamfer { TL = tl, TR = tr, BR = br, BL = bl };
    }

    /// <summary>Writes the 8-slot clockwise chamfer contour into <paramref name="dst"/> (length >= 8).</summary>
    public static void ChamferContour8(float xMin, float yMin, float xMax, float yMax, AvChamfer chamfer, Span<AvV2> dst)
    {
        float w = xMax - xMin;
        float h = yMax - yMin;
        AvChamfer c = ClampChamfer(chamfer, w, h);
        dst[0] = new AvV2(xMin, yMax - c.TL);
        dst[1] = new AvV2(xMin + c.TL, yMax);
        dst[2] = new AvV2(xMax - c.TR, yMax);
        dst[3] = new AvV2(xMax, yMax - c.TR);
        dst[4] = new AvV2(xMax, yMin + c.BR);
        dst[5] = new AvV2(xMax - c.BR, yMin);
        dst[6] = new AvV2(xMin + c.BL, yMin);
        dst[7] = new AvV2(xMin, yMin + c.BL);
    }

    /// <summary>Compacts an 8-slot contour into unique polygon vertices (3..8) inside <paramref name="dst"/> (length >= 8).</summary>
    public static int CompactContour(ReadOnlySpan<AvV2> contour8, Span<AvV2> dst)
    {
        int count = 0;
        for (int i = 0; i < 8; i++)
        {
            AvV2 p = contour8[i];
            if (count > 0 && Near(dst[count - 1], p)) continue;
            dst[count++] = p;
        }
        if (count > 1 && Near(dst[count - 1], dst[0])) count--;
        return count;
    }

    /// <summary>Builds a clamped, deduplicated chamfered polygon (4..8 vertices) into <paramref name="dst"/> (length >= 8).</summary>
    public static int ChamferPolygon(float xMin, float yMin, float xMax, float yMax, AvChamfer chamfer, Span<AvV2> dst)
    {
        if (xMax <= xMin || yMax <= yMin) return 0;
        Span<AvV2> contour = stackalloc AvV2[8];
        ChamferContour8(xMin, yMin, xMax, yMax, chamfer, contour);
        return CompactContour(contour, dst);
    }

    /// <summary>
    /// Computes outer and inset mitered inner 8-slot contours for a border of width <paramref name="stroke"/>.
    /// Returns the clamped stroke thickness used.
    /// </summary>
    public static float MiteredBorderContours(
        float xMin, float yMin, float xMax, float yMax,
        AvChamfer chamfer, float stroke,
        Span<AvV2> outer8, Span<AvV2> inner8)
    {
        float w = xMax - xMin;
        float h = yMax - yMin;
        if (w <= 0f || h <= 0f) return 0f;

        AvChamfer cOut = ClampChamfer(chamfer, w, h);
        ChamferContour8(xMin, yMin, xMax, yMax, cOut, outer8);

        float s = stroke > 0f ? SysMath.Min(stroke, 0.5f * SysMath.Min(w, h)) : 0f;
        if (s <= 0f)
        {
            for (int i = 0; i < 8; i++) inner8[i] = outer8[i];
            return 0f;
        }

        float iw = SysMath.Max(0f, w - 2f * s);
        float ih = SysMath.Max(0f, h - 2f * s);
        float inset = s * TwoMinusSqrt2;
        var cIn = new AvChamfer
        {
            TL = SysMath.Max(0f, cOut.TL - inset),
            TR = SysMath.Max(0f, cOut.TR - inset),
            BR = SysMath.Max(0f, cOut.BR - inset),
            BL = SysMath.Max(0f, cOut.BL - inset),
        };
        cIn = ClampChamfer(cIn, iw, ih);
        ChamferContour8(xMin + s, yMin + s, xMax - s, yMax - s, cIn, inner8);
        return s;
    }

    /// <summary>
    /// Builds the top accent strip polygon inside [xMin, yMin, xMax, yMax] with clamped chamfers.
    /// <paramref name="dst"/> must have length >= 6; returns vertex count (0 or 3..6).
    /// </summary>
    public static int TopAccentPolygon(
        float xMin, float yMin, float xMax, float yMax,
        AvChamfer chamfer, float accentHeight, Span<AvV2> dst)
    {
        float w = xMax - xMin;
        float h = yMax - yMin;
        if (w <= 0f || h <= 0f || accentHeight <= 0f) return 0;

        AvChamfer c = ClampChamfer(chamfer, w, h);
        float stripH = SysMath.Min(accentHeight, h);
        float y1 = yMax;
        float y0 = yMax - stripH;

        Span<AvV2> raw = stackalloc AvV2[6];
        int n = 0;
        raw[n++] = new AvV2(xMin + c.TL, y1);
        raw[n++] = new AvV2(xMax - c.TR, y1);
        if (c.TR > 0.01f && c.TR < stripH)
            raw[n++] = new AvV2(xMax, y1 - c.TR);
        float xR0 = c.TR > stripH ? xMax - (c.TR - stripH) : xMax;
        if (y0 < yMin + c.BR) xR0 = SysMath.Min(xR0, xMax - (yMin + c.BR - y0));
        raw[n++] = new AvV2(xR0, y0);

        float xL0 = c.TL > stripH ? xMin + (c.TL - stripH) : xMin;
        if (y0 < yMin + c.BL) xL0 = SysMath.Max(xL0, xMin + (yMin + c.BL - y0));
        raw[n++] = new AvV2(xL0, y0);

        if (c.TL > 0.01f && c.TL < stripH)
            raw[n++] = new AvV2(xMin, y1 - c.TL);

        int count = 0;
        for (int i = 0; i < n; i++)
        {
            if (count > 0 && Near(dst[count - 1], raw[i])) continue;
            dst[count++] = raw[i];
        }
        if (count > 1 && Near(dst[count - 1], dst[0])) count--;
        return count >= 3 ? count : 0;
    }

    /// <summary>
    /// Builds 4-corner tactical reticle bracket quads into <paramref name="quadVerts"/> (4 AvV2 per quad, length >= 48).
    /// Returns the number of quads written (0..12).
    /// </summary>
    public static int CornerBrackets(
        float xMin, float yMin, float xMax, float yMax,
        AvChamfer chamfer, float bracket, float thickness, Span<AvV2> quadVerts)
    {
        float w = xMax - xMin;
        float h = yMax - yMin;
        if (w <= 0f || h <= 0f || bracket <= 0f) return 0;

        float minSide = SysMath.Min(w, h);
        float t = SysMath.Clamp(thickness < 1f ? 1f : thickness, 1f, minSide * 0.25f);
        float len = SysMath.Min(bracket, minSide * 0.4f);
        if (len <= 0.01f || t <= 0.01f) return 0;

        AvChamfer c = ClampChamfer(chamfer, w, h);
        float topEdgeAvail = SysMath.Max(0f, (w - c.TL - c.TR) * 0.4f);
        float botEdgeAvail = SysMath.Max(0f, (w - c.BL - c.BR) * 0.4f);
        float leftEdgeAvail = SysMath.Max(0f, (h - c.TL - c.BL) * 0.4f);
        float rightEdgeAvail = SysMath.Max(0f, (h - c.TR - c.BR) * 0.4f);

        int q = 0;

        // Top-Left corner
        if (c.TL <= 0.01f)
        {
            WriteQuad(quadVerts, ref q, xMin, yMax - t, xMin + len, yMax);
            if (len > t) WriteQuad(quadVerts, ref q, xMin, yMax - len, xMin + t, yMax - t);
        }
        else
        {
            float wingH = SysMath.Min(SysMath.Max(1.5f, len - c.TL * 0.5f), topEdgeAvail);
            float wingV = SysMath.Min(SysMath.Max(1.5f, len - c.TL * 0.5f), leftEdgeAvail);
            float cIn = SysMath.Max(0f, c.TL - t * TwoMinusSqrt2);
            var p0 = new AvV2(xMin, yMax - c.TL - wingV);
            var p1 = new AvV2(xMin, yMax - c.TL);
            var p2 = new AvV2(xMin + c.TL, yMax);
            var p3 = new AvV2(xMin + c.TL + wingH, yMax);
            var i0 = new AvV2(xMin + t, yMax - c.TL - wingV);
            var i1 = new AvV2(xMin + t, yMax - t - cIn);
            var i2 = new AvV2(xMin + t + cIn, yMax - t);
            var i3 = new AvV2(xMin + c.TL + wingH, yMax - t);
            if (wingV > 0.01f) WriteQuad(quadVerts, ref q, p0, p1, i1, i0);
            WriteQuad(quadVerts, ref q, p1, p2, i2, i1);
            if (wingH > 0.01f) WriteQuad(quadVerts, ref q, p2, p3, i3, i2);
        }

        // Top-Right corner
        if (c.TR <= 0.01f)
        {
            WriteQuad(quadVerts, ref q, xMax - len, yMax - t, xMax, yMax);
            if (len > t) WriteQuad(quadVerts, ref q, xMax - t, yMax - len, xMax, yMax - t);
        }
        else
        {
            float wingH = SysMath.Min(SysMath.Max(1.5f, len - c.TR * 0.5f), topEdgeAvail);
            float wingV = SysMath.Min(SysMath.Max(1.5f, len - c.TR * 0.5f), rightEdgeAvail);
            float cIn = SysMath.Max(0f, c.TR - t * TwoMinusSqrt2);
            var p0 = new AvV2(xMax - c.TR - wingH, yMax);
            var p1 = new AvV2(xMax - c.TR, yMax);
            var p2 = new AvV2(xMax, yMax - c.TR);
            var p3 = new AvV2(xMax, yMax - c.TR - wingV);
            var i0 = new AvV2(xMax - c.TR - wingH, yMax - t);
            var i1 = new AvV2(xMax - t - cIn, yMax - t);
            var i2 = new AvV2(xMax - t, yMax - t - cIn);
            var i3 = new AvV2(xMax - t, yMax - c.TR - wingV);
            if (wingH > 0.01f) WriteQuad(quadVerts, ref q, p0, p1, i1, i0);
            WriteQuad(quadVerts, ref q, p1, p2, i2, i1);
            if (wingV > 0.01f) WriteQuad(quadVerts, ref q, p2, p3, i3, i2);
        }

        // Bottom-Right corner
        if (c.BR <= 0.01f)
        {
            WriteQuad(quadVerts, ref q, xMax - len, yMin, xMax, yMin + t);
            if (len > t) WriteQuad(quadVerts, ref q, xMax - t, yMin + t, xMax, yMin + len);
        }
        else
        {
            float wingH = SysMath.Min(SysMath.Max(1.5f, len - c.BR * 0.5f), botEdgeAvail);
            float wingV = SysMath.Min(SysMath.Max(1.5f, len - c.BR * 0.5f), rightEdgeAvail);
            float cIn = SysMath.Max(0f, c.BR - t * TwoMinusSqrt2);
            var p0 = new AvV2(xMax, yMin + c.BR + wingV);
            var p1 = new AvV2(xMax, yMin + c.BR);
            var p2 = new AvV2(xMax - c.BR, yMin);
            var p3 = new AvV2(xMax - c.BR - wingH, yMin);
            var i0 = new AvV2(xMax - t, yMin + c.BR + wingV);
            var i1 = new AvV2(xMax - t, yMin + t + cIn);
            var i2 = new AvV2(xMax - t - cIn, yMin + t);
            var i3 = new AvV2(xMax - c.BR - wingH, yMin + t);
            if (wingV > 0.01f) WriteQuad(quadVerts, ref q, p0, p1, i1, i0);
            WriteQuad(quadVerts, ref q, p1, p2, i2, i1);
            if (wingH > 0.01f) WriteQuad(quadVerts, ref q, p2, p3, i3, i2);
        }

        // Bottom-Left corner
        if (c.BL <= 0.01f)
        {
            WriteQuad(quadVerts, ref q, xMin, yMin, xMin + len, yMin + t);
            if (len > t) WriteQuad(quadVerts, ref q, xMin, yMin + t, xMin + t, yMin + len);
        }
        else
        {
            float wingH = SysMath.Min(SysMath.Max(1.5f, len - c.BL * 0.5f), botEdgeAvail);
            float wingV = SysMath.Min(SysMath.Max(1.5f, len - c.BL * 0.5f), leftEdgeAvail);
            float cIn = SysMath.Max(0f, c.BL - t * TwoMinusSqrt2);
            var p0 = new AvV2(xMin + c.BL + wingH, yMin);
            var p1 = new AvV2(xMin + c.BL, yMin);
            var p2 = new AvV2(xMin, yMin + c.BL);
            var p3 = new AvV2(xMin, yMin + c.BL + wingV);
            var i0 = new AvV2(xMin + c.BL + wingH, yMin + t);
            var i1 = new AvV2(xMin + t + cIn, yMin + t);
            var i2 = new AvV2(xMin + t, yMin + t + cIn);
            var i3 = new AvV2(xMin + t, yMin + c.BL + wingV);
            if (wingH > 0.01f) WriteQuad(quadVerts, ref q, p0, p1, i1, i0);
            WriteQuad(quadVerts, ref q, p1, p2, i2, i1);
            if (wingV > 0.01f) WriteQuad(quadVerts, ref q, p2, p3, i3, i2);
        }

        return q;
    }

    public static bool Near(AvV2 a, AvV2 b) =>
        SysMath.Abs(a.X - b.X) < 1e-4f && SysMath.Abs(a.Y - b.Y) < 1e-4f;

    private static void WriteQuad(Span<AvV2> dst, ref int quadIndex, float x0, float y0, float x1, float y1)
    {
        int o = quadIndex * 4;
        dst[o] = new AvV2(x0, y0);
        dst[o + 1] = new AvV2(x0, y1);
        dst[o + 2] = new AvV2(x1, y1);
        dst[o + 3] = new AvV2(x1, y0);
        quadIndex++;
    }

    private static void WriteQuad(Span<AvV2> dst, ref int quadIndex, AvV2 a, AvV2 b, AvV2 c, AvV2 d)
    {
        int o = quadIndex * 4;
        dst[o] = a;
        dst[o + 1] = b;
        dst[o + 2] = c;
        dst[o + 3] = d;
        quadIndex++;
    }
}
