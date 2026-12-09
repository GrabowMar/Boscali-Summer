using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvFrame : MaskableGraphic
{
    public AvChamfer Chamfer;
    public float Stroke = 0.8f;
    public float Bracket;
    public bool Fill = true;
    public float Radius;
    public float TacticalCut;
    public float Shadow;
    public float LeftBarWidth;
    public float BottomBarHeight;
    public Color FillColor = new Color(0f, 0f, 0f, 0.5f);
    public Color StrokeColor = Color.white;
    public Color BracketColor = Color.white;
    public Color ShadowColor = new Color(0f, 0f, 0f, 0.4f);
    public Color LeftBarColor = Color.clear;
    public Color BottomBarColor = Color.clear;
    public Color TopSpecularColor = Color.clear;

    public static AvFrame Add(RectTransform parent, string name, AvChamfer chamfer)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var f = go.AddComponent<AvFrame>();
        f.Chamfer = chamfer;
        f.raycastTarget = false;
        return f;
    }

    public void Paint(Color fill, Color stroke)
    {
        if (fill == FillColor && stroke == StrokeColor) return;
        FillColor = fill;
        StrokeColor = stroke;
        SetVerticesDirty();
    }

    public void SetLeftBar(float width, Color color)
    {
        if (Mathf.Approximately(LeftBarWidth, width) && LeftBarColor == color) return;
        LeftBarWidth = width;
        LeftBarColor = color;
        SetVerticesDirty();
    }

    public void SetBottomBar(float height, Color color)
    {
        if (Mathf.Approximately(BottomBarHeight, height) && BottomBarColor == color) return;
        BottomBarHeight = height;
        BottomBarColor = color;
        SetVerticesDirty();
    }

    public void SetTopSpecular(Color color)
    {
        if (TopSpecularColor == color) return;
        TopSpecularColor = color;
        SetVerticesDirty();
    }

    public void SetBracket(float bracket, Color color)
    {
        if (Mathf.Approximately(Bracket, bracket) && BracketColor == color) return;
        Bracket = bracket;
        BracketColor = color;
        SetVerticesDirty();
    }

    public void PaintCard(string classes, Color fill, Color stroke)
    {
        AvStyle c = AvStyleHost.FuiStyle(classes);
        Paint(AvStyleHost.Resolve(c.Background, fill), AvStyleHost.Resolve(c.Border, stroke));
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0f || r.height <= 0f) return;
        if (TacticalCut > 0f) { TacticalPolygon(vh, r); return; }
        if (Radius > 0f) { Rounded(vh, r); return; }
        float s = Stroke > 0f && StrokeColor.a > 0f ? Mathf.Clamp(Stroke, 0f, .5f * Mathf.Min(r.width, r.height)) : 0f;
        if (Fill && FillColor.a > 0f)
            AvMesh.Quad(vh, r.xMin + s, r.yMin + s, r.xMax - s, r.yMax - s, FillColor);
        if (TopSpecularColor.a > 0f)
        {
            float x0 = Mathf.Max(r.xMin + s, r.xMin + 2f), x1 = Mathf.Min(r.xMax - s, r.xMax - 2f);
            float yTop = r.yMax - s, yBot = yTop - 1f;
            if (x1 > x0 && yBot >= r.yMin + s)
                AvMesh.Quad(vh, x0, yBot, x1, yTop, TopSpecularColor);
        }
        if (LeftBarWidth > 0f && LeftBarColor.a > 0f)
        {
            float x1 = Mathf.Min(r.xMax - s, r.xMin + s + LeftBarWidth);
            if (x1 > r.xMin + s) AvMesh.Quad(vh, r.xMin + s, r.yMin + s, x1, r.yMax - s, LeftBarColor);
        }
        if (BottomBarHeight > 0f && BottomBarColor.a > 0f)
        {
            float y1 = Mathf.Min(r.yMax - s, r.yMin + s + BottomBarHeight);
            if (y1 > r.yMin + s) AvMesh.Quad(vh, r.xMin + s, r.yMin + s, r.xMax - s, y1, BottomBarColor);
        }
        if (s > 0f)
        {
            AvMesh.Quad(vh, r.xMin, r.yMin, r.xMax, r.yMin + s, StrokeColor);
            AvMesh.Quad(vh, r.xMin, r.yMax - s, r.xMax, r.yMax, StrokeColor);
            AvMesh.Quad(vh, r.xMin, r.yMin + s, r.xMin + s, r.yMax - s, StrokeColor);
            AvMesh.Quad(vh, r.xMax - s, r.yMin + s, r.xMax, r.yMax - s, StrokeColor);
        }
        if (Bracket > 0f && BracketColor.a > 0f)
        {
            float t = Mathf.Max(1f, s), L = Mathf.Min(Bracket, Mathf.Min(r.width, r.height) * 0.4f);
            AvMesh.Quad(vh, r.xMin, r.yMax - t, r.xMin + L, r.yMax, BracketColor);
            AvMesh.Quad(vh, r.xMin, r.yMax - L, r.xMin + t, r.yMax - t, BracketColor);
            AvMesh.Quad(vh, r.xMax - L, r.yMin, r.xMax, r.yMin + t, BracketColor);
            AvMesh.Quad(vh, r.xMax - t, r.yMin + t, r.xMax, r.yMin + L, BracketColor);
        }
    }

    private void TacticalPolygon(VertexHelper vh, Rect r)
    {
        float minDim = Mathf.Min(r.width, r.height);
        float cut = Mathf.Min(TacticalCut, 0.38f * minDim);
        float mc = Mathf.Min(1.5f, 0.12f * minDim);
        float s = Stroke > 0f && StrokeColor.a > 0f ? Mathf.Clamp(Stroke, 0f, 0.4f * minDim) : 0f;

        const float MiterFactor = 0.41421356f; // sqrt(2) - 1 for 45-deg bevel inset
        float tlIn = Mathf.Max(0f, mc - s * MiterFactor);
        float trIn = Mathf.Max(0f, cut - s * MiterFactor);
        float brIn = Mathf.Max(0f, mc - s * MiterFactor);
        float blIn = Mathf.Max(0f, cut - s * MiterFactor);

        float ix0 = r.xMin + s, ix1 = r.xMax - s;
        float iy0 = r.yMin + s, iy1 = r.yMax - s;

        if (Fill && FillColor.a > 0f && ix1 > ix0 && iy1 > iy0)
        {
            Span<Vector3> inner = stackalloc Vector3[8];
            FillOctagon(inner, ix0, iy0, ix1, iy1, tlIn, trIn, brIn, blIn);
            EmitConvexFan(vh, inner, 8, new Vector3(r.center.x, r.center.y), FillColor);
        }

        if (TopSpecularColor.a > 0f && ix1 > ix0 && iy1 > iy0)
        {
            float sx0 = ix0 + Mathf.Max(1f, tlIn), sx1 = ix1 - Mathf.Max(1f, trIn);
            float yTop = iy1, yBot = yTop - 1f;
            if (sx1 > sx0 && yBot >= iy0)
                AvMesh.Quad(vh, sx0, yBot, sx1, yTop, TopSpecularColor);
        }

        if (LeftBarWidth > 0f && LeftBarColor.a > 0f && ix1 > ix0 && iy1 > iy0)
        {
            float xRight = Mathf.Min(ix1, ix0 + LeftBarWidth);
            float dx = xRight - ix0;
            if (dx > 0f)
            {
                Span<Vector3> bar = stackalloc Vector3[6];
                int n = 0;
                bar[n++] = new Vector3(ix0, iy1 - tlIn);
                bar[n++] = new Vector3(ix0 + Mathf.Min(dx, tlIn), iy1);
                if (dx > tlIn + 0.001f) bar[n++] = new Vector3(xRight, iy1);
                if (dx >= blIn)
                {
                    bar[n++] = new Vector3(xRight, iy0);
                    if (blIn > 0.001f) bar[n++] = new Vector3(ix0 + blIn, iy0);
                    bar[n++] = new Vector3(ix0, iy0 + blIn);
                }
                else
                {
                    bar[n++] = new Vector3(xRight, iy0 + (blIn - dx));
                    bar[n++] = new Vector3(ix0, iy0 + blIn);
                }
                EmitConvexFan(vh, bar, n, new Vector3(0.5f * (ix0 + xRight), r.center.y), LeftBarColor);
            }
        }

        if (BottomBarHeight > 0f && BottomBarColor.a > 0f && ix1 > ix0 && iy1 > iy0)
        {
            float yTop = Mathf.Min(iy1, iy0 + BottomBarHeight);
            float dy = yTop - iy0;
            if (dy > 0f)
            {
                Span<Vector3> bar = stackalloc Vector3[6];
                int n = 0;
                bar[n++] = new Vector3(ix0 + blIn, iy0);
                bar[n++] = new Vector3(ix1 - brIn, iy0);
                bar[n++] = new Vector3(ix1, iy0 + Mathf.Min(dy, brIn));
                if (dy < brIn - 0.001f) bar[n++] = new Vector3(ix1 - (brIn - dy), yTop);
                else if (brIn > 0.001f) bar[n++] = new Vector3(ix1, yTop);
                if (dy < blIn - 0.001f) bar[n++] = new Vector3(ix0 + (blIn - dy), yTop);
                else if (blIn > 0.001f) bar[n++] = new Vector3(ix0, yTop);
                bar[n++] = new Vector3(ix0, iy0 + Mathf.Min(dy, blIn));
                EmitConvexFan(vh, bar, n, new Vector3(r.center.x, 0.5f * (iy0 + yTop)), BottomBarColor);
            }
        }

        if (s > 0f && ix1 > ix0 && iy1 > iy0)
        {
            Span<Vector3> outer = stackalloc Vector3[8];
            Span<Vector3> inner = stackalloc Vector3[8];
            FillOctagon(outer, r.xMin, r.yMin, r.xMax, r.yMax, mc, cut, mc, cut);
            FillOctagon(inner, ix0, iy0, ix1, iy1, tlIn, trIn, brIn, blIn);
            int start = vh.currentVertCount;
            for (int k = 0; k < 8; k++)
            {
                vh.AddVert(outer[k], StrokeColor, Vector4.zero);
                vh.AddVert(inner[k], StrokeColor, Vector4.zero);
            }
            for (int k = 0; k < 8; k++)
            {
                int a = start + 2 * k, b = start + 2 * ((k + 1) % 8);
                vh.AddTriangle(a, a + 1, b + 1);
                vh.AddTriangle(a, b + 1, b);
            }
        }

        if (Bracket > 0f && BracketColor.a > 0f)
        {
            float t = Mathf.Max(1f, s);
            float L = Mathf.Min(Bracket, minDim * 0.4f);
            float mcIn = Mathf.Max(0f, mc - t * MiterFactor);
            if (L > mc + 0.01f)
            {
                // Top-left corner reticle tick hugging the micro-chamfer.
                EmitBracketStrip(vh,
                    new Vector3(r.xMin, r.yMax - L), new Vector3(r.xMin, r.yMax - mc),
                    new Vector3(r.xMin + mc, r.yMax), new Vector3(r.xMin + L, r.yMax),
                    new Vector3(r.xMin + t, r.yMax - L), new Vector3(r.xMin + t, r.yMax - t - mcIn),
                    new Vector3(r.xMin + t + mcIn, r.yMax - t), new Vector3(r.xMin + L, r.yMax - t),
                    BracketColor);
                // Bottom-right corner reticle tick hugging the micro-chamfer.
                EmitBracketStrip(vh,
                    new Vector3(r.xMax - L, r.yMin), new Vector3(r.xMax - mc, r.yMin),
                    new Vector3(r.xMax, r.yMin + mc), new Vector3(r.xMax, r.yMin + L),
                    new Vector3(r.xMax - L, r.yMin + t), new Vector3(r.xMax - t - mcIn, r.yMin + t),
                    new Vector3(r.xMax - t, r.yMin + t + mcIn), new Vector3(r.xMax - t, r.yMin + L),
                    BracketColor);
            }
        }
    }

    private static void FillOctagon(Span<Vector3> pts, float x0, float y0, float x1, float y1,
        float tl, float tr, float br, float bl)
    {
        pts[0] = new Vector3(x0 + tl, y1);
        pts[1] = new Vector3(x1 - tr, y1);
        pts[2] = new Vector3(x1, y1 - tr);
        pts[3] = new Vector3(x1, y0 + br);
        pts[4] = new Vector3(x1 - br, y0);
        pts[5] = new Vector3(x0 + bl, y0);
        pts[6] = new Vector3(x0, y0 + bl);
        pts[7] = new Vector3(x0, y1 - tl);
    }

    private static void EmitBracketStrip(VertexHelper vh,
        Vector3 o0, Vector3 o1, Vector3 o2, Vector3 o3,
        Vector3 i0, Vector3 i1, Vector3 i2, Vector3 i3, Color color)
    {
        int start = vh.currentVertCount;
        vh.AddVert(o0, color, Vector4.zero);
        vh.AddVert(i0, color, Vector4.zero);
        vh.AddVert(o1, color, Vector4.zero);
        vh.AddVert(i1, color, Vector4.zero);
        vh.AddVert(o2, color, Vector4.zero);
        vh.AddVert(i2, color, Vector4.zero);
        vh.AddVert(o3, color, Vector4.zero);
        vh.AddVert(i3, color, Vector4.zero);
        for (int s = 0; s < 3; s++)
        {
            int a = start + 2 * s, b = a + 2;
            vh.AddTriangle(a, a + 1, b + 1);
            vh.AddTriangle(a, b + 1, b);
        }
    }

    private void Rounded(VertexHelper vh, Rect r)
    {
        float radius = Mathf.Min(Radius, .5f * Mathf.Min(r.width, r.height));
        float s = Stroke > 0f && StrokeColor.a > 0f ? Mathf.Clamp(Stroke, 0f, radius) : 0f;
        int arc = radius <= 4f ? 3 : radius <= 8f ? 4 : Mathf.Clamp(Mathf.CeilToInt(radius * .5f), 4, 8);
        if (Shadow > 0f && ShadowColor.a > 0f) Ring(vh, r, radius, arc, -Shadow, 0f, ShadowColor.WithAlpha(0f), ShadowColor);
        if (Fill && FillColor.a > 0f)
        {
            int start = vh.currentVertCount, n = 4 * (arc + 1);
            vh.AddVert(new Vector3(r.center.x, r.center.y), FillColor, Vector4.zero);
            for (int k = 0; k < n; k++) vh.AddVert(Edge(r, radius, arc, k, s), FillColor, Vector4.zero);
            for (int k = 0; k < n; k++) vh.AddTriangle(start, start + 1 + k, start + 1 + (k + 1) % n);
        }
        if (TopSpecularColor.a > 0f)
        {
            float reach = Mathf.Max(0f, radius - s);
            float x0 = r.xMin + reach + 2f, x1 = r.xMax - reach - 2f;
            float yTop = r.yMax - s, yBot = yTop - 1f;
            if (x1 > x0 && yBot >= r.yMin + s)
                AvMesh.Quad(vh, x0, yBot, x1, yTop, TopSpecularColor);
        }
        if (LeftBarWidth > 0f && LeftBarColor.a > 0f) EmitLeftBar(vh, r, radius, arc, s, LeftBarWidth, LeftBarColor);
        if (BottomBarHeight > 0f && BottomBarColor.a > 0f) EmitBottomBar(vh, r, radius, arc, s, BottomBarHeight, BottomBarColor);
        if (s > 0f) Ring(vh, r, radius, arc, 0f, s, StrokeColor, StrokeColor);
        if (Bracket > 0f && BracketColor.a > 0f) EmitRoundedBrackets(vh, r, radius, arc, Bracket, BracketColor);
    }

    private static void EmitRoundedBrackets(VertexHelper vh, Rect r, float radius, int arc, float bracket, Color color)
    {
        float L = Mathf.Min(bracket, Mathf.Min(r.width, r.height) * 0.4f);
        if (L <= 0f) return;
        float t = Mathf.Min(1f, radius);
        float arm = Mathf.Max(0f, L - radius);
        float halfDeg = radius > 0.01f ? 45f * Mathf.Clamp01(L / radius) : 0f;

        // Top-left corner micro-tick (arc around 135 deg + optional straight arms).
        if (arm > 0f)
        {
            AvMesh.Quad(vh, r.xMin, r.yMax - L, r.xMin + t, r.yMax - radius, color);
            AvMesh.Quad(vh, r.xMin + radius, r.yMax - t, r.xMin + L, r.yMax, color);
        }
        EmitCornerArcStrip(vh, r.xMin + radius, r.yMax - radius, radius, radius - t, 135f + halfDeg, 135f - halfDeg, arc, color);

        // Bottom-right corner micro-tick (arc around 315 deg + optional straight arms).
        if (arm > 0f)
        {
            AvMesh.Quad(vh, r.xMax - L, r.yMin, r.xMax - radius, r.yMin + t, color);
            AvMesh.Quad(vh, r.xMax - t, r.yMin + radius, r.xMax, r.yMin + L, color);
        }
        EmitCornerArcStrip(vh, r.xMax - radius, r.yMin + radius, radius, radius - t, 315f - halfDeg, 315f + halfDeg, arc, color);
    }

    private static void EmitCornerArcStrip(VertexHelper vh, float cx, float cy, float outerR, float innerR,
        float startDeg, float endDeg, int arc, Color color)
    {
        if (Mathf.Abs(endDeg - startDeg) < 0.5f || outerR <= innerR) return;
        int start = vh.currentVertCount;
        for (int i = 0; i <= arc; i++)
        {
            float rad = Mathf.Lerp(startDeg, endDeg, i / (float)arc) * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            vh.AddVert(new Vector3(cx + cos * outerR, cy + sin * outerR), color, Vector4.zero);
            vh.AddVert(new Vector3(cx + cos * innerR, cy + sin * innerR), color, Vector4.zero);
        }
        for (int i = 0; i < arc; i++)
        {
            int a = start + 2 * i, b = a + 2;
            vh.AddTriangle(a, a + 1, b + 1);
            vh.AddTriangle(a, b + 1, b);
        }
    }

    private static void EmitLeftBar(VertexHelper vh, Rect r, float radius, int arc, float s, float width, Color color)
    {
        float xLeft = r.xMin + s, xRight = Mathf.Min(r.xMax - s, xLeft + width);
        if (xRight <= xLeft) return;
        float reach = Mathf.Max(0f, radius - s);
        float dx = xRight - xLeft;
        if (reach <= 0.01f)
        {
            AvMesh.Quad(vh, xLeft, r.yMin + s, xRight, r.yMax - s, color);
            return;
        }
        Span<Vector3> pts = stackalloc Vector3[2 * (arc + 1) + 4];
        int count = 0;
        if (dx >= reach)
        {
            for (int step = 0; step <= arc; step++) pts[count++] = Edge(r, radius, arc, step, s);
            pts[count++] = new Vector3(xRight, r.yMin + s);
            pts[count++] = new Vector3(xRight, r.yMax - s);
            for (int step = 0; step <= arc; step++) pts[count++] = Edge(r, radius, arc, 3 * (arc + 1) + step, s);
        }
        else
        {
            float yOff = reach - Mathf.Sqrt(Mathf.Max(0f, reach * reach - (reach - dx) * (reach - dx)));
            for (int step = 0; step <= arc; step++)
            {
                Vector3 p = Edge(r, radius, arc, step, s);
                if (p.x <= xRight + 0.001f) pts[count++] = p;
            }
            pts[count++] = new Vector3(xRight, r.yMin + s + yOff);
            pts[count++] = new Vector3(xRight, r.yMax - s - yOff);
            for (int step = 0; step <= arc; step++)
            {
                Vector3 p = Edge(r, radius, arc, 3 * (arc + 1) + step, s);
                if (p.x <= xRight + 0.001f) pts[count++] = p;
            }
        }
        EmitConvexFan(vh, pts, count, new Vector3(0.5f * (xLeft + xRight), r.center.y), color);
    }

    private static void EmitBottomBar(VertexHelper vh, Rect r, float radius, int arc, float s, float height, Color color)
    {
        float yBottom = r.yMin + s, yTop = Mathf.Min(r.yMax - s, yBottom + height);
        if (yTop <= yBottom) return;
        float reach = Mathf.Max(0f, radius - s);
        float dy = yTop - yBottom;
        if (reach <= 0.01f)
        {
            AvMesh.Quad(vh, r.xMin + s, yBottom, r.xMax - s, yTop, color);
            return;
        }
        Span<Vector3> pts = stackalloc Vector3[2 * (arc + 1) + 4];
        int count = 0;
        if (dy >= reach)
        {
            pts[count++] = new Vector3(r.xMin + s, yTop);
            for (int step = 0; step <= arc; step++) pts[count++] = Edge(r, radius, arc, step, s);
            for (int step = 0; step <= arc; step++) pts[count++] = Edge(r, radius, arc, (arc + 1) + step, s);
            pts[count++] = new Vector3(r.xMax - s, yTop);
        }
        else
        {
            float xOff = reach - Mathf.Sqrt(Mathf.Max(0f, reach * reach - (reach - dy) * (reach - dy)));
            pts[count++] = new Vector3(r.xMin + s + xOff, yTop);
            for (int step = 0; step <= arc; step++)
            {
                Vector3 p = Edge(r, radius, arc, step, s);
                if (p.y <= yTop + 0.001f) pts[count++] = p;
            }
            for (int step = 0; step <= arc; step++)
            {
                Vector3 p = Edge(r, radius, arc, (arc + 1) + step, s);
                if (p.y <= yTop + 0.001f) pts[count++] = p;
            }
            pts[count++] = new Vector3(r.xMax - s - xOff, yTop);
        }
        EmitConvexFan(vh, pts, count, new Vector3(r.center.x, 0.5f * (yBottom + yTop)), color);
    }

    private static void EmitConvexFan(VertexHelper vh, Span<Vector3> pts, int count, Vector3 center, Color color)
    {
        if (count < 3) return;
        int start = vh.currentVertCount;
        vh.AddVert(center, color, Vector4.zero);
        for (int i = 0; i < count; i++) vh.AddVert(pts[i], color, Vector4.zero);
        for (int i = 0; i < count; i++) vh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % count);
    }

    private static void Ring(VertexHelper vh, Rect r, float radius, int arc, float outer, float inner, Color outerColor, Color innerColor)
    {
        int start = vh.currentVertCount, n = 4 * (arc + 1);
        for (int k = 0; k < n; k++)
        {
            vh.AddVert(Edge(r, radius, arc, k, outer), outerColor, Vector4.zero);
            vh.AddVert(Edge(r, radius, arc, k, inner), innerColor, Vector4.zero);
        }
        for (int k = 0; k < n; k++)
        {
            int a = start + 2 * k, b = start + 2 * ((k + 1) % n);
            vh.AddTriangle(a, a + 1, b + 1);
            vh.AddTriangle(a, b + 1, b);
        }
    }

    // Point k of the rounded outline, inset by `inset` (negative grows it); corners run BL, BR, TR, TL.
    private static Vector3 Edge(Rect r, float radius, int arc, int k, float inset)
    {
        int corner = k / (arc + 1), step = k % (arc + 1);
        float cx = corner == 0 || corner == 3 ? r.xMin + radius : r.xMax - radius;
        float cy = corner < 2 ? r.yMin + radius : r.yMax - radius;
        float angle = (180f + 90f * corner + 90f * step / arc) * Mathf.Deg2Rad, reach = Mathf.Max(0f, radius - inset);
        return new Vector3(cx + Mathf.Cos(angle) * reach, cy + Mathf.Sin(angle) * reach);
    }
}

