using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvFrame : MaskableGraphic
{
    public AvChamfer Chamfer;
    public float Stroke = AvGeomMath.DefaultStroke;
    public float Bracket;
    public float TopAccentHeight;
    public bool Fill = true;
    public Color FillColor = new Color(0f, 0f, 0f, 0.5f);
    public Color StrokeColor = Color.white;
    public Color BracketColor = Color.white;
    public Color TopAccentColor = Color.clear;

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

        float requestedStroke = StrokeColor.a > 0f ? Stroke : 0f;
        Span<AvV2> outer = stackalloc AvV2[8];
        Span<AvV2> inner = stackalloc AvV2[8];
        float s = AvGeomMath.MiteredBorderContours(r.xMin, r.yMin, r.xMax, r.yMax, Chamfer, requestedStroke, outer, inner);

        if (Fill && FillColor.a > 0f)
        {
            Span<AvV2> fillPoly = stackalloc AvV2[8];
            int count = AvGeomMath.CompactContour(inner, fillPoly);
            EmitFan(vh, fillPoly, count, FillColor);
        }

        if (TopAccentHeight > 0f && TopAccentColor.a > 0f)
        {
            float iw = r.width - 2f * s;
            float ih = r.height - 2f * s;
            if (iw > 0f && ih > 0f)
            {
                AvChamfer cOut = AvGeomMath.ClampChamfer(Chamfer, r.width, r.height);
                float inset = s * 0.58578643763f;
                var cIn = new AvChamfer
                {
                    TL = Mathf.Max(0f, cOut.TL - inset),
                    TR = Mathf.Max(0f, cOut.TR - inset),
                    BR = Mathf.Max(0f, cOut.BR - inset),
                    BL = Mathf.Max(0f, cOut.BL - inset),
                };
                Span<AvV2> accentPoly = stackalloc AvV2[6];
                int accentCount = AvGeomMath.TopAccentPolygon(
                    r.xMin + s, r.yMin + s, r.xMax - s, r.yMax - s,
                    cIn, TopAccentHeight, accentPoly);
                EmitFan(vh, accentPoly, accentCount, TopAccentColor);
            }
        }

        if (s > 0f)
        {
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) & 7;
                bool outerSame = AvGeomMath.Near(outer[i], outer[next]);
                bool innerSame = AvGeomMath.Near(inner[i], inner[next]);
                if (outerSame && innerSame) continue;
                if (innerSame) EmitTriangle(vh, outer[i], outer[next], inner[i], StrokeColor);
                else if (outerSame) EmitTriangle(vh, outer[i], inner[next], inner[i], StrokeColor);
                else EmitQuad(vh, outer[i], outer[next], inner[next], inner[i], StrokeColor);
            }
        }

        if (Bracket > 0f && BracketColor.a > 0f)
        {
            Span<AvV2> quads = stackalloc AvV2[48];
            int qCount = AvGeomMath.CornerBrackets(
                r.xMin, r.yMin, r.xMax, r.yMax,
                Chamfer, Bracket, Mathf.Max(1f, s), quads);
            for (int q = 0; q < qCount; q++)
            {
                int o = q * 4;
                if (AvGeomMath.Near(quads[o + 2], quads[o + 3]))
                    EmitTriangle(vh, quads[o], quads[o + 1], quads[o + 2], BracketColor);
                else
                    EmitQuad(vh, quads[o], quads[o + 1], quads[o + 2], quads[o + 3], BracketColor);
            }
        }
    }

    private static void EmitFan(VertexHelper vh, ReadOnlySpan<AvV2> poly, int count, Color color)
    {
        if (count < 3) return;
        int start = vh.currentVertCount;
        for (int i = 0; i < count; i++)
            vh.AddVert(new Vector3(poly[i].X, poly[i].Y), color, Vector4.zero);
        for (int i = 1; i + 1 < count; i++)
            vh.AddTriangle(start, start + i, start + i + 1);
    }

    private static void EmitTriangle(VertexHelper vh, AvV2 a, AvV2 b, AvV2 c, Color color)
    {
        int start = vh.currentVertCount;
        vh.AddVert(new Vector3(a.X, a.Y), color, Vector4.zero);
        vh.AddVert(new Vector3(b.X, b.Y), color, Vector4.zero);
        vh.AddVert(new Vector3(c.X, c.Y), color, Vector4.zero);
        vh.AddTriangle(start, start + 1, start + 2);
    }

    private static void EmitQuad(VertexHelper vh, AvV2 a, AvV2 b, AvV2 c, AvV2 d, Color color)
    {
        int start = vh.currentVertCount;
        vh.AddVert(new Vector3(a.X, a.Y), color, Vector4.zero);
        vh.AddVert(new Vector3(b.X, b.Y), color, Vector4.zero);
        vh.AddVert(new Vector3(c.X, c.Y), color, Vector4.zero);
        vh.AddVert(new Vector3(d.X, d.Y), color, Vector4.zero);
        vh.AddTriangle(start, start + 1, start + 2);
        vh.AddTriangle(start, start + 2, start + 3);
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
