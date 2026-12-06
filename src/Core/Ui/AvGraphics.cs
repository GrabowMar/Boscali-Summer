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
    public Color FillColor = new Color(0f, 0f, 0f, 0.5f);
    public Color StrokeColor = Color.white;
    public Color BracketColor = Color.white;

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
        float s = StrokeColor.a > 0f ? Mathf.Clamp(Stroke, 0f, .5f * Mathf.Min(r.width, r.height)) : 0f;
        if (Fill && FillColor.a > 0f)
            AvMesh.Quad(vh, r.xMin + s, r.yMin + s, r.xMax - s, r.yMax - s, FillColor);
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

public sealed class AvLineGraphic : MaskableGraphic
{
    public const int MaxPoints = 512;
    public float Thickness = 1.5f;
    public bool FillUnder = true;
    public Color LineColor = Color.white, FillTop = new Color(1f, 1f, 1f, 0.18f), FillBottom = new Color(1f, 1f, 1f, 0f);
    private readonly float[] xs = new float[MaxPoints], ys = new float[MaxPoints];
    private int count;

    public void SetPoints(float[] xs01, float[] ys01, int n)
    {
        n = Mathf.Clamp(n, 0, MaxPoints);
        if (xs01 == null || ys01 == null) n = 0;
        for (int i = 0; i < n; i++) { xs[i] = Mathf.Clamp01(xs01[i]); ys[i] = Mathf.Clamp01(ys01[i]); }
        count = n;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (count < 2) return;
        Rect r = GetPixelAdjustedRect();
        if (FillUnder)
        {
            for (int i = 1; i < count; i++)
            {
                Vector2 a = P(r, i - 1), b = P(r, i);
                int c = vh.currentVertCount;
                vh.AddVert(new Vector3(a.x, r.yMin), FillBottom, Vector4.zero);
                vh.AddVert(new Vector3(a.x, a.y), Color.Lerp(FillBottom, FillTop, ys[i - 1]), Vector4.zero);
                vh.AddVert(new Vector3(b.x, b.y), Color.Lerp(FillBottom, FillTop, ys[i]), Vector4.zero);
                vh.AddVert(new Vector3(b.x, r.yMin), FillBottom, Vector4.zero);
                vh.AddTriangle(c, c + 1, c + 2);
                vh.AddTriangle(c, c + 2, c + 3);
            }
        }
        float h = Thickness * 0.5f;
        for (int i = 1; i < count; i++)
        {
            Vector2 a = P(r, i - 1), b = P(r, i);
            Vector2 d = (b - a).normalized, n = new Vector2(-d.y, d.x) * h;
            a -= d * h;
            b += d * h;
            int c = vh.currentVertCount;
            vh.AddVert(a - n, LineColor, Vector4.zero);
            vh.AddVert(a + n, LineColor, Vector4.zero);
            vh.AddVert(b + n, LineColor, Vector4.zero);
            vh.AddVert(b - n, LineColor, Vector4.zero);
            vh.AddTriangle(c, c + 1, c + 2);
            vh.AddTriangle(c, c + 2, c + 3);
        }
    }

    private Vector2 P(Rect r, int i) => new Vector2(r.xMin + xs[i] * r.width, r.yMin + ys[i] * r.height);
}

public sealed class AvQuadGraphic : MaskableGraphic
{
    public const int MaxQuads = 640;

    private struct Quad
    {
        public float X, Y, W, H;
        public Color A, B;
        public bool Horizontal, Tinted;
    }

    private Quad[] quads = new Quad[32];
    private int count;

    public void Begin() => count = 0;

    public void Add(float x, float y, float w, float h) => Push(new Quad { X = x, Y = y, W = w, H = h, Tinted = true });

    public void Add(float x, float y, float w, float h, Color c) => Add(x, y, w, h, c, c, false);

    public void Add(float x, float y, float w, float h, Color a, Color b, bool horizontal) =>
        Push(new Quad { X = x, Y = y, W = w, H = h, A = a, B = b, Horizontal = horizontal });

    public void End() => SetVerticesDirty();

    private void Push(Quad q)
    {
        if (q.W <= 0f || q.H <= 0f) return;
        if (count == quads.Length)
        {
            if (count >= MaxQuads) return;
            Array.Resize(ref quads, Mathf.Min(count * 2, MaxQuads));
        }
        quads[count++] = q;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = rectTransform.rect;
        for (int i = 0; i < count; i++)
        {
            Quad q = quads[i];
            if (q.Tinted) Emit(vh, r, q.X, q.Y, q.W, q.H, color, color, color, color);
            else if (q.Horizontal) Emit(vh, r, q.X, q.Y, q.W, q.H, q.A, q.B, q.B, q.A);
            else Emit(vh, r, q.X, q.Y, q.W, q.H, q.A, q.A, q.B, q.B);
        }
    }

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
