using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws the box behind cards, buttons and panels on our pages: shaded fill, border, corner brackets, coloured left or
/// bottom bar and optional cut corners.
/// </summary>
public sealed class AvFrame : MaskableGraphic
{
    public AvChamfer Chamfer;
    public float Stroke = 0.8f;
    public float Bracket;
    public bool Fill = true;
    public float Radius;
    public float TacticalCut;
    public float Shadow;
    public float Shade = 0.035f;
    public bool Recessed;
    public float LeftBarWidth;
    public float BottomBarHeight;
    public Color FillColor = new Color(0f, 0f, 0f, 0.5f);
    public Color StrokeColor = Color.white;
    public Color BracketColor = Color.white;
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

    private void ComputeFillShading(out Color bottom, out Color top)
    {
        if (Recessed && FillColor.a > 0.05f)
        {
            top = new Color(FillColor.r * 0.62f, FillColor.g * 0.62f, FillColor.b * 0.62f, FillColor.a);
            bottom = new Color(Mathf.Min(1f, FillColor.r * 1.05f), Mathf.Min(1f, FillColor.g * 1.05f), Mathf.Min(1f, FillColor.b * 1.05f), FillColor.a);
            return;
        }
        if (!Recessed && Shade > 0f && FillColor.a > 0.05f)
        {
            top = Color.Lerp(FillColor, new Color(
                Mathf.Min(1f, FillColor.r * 1.32f + 0.03f),
                Mathf.Min(1f, FillColor.g * 1.34f + 0.04f),
                Mathf.Min(1f, FillColor.b * 1.38f + 0.055f),
                FillColor.a), Shade);
            bottom = new Color(
                FillColor.r * Mathf.Max(0f, 1f - Shade * 1.1f),
                FillColor.g * Mathf.Max(0f, 1f - Shade * 1.1f),
                FillColor.b * Mathf.Max(0f, 1f - Shade * 0.95f),
                FillColor.a);
            return;
        }
        top = FillColor;
        bottom = FillColor;
    }

