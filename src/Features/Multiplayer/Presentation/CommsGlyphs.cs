using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// The line shapes of the ping symbols (mark, enemy, SAM, attack, defend, rally, help, spike) and the landing zone, as
/// strokes in a unit square.
/// </summary>
internal static class CommsGlyphs
{
    private static readonly Dictionary<string, float[][]> cache = new Dictionary<string, float[][]>();

    public static float[][] Get(string key)
    {
        if (string.IsNullOrEmpty(key)) key = "mark";
        if (cache.TryGetValue(key, out float[][] strokes)) return strokes;
        strokes = Build(key) ?? new[] { Circle(0f, 0f, 0.8f, 20) };
        cache[key] = strokes;
        return strokes;
    }

    private static float[][] Build(string key)
    {
        switch (key)
        {
            case "mark":
                return new[] { Poly(0f, 0.9f, 0.9f, 0f, 0f, -0.9f, -0.9f, 0f), Circle(0f, 0f, 0.18f, 10) };
            case "enemy":
                return new[]
                {
                    Poly(0f, 0.95f, 0.95f, 0f, 0f, -0.95f, -0.95f, 0f),
                    Line(-0.38f, 0.38f, 0.38f, -0.38f), Line(-0.38f, -0.38f, 0.38f, 0.38f),
                };
            case "sam":
                return new[]
                {
                    Poly(0f, 0.95f, 0.22f, 0.45f, 0.22f, -0.45f, -0.22f, -0.45f, -0.22f, 0.45f),
                    Open(0.22f, -0.2f, 0.5f, -0.6f, 0.22f, -0.45f),
                    Open(-0.22f, -0.2f, -0.5f, -0.6f, -0.22f, -0.45f),
                    Line(-0.7f, -0.85f, 0.7f, -0.85f),
                };
            case "attack":
                return new[]
                {
                    Circle(0f, 0f, 0.62f, 20),
                    Line(0f, 0.95f, 0f, 0.35f), Line(0f, -0.95f, 0f, -0.35f),
                    Line(0.95f, 0f, 0.35f, 0f), Line(-0.95f, 0f, -0.35f, 0f),
                };
            case "defend":
                return new[]
                {
                    Poly(-0.75f, 0.8f, 0.75f, 0.8f, 0.75f, 0.1f, 0.4f, -0.5f, 0f, -0.9f, -0.4f, -0.5f, -0.75f, 0.1f),
                    Line(0f, 0.55f, 0f, -0.45f),
                };
            case "rally":
                return new[] { Pin(), Circle(0f, 0.35f, 0.2f, 10) };
            case "help":
                return new[]
                {
                    Circle(0f, 0f, 0.85f, 22),
                    Line(0f, 0.5f, 0f, -0.5f), Line(-0.5f, 0f, 0.5f, 0f),
                };
            case "spike":
                return new[]
                {
                    Poly(0f, 0.95f, 0.45f, 0.35f, 0f, 0.5f, -0.45f, 0.35f),
                    Arc(0f, -0.9f, 0.55f, 40f, 140f, 8), Arc(0f, -0.9f, 0.95f, 50f, 130f, 10),
                    Circle(0f, -0.9f, 0.08f, 6),
                };
            case "arrow":
                return new[] { Line(-0.85f, -0.85f, 0.8f, 0.8f), Open(0.15f, 0.85f, 0.85f, 0.85f, 0.85f, 0.15f) };
            case "lz":
                return new[]
                {
                    Arc(0f, 0.05f, 0.8f, 0f, 180f, 16), Line(-0.8f, 0.05f, 0.8f, 0.05f),
                    Line(-0.8f, 0.05f, 0f, -0.6f), Line(0.8f, 0.05f, 0f, -0.6f),
                    Line(-0.6f, -0.9f, 0.6f, -0.9f),
                };
            default:
                return null;
        }
    }

    private static float[] Open(params float[] points) => points;

    private static float[] Poly(params float[] points)
    {
        var closed = new float[points.Length + 2];
        Array.Copy(points, closed, points.Length);
        closed[points.Length] = points[0];
        closed[points.Length + 1] = points[1];
        return closed;
    }