public enum AvGaugeShape { Bar, Segments }

public sealed class AvGaugeGraphic : MaskableGraphic
{
    public AvGaugeShape Shape;
    public int Segments = 10;
    public float SegmentGap = 2f;
    public bool ValueMarker;
    public Color Track = new Color(1f, 1f, 1f, 0.15f), FillColor = Color.white, FillEnd = Color.white;
    private float value;

    public float Value
    {
        get => value;
        set
        {
            float v = Mathf.Clamp01(float.IsNaN(value) ? 0f : value);
            if (Mathf.Abs(v - this.value) < 0.001f) return;
            this.value = v;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        switch (Shape)
        {
            case AvGaugeShape.Bar:
                Quad(vh, r.xMin, r.yMin, r.xMax, r.yMax, Track, Track);
                if (value > 0f) Quad(vh, r.xMin, r.yMin, r.xMin + r.width * value, r.yMax, FillColor, Color.Lerp(FillColor, FillEnd, value));
                break;
            case AvGaugeShape.Segments:
                int n = Mathf.Max(1, Segments), lit = AvMeshMath.SegmentsLit(n, value);
                float w = (r.width - SegmentGap * (n - 1)) / n;
                for (int i = 0; i < n; i++)
                {
                    float x = r.xMin + i * (w + SegmentGap);
                    Color c = i < lit ? Color.Lerp(FillColor, FillEnd, n == 1 ? 0f : i / (float)(n - 1)) : Track;
                    Quad(vh, x, r.yMin, x + w, r.yMax, c, c);
                }
                break;
        }
        if (ValueMarker && r.width >= 2f)
        {
            float x = Mathf.Lerp(r.xMin + 1f, r.xMax - 1f, value);
            Quad(vh, x - 1f, r.yMin - 3f, x + 1f, r.yMax + 3f, FillEnd, FillEnd);
        }
    }

    private static void Quad(VertexHelper vh, float x0, float y0, float x1, float y1, Color left, Color right)
    {
        int c = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y0), left, Vector4.zero);
        vh.AddVert(new Vector3(x0, y1), left, Vector4.zero);
        vh.AddVert(new Vector3(x1, y1), right, Vector4.zero);
        vh.AddVert(new Vector3(x1, y0), right, Vector4.zero);
        vh.AddTriangle(c, c + 1, c + 2);
        vh.AddTriangle(c, c + 2, c + 3);
    }
}