    private static void VerticalQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color bottom, Color top)
    {
        int i = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y0), bottom, Vector4.zero);
        vh.AddVert(new Vector3(x0, y1), top, Vector4.zero);
        vh.AddVert(new Vector3(x1, y1), top, Vector4.zero);
        vh.AddVert(new Vector3(x1, y0), bottom, Vector4.zero);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    private static void HorizontalQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color left, Color right)
    {
        int i = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y0), left, Vector4.zero);
        vh.AddVert(new Vector3(x0, y1), left, Vector4.zero);
        vh.AddVert(new Vector3(x1, y1), right, Vector4.zero);
        vh.AddVert(new Vector3(x1, y0), right, Vector4.zero);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    // Single 2-color horizontal wash quad (4.5% peak alpha is indistinguishable from 6 slices at 1/6th vertices).
    private static void LeftWash(VertexHelper vh, float x0, float y0, float x1, float y1, Color c)
    {
        float peak = 0.045f * c.a;
        if (peak <= 0.001f) return;
        HorizontalQuad(vh, x0, y0, x1, y1, c.WithAlpha(peak), c.WithAlpha(0f));
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0f || r.height <= 0f) return;
        if (TacticalCut > 0f) { TacticalPolygon(vh, r); return; }
        float s = Stroke > 0f && StrokeColor.a > 0f ? Mathf.Clamp(Stroke, 0f, .5f * Mathf.Min(r.width, r.height)) : 0f;
        float fx0 = r.xMin + s, fy0 = r.yMin + s, fx1 = r.xMax - s, fy1 = r.yMax - s;
        if (Fill && FillColor.a > 0f && fx1 > fx0 && fy1 > fy0)
        {
            ComputeFillShading(out Color bottomCol, out Color topCol);
            VerticalQuad(vh, fx0, fy0, fx1, fy1, bottomCol, topCol);
            if (!Recessed && Shade > 0f && FillColor.a > 0.05f)
                AvMesh.Quad(vh, fx0, fy0, fx1, Mathf.Min(fy1, fy0 + 1f), new Color(0f, 0f, 0f, 0.38f));
            else if (Recessed && FillColor.a > 0.05f)
                AvMesh.Quad(vh, fx0, Mathf.Max(fy0, fy1 - 2f), fx1, fy1, new Color(0f, 0f, 0f, 0.42f));
        }
        if (TopSpecularColor.a > 0f)
        {
            float x0 = Mathf.Max(fx0, r.xMin + 2f), x1 = Mathf.Min(fx1, r.xMax - 2f);
            float yTop = fy1, yBot = yTop - 1f;
            if (x1 > x0 && yBot >= fy0)
                AvMesh.Quad(vh, x0, yBot, x1, yTop, TopSpecularColor);
        }
        if (LeftBarWidth > 0f && LeftBarColor.a > 0f && fy1 > fy0)
        {
            float x1 = Mathf.Min(fx1, fx0 + LeftBarWidth);
            if (x1 > fx0)
            {
                AvMesh.Quad(vh, fx0, fy0, x1, fy1, LeftBarColor);
                if (Fill && FillColor.a > 0.01f)
                {
                    float xWash1 = Mathf.Min(fx1, fx0 + Mathf.Min(r.width * 0.24f, 32f));
                    if (xWash1 > x1)
                        LeftWash(vh, x1, fy0, xWash1, fy1, LeftBarColor);
                }
            }
        }
        if (BottomBarHeight > 0f && BottomBarColor.a > 0f)
        {
            float y1 = Mathf.Min(fy1, fy0 + BottomBarHeight);
            if (y1 > fy0) AvMesh.Quad(vh, fx0, fy0, fx1, y1, BottomBarColor);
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
            bool skipLeft = LeftBarWidth > 0f && LeftBarColor.a > 0f;
            if (!skipLeft)
            {
                // Top-left
                AvMesh.Quad(vh, r.xMin, r.yMax - t, r.xMin + L, r.yMax, BracketColor);
                AvMesh.Quad(vh, r.xMin, r.yMax - L, r.xMin + t, r.yMax - t, BracketColor);
                // Bottom-left
                AvMesh.Quad(vh, r.xMin, r.yMin, r.xMin + L, r.yMin + t, BracketColor);
                AvMesh.Quad(vh, r.xMin, r.yMin + t, r.xMin + t, r.yMin + L, BracketColor);
            }
            // Top-right
            AvMesh.Quad(vh, r.xMax - L, r.yMax - t, r.xMax, r.yMax, BracketColor);
            AvMesh.Quad(vh, r.xMax - t, r.yMax - L, r.xMax, r.yMax - t, BracketColor);
            // Bottom-right
            AvMesh.Quad(vh, r.xMax - L, r.yMin, r.xMax, r.yMin + t, BracketColor);
            AvMesh.Quad(vh, r.xMax - t, r.yMin + t, r.xMax, r.yMin + L, BracketColor);
        }
    }

    private void TacticalPolygon(VertexHelper vh, Rect r)
    {
        float minDim = Mathf.Min(r.width, r.height);
        float cut = Mathf.Min(TacticalCut, 0.38f * minDim);
        const float mc = 0f;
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
            ComputeFillShading(out Color bottomCol, out Color topCol);
            EmitShadedConvexFan(vh, inner, 8, new Vector3(r.center.x, r.center.y), iy0, iy1, bottomCol, topCol);
            if (!Recessed && Shade > 0f && FillColor.a > 0.05f && ix1 - brIn > ix0 + blIn)
                AvMesh.Quad(vh, ix0 + blIn, iy0, ix1 - brIn, Mathf.Min(iy1, iy0 + 1f), new Color(0f, 0f, 0f, 0.38f));
            else if (Recessed && FillColor.a > 0.05f && ix1 - trIn > ix0 + tlIn)
                AvMesh.Quad(vh, ix0 + tlIn, Mathf.Max(iy0, iy1 - 2f), ix1 - trIn, iy1, new Color(0f, 0f, 0f, 0.42f));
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
                if (Fill && FillColor.a > 0.01f)
                {
                    float xWashStart = Mathf.Max(xRight, ix0 + blIn);
                    float xWashEnd = Mathf.Min(ix1 - trIn, ix0 + Mathf.Min(r.width * 0.24f, 32f));
                    if (xWashEnd > xWashStart)
                        LeftWash(vh, xWashStart, iy0, xWashEnd, iy1, LeftBarColor);
                }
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
                else bar[n++] = new Vector3(ix1, yTop);
                if (dy < blIn - 0.001f) bar[n++] = new Vector3(ix0 + (blIn - dy), yTop);
                else bar[n++] = new Vector3(ix0, yTop);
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

    private static void EmitShadedConvexFan(VertexHelper vh, Span<Vector3> pts, int count, Vector3 center,
        float yMin, float yMax, Color bottom, Color top)
    {
        if (count < 3) return;
        float h = Mathf.Max(0.001f, yMax - yMin);
        int start = vh.currentVertCount;
        vh.AddVert(center, Color.Lerp(bottom, top, Mathf.Clamp01((center.y - yMin) / h)), Vector4.zero);
        for (int i = 0; i < count; i++)
            vh.AddVert(pts[i], Color.Lerp(bottom, top, Mathf.Clamp01((pts[i].y - yMin) / h)), Vector4.zero);
        for (int i = 0; i < count; i++) vh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % count);
    }

    private static void EmitConvexFan(VertexHelper vh, Span<Vector3> pts, int count, Vector3 center, Color color)
    {
        if (count < 3) return;
        int start = vh.currentVertCount;
        vh.AddVert(center, color, Vector4.zero);
        for (int i = 0; i < count; i++) vh.AddVert(pts[i], color, Vector4.zero);
        for (int i = 0; i < count; i++) vh.AddTriangle(start, start + 1 + i, start + 1 + (i + 1) % count);
    }
}

