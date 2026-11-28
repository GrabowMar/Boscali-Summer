using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui
{
    internal static class AvMesh
    {
        public static void Quad(VertexHelper vh, float x0, float y0, float x1, float y1, Color c)
        {
            int i = vh.currentVertCount;
            vh.AddVert(new Vector3(x0, y0), c, Vector4.zero); vh.AddVert(new Vector3(x0, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(x1, y1), c, Vector4.zero); vh.AddVert(new Vector3(x1, y0), c, Vector4.zero);
            vh.AddTriangle(i, i + 1, i + 2); vh.AddTriangle(i, i + 2, i + 3);
        }

        public static void Fan(VertexHelper vh, AvV2[] p, Color c)
        {
            int i = vh.currentVertCount;
            for (int k = 0; k < p.Length; k++) vh.AddVert(new Vector3(p[k].X, p[k].Y), c, Vector4.zero);
            for (int k = 1; k + 1 < p.Length; k++) vh.AddTriangle(i, i + k, i + k + 1);
        }

        public static void Outline(VertexHelper vh, Rect r, Color c)
        {
            Quad(vh, r.xMin, r.yMin, r.xMax, r.yMin + 1f, c); Quad(vh, r.xMin, r.yMax - 1f, r.xMax, r.yMax, c);
            Quad(vh, r.xMin, r.yMin + 1f, r.xMin + 1f, r.yMax - 1f, c); Quad(vh, r.xMax - 1f, r.yMin + 1f, r.xMax, r.yMax - 1f, c);
        }

        public static void Segment(VertexHelper vh, Vector2 a, Vector2 b, float halfWidth, Color32 ink, float cap = 0.5f)
        {
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-5f) return;
            Vector2 side = new Vector2(-delta.y, delta.x) / length * halfWidth;
            Vector2 along = delta / length * (halfWidth * cap);
            Quad(vh, a - along - side, a - along + side, b + along + side, b + along - side, ink);
        }

        public static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 ink)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.color = ink;
            int index = vh.currentVertCount;
            vertex.position = a;
            vh.AddVert(vertex);
            vertex.position = b;
            vh.AddVert(vertex);
            vertex.position = c;
            vh.AddVert(vertex);
            vertex.position = d;
            vh.AddVert(vertex);
            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);
        }

        public static void Disc(VertexHelper vh, Vector2 centre, float radius, Color32 ink, int segments = 12)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.color = ink;
            int start = vh.currentVertCount;
            vertex.position = centre;
            vh.AddVert(vertex);
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                vertex.position = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                vh.AddVert(vertex);
            }
            for (int i = 0; i < segments; i++) vh.AddTriangle(start, start + 1 + i, start + 2 + i);
        }

        public static void Ring(VertexHelper vh, Vector2 centre, float radius, float halfWidth, Color32 ink, int segments = 32)
        {
            Vector2 previous = centre + new Vector2(radius, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                Vector2 next = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                Segment(vh, previous, next, halfWidth, ink);
                previous = next;
            }
        }

        public static void Dashed(VertexHelper vh, Vector2 a, Vector2 b, float halfWidth, float dash, float gap, Color32 ink)
        {
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-5f || dash <= 0f) return;
            Vector2 unit = delta / length;
            int budget = 256;
            for (float t = 0f; t < length && budget-- > 0; t += dash + gap)
                Segment(vh, a + unit * t, a + unit * Mathf.Min(length, t + dash), halfWidth, ink);
        }

    }

    public sealed class AvHazardGraphic : MaskableGraphic
    {
        public Color FillColor = Color.white, FrameColor = new Color(1f, 1f, 1f, 0.3f);
        public float Period = 8f;
        private float value;

        public float Value
        {
            get => value;
            set { float v = Mathf.Clamp01(float.IsNaN(value) ? 0f : value); if (Mathf.Abs(v - this.value) < 0.001f) return; this.value = v; SetVerticesDirty(); }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            AvMesh.Outline(vh, r, FrameColor);
            float x0 = r.xMin + 2f, x1 = r.xMax - 2f, y0 = r.yMin + 2f, y1 = r.yMax - 2f;
            if (value <= 0f || x1 <= x0) return;
            foreach (AvV2[] s in AvPortalMath.HazardStripes(x0, y0, x0 + (x1 - x0) * value, y1, Period)) AvMesh.Fan(vh, s, FillColor);
        }
    }
}

namespace BoscaliSummer.Ui
{
    public sealed class AvGroundGraphic : MaskableGraphic
    {
        private const float Pitch = 32f, Arm = 2.5f, Inset = 12f, Clear = 10f;
        private float top;

        public float Top
        {
            get => top;
            set { if (Mathf.Abs(value - top) < 0.5f) return; top = value; SetVerticesDirty(); }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 2f * Inset || r.height < 2f * Inset) return;
            Color minor = color, major = color;
            major.a = Mathf.Min(1f, major.a * 1.8f);
            int cols = Mathf.FloorToInt((r.width - 2f * Inset) / Pitch), rows = Mathf.FloorToInt((r.height - 2f * Inset) / Pitch);
            float x0 = Mathf.Round(r.center.x - cols * Pitch * 0.5f), y0 = Mathf.Round(r.yMax - Inset), floor = r.yMax - top - Clear;
            for (int j = 0; j <= rows; j++)
                for (int i = 0; i <= cols && y0 - j * Pitch + 4f <= floor; i++)
                {
                    bool big = i % 4 == 0 && j % 4 == 0;
                    float a = big ? 4f : Arm, x = x0 + i * Pitch, y = y0 - j * Pitch;
                    Color c = big ? major : minor;
                    AvMesh.Quad(vh, x - a, y - 0.5f, x + a, y + 0.5f, c);
                    AvMesh.Quad(vh, x - 0.5f, y - a, x + 0.5f, y + a, c);
                }
        }
    }
}