public sealed class AvQuadGraphic : MaskableGraphic
{
    protected override void OnPopulateMesh(VertexHelper vh) => vh.Clear();

    public static void Emit(VertexHelper vh, Rect r, float x, float y, float w, float h,
        Color topLeft, Color topRight, Color bottomRight, Color bottomLeft)
    {
        float x0 = r.xMin + x, x1 = x0 + w, y1 = r.yMax - y, y0 = y1 - h;
        int c = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y0), bottomLeft, Vector4.zero);
        vh.AddVert(new Vector3(x0, y1), topLeft, Vector4.zero);
        vh.AddVert(new Vector3(x1, y1), topRight, Vector4.zero);
        vh.AddVert(new Vector3(x1, y0), bottomRight, Vector4.zero);
        vh.AddTriangle(c, c + 1, c + 2);
        vh.AddTriangle(c, c + 2, c + 3);
    }
}

[DisallowMultipleComponent]
public sealed class AvSurfaceGradient : BaseMeshEffect
{
    private Color top = Color.white, bottom = Color.white;

    public static void ApplyHeader(Graphic target) =>
        Apply(target, Color.white, new Color(.76f, .82f, .86f, 1f));

    public static void Apply(Graphic target, Color top, Color bottom)
    {
        if (target == null) return;
        if (!target.TryGetComponent<AvSurfaceGradient>(out var effect)) effect = target.gameObject.AddComponent<AvSurfaceGradient>();
        if (effect.top == top && effect.bottom == bottom) return;
        effect.top = top;
        effect.bottom = bottom;
        target.SetVerticesDirty();
    }

    public override void ModifyMesh(VertexHelper vertices)
    {
        if (!IsActive() || graphic == null) return;
        Rect rect = graphic.rectTransform.rect;
        if (rect.height <= 0f) return;
        UIVertex vertex = default;
        for (int i = 0; i < vertices.currentVertCount; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            float y = (vertex.position.y - rect.yMin) / rect.height;
            vertex.color *= Color.LerpUnclamped(bottom, top, y);
            vertices.SetUIVertex(vertex, i);
        }
    }
}