public enum AvGaugeShape { Bar, Segments }

/// <summary>Draws a horizontal level gauge from 0 to 1 on our pages, as a solid bar or as lit segments, with an optional marker line at the value.</summary>
public sealed class AvGaugeGraphic : MaskableGraphic
{
    public AvGaugeShape Shape;
    public int Segments = 10;
    public float SegmentGap = 2f;
    public bool ValueMarker;
    public Color Track = new Color(1f, 1f, 1f, 0.15f), FillColor = Color.white, FillEnd = Color.white;
    private float value;

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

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

    public void Paint(Color track, Color fillColor, Color fillEnd)
    {
        if (Track == track && FillColor == fillColor && FillEnd == fillEnd) return;
        Track = track;
        FillColor = fillColor;
        FillEnd = fillEnd;
        SetVerticesDirty();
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

public enum AvFadeEdge : byte { Left, Right, Top, Bottom }

public sealed class AvEdgeFade : MaskableGraphic
{
    public AvFadeEdge Edge;
    public Color FadeColor = Color.clear;

    public static AvEdgeFade Add(RectTransform parent, string name, AvFadeEdge edge)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var fade = go.AddComponent<AvEdgeFade>();
        fade.Edge = edge;
        fade.raycastTarget = false;
        return fade;
    }

    public void Paint(Color color)
    {
        if (FadeColor == color) return;
        FadeColor = color;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0f || r.height <= 0f || FadeColor.a <= 0.001f) return;
        Color solid = FadeColor;
        Color clear = new Color(FadeColor.r, FadeColor.g, FadeColor.b, 0f);
        Color bl = clear, tl = clear, tr = clear, br = clear;
        switch (Edge)
        {
            case AvFadeEdge.Left: bl = tl = solid; break;
            case AvFadeEdge.Right: br = tr = solid; break;
            case AvFadeEdge.Top: tl = tr = solid; break;
            default: bl = br = solid; break;
        }
        vh.AddVert(new Vector3(r.xMin, r.yMin), bl, Vector4.zero);
        vh.AddVert(new Vector3(r.xMin, r.yMax), tl, Vector4.zero);
        vh.AddVert(new Vector3(r.xMax, r.yMax), tr, Vector4.zero);
        vh.AddVert(new Vector3(r.xMax, r.yMin), br, Vector4.zero);
        vh.AddTriangle(0, 1, 2);
        vh.AddTriangle(0, 2, 3);
    }
}