    private static float[] Line(float x1, float y1, float x2, float y2) => new[] { x1, y1, x2, y2 };
    private static float[] Circle(float cx, float cy, float r, int segments) => Arc(cx, cy, r, 0f, 360f, segments);

    private static float[] Arc(float cx, float cy, float r, float fromDeg, float toDeg, int segments)
    {
        var points = new float[(segments + 1) * 2];
        for (int i = 0; i <= segments; i++)
        {
            double a = (fromDeg + (toDeg - fromDeg) * i / segments) * Math.PI / 180.0;
            points[i * 2] = cx + (float)Math.Cos(a) * r;
            points[i * 2 + 1] = cy + (float)Math.Sin(a) * r;
        }
        return points;
    }

    private static float[] Pin()
    {
        float[] head = Arc(0f, 0.35f, 0.55f, -35f, 215f, 16);
        var points = new float[head.Length + 4];
        Array.Copy(head, points, head.Length);
        points[head.Length] = 0f;
        points[head.Length + 1] = -0.95f;
        points[head.Length + 2] = head[0];
        points[head.Length + 3] = head[1];
        return points;
    }
}

/// <summary>Turns ping symbols into mesh lines with a dark outline, and gives the colours for comms tones and pen inks on the map and in the cockpit.</summary>
internal static class CommsMesh
{
    public static readonly Color32 Under = new Color32(8, 10, 14, 170);

    public static Color32 Tone(CommsTone tone, byte alpha = 255)
    {
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        Color c;
        switch (tone)
        {
            case CommsTone.Danger: c = palette.Alert; break;
            case CommsTone.Caution: c = palette.Warning; break;
            case CommsTone.Friendly:
            case CommsTone.Fun: c = palette.AllClear; break;
            default: c = palette.Warning; break;
        }
        Color32 c32 = c;
        c32.a = alpha;
        return c32;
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

    public static void Glyph(BoscaliSummer.Core.Ui.Pure.AvQuadBuffer buf, string key, Vector2 centre, float half,
        float strokeWidth, BoscaliSummer.Core.Ui.Pure.Rgba ink, bool under, float rotationDegrees = 0f)
    {
        float[][] strokes = CommsGlyphs.Get(key);
        float cos = Mathf.Cos(rotationDegrees * Mathf.Deg2Rad), sin = Mathf.Sin(rotationDegrees * Mathf.Deg2Rad);
        if (under)
        {
            var underRgba = new BoscaliSummer.Core.Ui.Pure.Rgba(Under.r / 255f, Under.g / 255f, Under.b / 255f, Under.a / 255f);
            Pass(buf, strokes, centre, half, strokeWidth * 1.9f + 1.2f, underRgba, cos, sin);
        }
        Pass(buf, strokes, centre, half, strokeWidth, ink, cos, sin);
    }

    private static void Pass(BoscaliSummer.Core.Ui.Pure.AvQuadBuffer buf, float[][] strokes, Vector2 centre, float half,
        float strokeWidth, BoscaliSummer.Core.Ui.Pure.Rgba ink, float cos, float sin)
    {
        for (int s = 0; s < strokes.Length; s++)
        {
            float[] p = strokes[s];
            for (int i = 2; i + 1 < p.Length; i += 2)
            {
                Vector2 a = centre + Rotate(p[i - 2], p[i - 1], cos, sin) * half;
                Vector2 b = centre + Rotate(p[i], p[i + 1], cos, sin) * half;
                BoscaliSummer.Core.Ui.Pure.AvStrokes.Line(buf, a.x, a.y, b.x, b.y, strokeWidth, ink);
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

    protected override void Awake()
    {
        base.Awake();
        raycastTarget = false;
    }

    public void Set(string glyph, Color tint, float stroke = 1.1f, bool underStroke = false)
    {
        bool dirty = glyph != key || !Mathf.Approximately(stroke, thickness) || under != underStroke;
        key = glyph;
        thickness = stroke;
        under = underStroke;
        AvBind.Color(this, tint);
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
