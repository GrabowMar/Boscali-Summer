using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Comms.Domain;
using BoscaliSummer.Ui;

namespace BoscaliSummer.Features.Comms.Presentation
{
    internal static class CommsMesh
    {
        public static readonly Color32 Under = new Color32(8, 10, 14, 170);

        public static Color32 Tone(CommsTone tone, byte alpha = 255)
        {
            switch (tone)
            {
                case CommsTone.Danger: return new Color32(255, 74, 61, alpha);
                case CommsTone.Caution: return new Color32(255, 176, 46, alpha);
                case CommsTone.Friendly: return new Color32(88, 200, 255, alpha);
                case CommsTone.Fun: return new Color32(255, 128, 214, alpha);
                default: return new Color32(214, 236, 246, alpha);
            }
        }

        public static Color32 Ink(int pen, byte alpha = 255)
        {
            PenInk ink = CommsCatalog.Pens[pen < 0 || pen >= CommsCatalog.Pens.Length ? 0 : pen];
            return new Color32(ink.R, ink.G, ink.B, alpha);
        }

        public static Color32 Fade(Color32 colour, float alpha)
        {
            colour.a = (byte)Mathf.Clamp(Mathf.RoundToInt(colour.a * Mathf.Clamp01(alpha)), 0, 255);
            return colour;
        }

        public static void Glyph(VertexHelper vh, string key, Vector2 centre, float half, float halfWidth,
            Color32 ink, bool under, float rotationDegrees = 0f)
        {
            float[][] strokes = CommsGlyphs.Get(key);
            float cos = Mathf.Cos(rotationDegrees * Mathf.Deg2Rad), sin = Mathf.Sin(rotationDegrees * Mathf.Deg2Rad);
            if (under) Pass(vh, strokes, centre, half, halfWidth * 1.9f + 0.6f, Under, cos, sin);
            Pass(vh, strokes, centre, half, halfWidth, ink, cos, sin);
        }

        private static void Pass(VertexHelper vh, float[][] strokes, Vector2 centre, float half, float halfWidth,
            Color32 ink, float cos, float sin)
        {
            for (int s = 0; s < strokes.Length; s++)
            {
                float[] p = strokes[s];
                for (int i = 2; i + 1 < p.Length; i += 2)
                {
                    Vector2 a = centre + Rotate(p[i - 2], p[i - 1], cos, sin) * half;
                    Vector2 b = centre + Rotate(p[i], p[i + 1], cos, sin) * half;
                    AvMesh.Segment(vh, a, b, halfWidth, ink);
                }
            }
        }

        private static Vector2 Rotate(float x, float y, float cos, float sin) =>
            new Vector2(x * cos - y * sin, x * sin + y * cos);
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class CommsGlyphGraphic : MaskableGraphic
    {
        private string key = "mark";
        private float rotation;
        private float thickness = 1.1f;
        private bool under;

        public void Set(string glyph, Color tint, float stroke = 1.1f, bool underStroke = false)
        {
            bool dirty = glyph != key || !Mathf.Approximately(stroke, thickness) || under != underStroke;
            key = glyph;
            thickness = stroke;
            under = underStroke;
            if (color != tint) color = tint;
            if (dirty) SetVerticesDirty();
        }

        public void SetRotation(float degrees)
        {
            if (Mathf.Abs(degrees - rotation) < 0.5f) return;
            rotation = degrees;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            float half = Mathf.Min(r.width, r.height) * 0.5f - thickness;
            if (half <= 0.5f) return;
            CommsMesh.Glyph(vh, key, r.center, half, thickness, color, under, rotation);
        }
    }
}
