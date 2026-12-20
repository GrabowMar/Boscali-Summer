using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Exact physical basis extracted from an authored cockpit display mesh quad.
/// Front face points toward the pilot along <see cref="Normal"/>; WorldSpace Canvas faces <c>-Z</c>.
/// </summary>
internal struct MegaplaneQuadFrame
{
    public Vector3 Center;
    public Vector3 Right;
    public Vector3 Up;
    public Vector3 Normal;
    public float Width;
    public float Height;

    public static bool TryFromMeshVertices(
        Vector3[] verts,
        Vector3[] normals,
        Vector2[] uvs,
        int[] indices,
        int start,
        int count,
        out MegaplaneQuadFrame frame)
    {
        frame = default;
        if (verts == null || normals == null || uvs == null || indices == null || count < 3)
            return false;

        Vector3 sumPos = Vector3.zero;
        Vector3 sumNrm = Vector3.zero;
        int valid = 0;
        for (int i = start; i < start + count && i < indices.Length; i++)
        {
            int vi = indices[i];
            if (vi < 0 || vi >= verts.Length) continue;
            sumPos += verts[vi];
            sumNrm += normals[vi];
            valid++;
        }
        if (valid < 3 || sumNrm.sqrMagnitude < 1e-6f) return false;

        Vector3 nrm = sumNrm.normalized;
        Vector3 center = sumPos / valid;

        // Pick UV-increasing edge for horizontal axis.
        Vector3 right = Vector3.zero;
        float bestDu = 0.05f;
        for (int i = start; i + 2 < start + count && i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            TestEdge(a, b);
            TestEdge(b, c);
            TestEdge(c, a);
        }
        void TestEdge(int i0, int i1)
        {
            float du = uvs[i1].x - uvs[i0].x;
            float dv = Mathf.Abs(uvs[i1].y - uvs[i0].y);
            if (du > bestDu && du > dv * 1.5f)
            {
                Vector3 edge = verts[i1] - verts[i0];
                edge -= nrm * Vector3.Dot(edge, nrm);
                if (edge.sqrMagnitude > 1e-6f)
                {
                    bestDu = du;
                    right = edge.normalized;
                }
            }
        }
        if (right.sqrMagnitude < 1e-6f)
            right = Vector3.Cross(Mathf.Abs(nrm.y) > 0.9f ? Vector3.forward : Vector3.up, nrm).normalized;

        Vector3 up = Vector3.Cross(right, nrm);
        if (up.sqrMagnitude < 1e-6f) return false;
        up.Normalize();
        right = Vector3.Cross(nrm, up).normalized;

        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int i = start; i < start + count && i < indices.Length; i++)
        {
            Vector3 d = verts[indices[i]] - center;
            float px = Vector3.Dot(d, right);
            float py = Vector3.Dot(d, up);
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
        }
        float w = maxX - minX;
        float h = maxY - minY;
        if (w < 0.02f || h < 0.02f) return false;

        Vector3 adjustedCenter = center + right * ((minX + maxX) * 0.5f) + up * ((minY + maxY) * 0.5f);
        frame = new MegaplaneQuadFrame
        {
            Center = adjustedCenter,
            Right = right,
            Up = up,
            Normal = nrm,
            Width = w,
            Height = h,
        };
        return true;
    }

    public static bool TryFromMeshBounds(Mesh mesh, out MegaplaneQuadFrame frame)
    {
        frame = default;
        if (mesh == null || !mesh.isReadable) return false;
        Vector3[] v = mesh.vertices;
        Vector3[] n = mesh.normals;
        Vector2[] uv = mesh.uv;
        int[] tris = mesh.triangles;
        if (v.Length < 3 || n.Length != v.Length || uv.Length != v.Length || tris.Length < 3)
            return false;
        return TryFromMeshVertices(v, n, uv, tris, 0, tris.Length, out frame);
    }

    public Canvas CreateWorldCanvas(
        Transform parent,
        string name,
        float pxW,
        float pxH,
        int layer,
        float offsetAlongNormal,
        out RectTransform root)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.localPosition = Center + Normal * offsetAlongNormal;
        // Unity uGUI Canvas front face is -Z; align -Z with Normal pointing toward the pilot.
        rt.localRotation = Quaternion.LookRotation(-Normal, Up);
        rt.sizeDelta = new Vector2(pxW, pxH);
        rt.localScale = new Vector3(Width / pxW, Height / pxH, 1f);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 2;
        canvas.enabled = false;
        root = rt;
        return canvas;
    }
}

/// <summary>
/// Zero-alloc vector artificial horizon with rotated sky/earth split, pitch ladder,
/// fixed bank scale, roll pointer, and fixed aircraft director symbol.
/// </summary>
internal sealed class GrozaHorizonGraphic : MaskableGraphic
{
    public Color SkyColor;
    public Color GroundColor;
    public Color LineColor;
    public Color AccentColor;

    private SpringDamper bankSpring;
    private SpringDamper pitchSpring;
    private float lastBank;
    private float lastPitch;
    private bool initialized;

    public static GrozaHorizonGraphic Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(GrozaHorizonGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<GrozaHorizonGraphic>();
        g.SkyColor = Color.Lerp(palette.Ground, palette.Info, 0.34f);
        g.GroundColor = Color.Lerp(palette.Ground, palette.Caution, 0.24f);
        g.LineColor = palette.Ink;
        g.AccentColor = palette.Accent;
        g.raycastTarget = false;
        return g;
    }

    public void Step(float bankRad, float pitchDeg, float dt)
    {
        if (!initialized || AvMotion.ReducedMotion)
        {
            bankSpring.Snap(bankRad);
            pitchSpring.Snap(pitchDeg);
            initialized = true;
            lastBank = bankRad;
            lastPitch = pitchDeg;
            SetVerticesDirty();
            return;
        }
        float b = bankSpring.Step(bankRad, dt, 16f, 0.88f);
        float p = pitchSpring.Step(pitchDeg, dt, 16f, 0.88f);
        if (Mathf.Abs(b - lastBank) > 0.001f || Mathf.Abs(p - lastPitch) > 0.04f)
        {
            lastBank = b;
            lastPitch = p;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 8f || r.height <= 8f) return;

        Vector2 c = r.center;
        float halfW = r.width * 0.5f;
        float halfH = r.height * 0.5f;
        float bank = bankSpring.Value;
        float pitchPx = Mathf.Clamp(pitchSpring.Value * (r.height / 76f), -halfH * 0.82f, halfH * 0.82f);
        float sin = Mathf.Sin(bank);
        float cos = Mathf.Cos(bank);
        Vector2 upAxis = new Vector2(-sin, cos);
        Vector2 rightAxis = new Vector2(cos, sin);

        // Background earth then sky clipped via axis-aligned half-planes around horizon line.
        float span = Mathf.Max(r.width, r.height) * 1.4f;
        Vector2 hCenter = c + upAxis * pitchPx;

        // Emit large sky/ground polygons clamped to rect via vertical/horizontal strips (zero mask alloc).
        const int cols = 12;
        float cw = r.width / cols;
        for (int i = 0; i < cols; i++)
        {
            float x0 = r.xMin + i * cw;
            float x1 = x0 + cw;
            float xm = (x0 + x1) * 0.5f;
            float horizonY = Mathf.Abs(cos) < 0.08f
                ? (sin * (xm - hCenter.x) > 0f ? r.yMax : r.yMin)
                : hCenter.y + (xm - hCenter.x) * (sin / cos);
            float cy = Mathf.Clamp(horizonY, r.yMin, r.yMax);
            if (cy > r.yMin + 0.5f)
                AircraftCockpitUiKit.EmitQuad(vh, x0, r.yMin, x1, cy, GroundColor);
            if (cy < r.yMax - 0.5f)
                AircraftCockpitUiKit.EmitQuad(vh, x0, cy, x1, r.yMax, SkyColor);
        }

        // Horizon bar
        EmitClippedLine(vh, r, hCenter - rightAxis * span, hCenter + rightAxis * span, 2.2f, LineColor);

        // Pitch ladder (-40..+40 deg in 10-deg major & 5-deg minor rungs)
        float pxPerDeg = r.height / 76f;
        for (int deg = -40; deg <= 40; deg += 5)
        {
            if (deg == 0) continue;
            float dy = (deg - pitchSpring.Value) * pxPerDeg;
            if (Mathf.Abs(dy) > halfH * 0.78f) continue;
            bool major = (deg % 10) == 0;
            float inner = major ? 12f : 8f;
            float outer = major ? 42f : 22f;
            Vector2 rungC = c + upAxis * dy;
            Color lc = LineColor.WithAlpha(deg > 0 ? 0.85f : 0.65f);
            EmitClippedLine(vh, r, rungC - rightAxis * outer, rungC - rightAxis * inner, major ? 1.6f : 1.1f, lc);
            EmitClippedLine(vh, r, rungC + rightAxis * inner, rungC + rightAxis * outer, major ? 1.6f : 1.1f, lc);
            if (major && deg < 0)
            {
                // Tiny nose-down end ticks
                EmitClippedLine(vh, r, rungC - rightAxis * outer, rungC - rightAxis * outer + upAxis * 5f, 1.4f, lc);
                EmitClippedLine(vh, r, rungC + rightAxis * outer, rungC + rightAxis * outer + upAxis * 5f, 1.4f, lc);
            }
        }

        // Bank scale arc
        float arcR = Mathf.Min(halfW, halfH) * 0.84f;
        for (int i = -4; i <= 4; i++)
        {
            float a = (90f + i * 10f) * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            float len = (i % 3 == 0) ? 10f : 6f;
            AircraftCockpitUiKit.EmitLine(vh, c + d * (arcR - len), c + d * arcR, i == 0 ? 2.2f : 1.4f, LineColor);
        }

        // Moving bank pointer triangle
        float clampedBank = Mathf.Clamp(bank, -45f * Mathf.Deg2Rad, 45f * Mathf.Deg2Rad);
        Vector2 pd = new Vector2(-Mathf.Sin(clampedBank), Mathf.Cos(clampedBank));
        Vector2 pr = new Vector2(pd.y, -pd.x);
        Vector2 tip = c + pd * (arcR - 11f);
        Vector2 baseP = c + pd * (arcR - 22f);
        AircraftCockpitUiKit.EmitLine(vh, tip, baseP - pr * 6f, 2f, AccentColor);
        AircraftCockpitUiKit.EmitLine(vh, tip, baseP + pr * 6f, 2f, AccentColor);
        AircraftCockpitUiKit.EmitLine(vh, baseP - pr * 6f, baseP + pr * 6f, 1.8f, AccentColor);

        // Fixed aircraft boresight/director wings
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x - 46f, c.y), new Vector2(c.x - 16f, c.y), 3f, AccentColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x - 16f, c.y), new Vector2(c.x - 16f, c.y - 8f), 3f, AccentColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x + 16f, c.y), new Vector2(c.x + 46f, c.y), 3f, AccentColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x + 16f, c.y), new Vector2(c.x + 16f, c.y - 8f), 3f, AccentColor);
        AircraftCockpitUiKit.EmitQuad(vh, c.x - 3.5f, c.y - 3.5f, c.x + 3.5f, c.y + 3.5f, AccentColor);
    }

    private static void EmitClippedLine(VertexHelper vh, Rect r, Vector2 a, Vector2 b, float thick, Color col)
    {
        // Cohen-Sutherland-free fast clip by sampling parametric intersection against box bounds.
        float t0 = 0f, t1 = 1f;
        Vector2 d = b - a;
        if (!ClipAxis(a.x, d.x, r.xMin, r.xMax, ref t0, ref t1)) return;
        if (!ClipAxis(a.y, d.y, r.yMin, r.yMax, ref t0, ref t1)) return;
        AircraftCockpitUiKit.EmitLine(vh, a + d * t0, a + d * t1, thick, col);
    }

    private static bool ClipAxis(float p, float d, float min, float max, ref float t0, ref float t1)
    {
        if (Mathf.Abs(d) < 1e-5f) return p >= min && p <= max;
        float inv = 1f / d;
        float a = (min - p) * inv;
        float b = (max - p) * inv;
        if (a > b) { float tmp = a; a = b; b = tmp; }
        if (a > t0) t0 = a;
        if (b < t1) t1 = b;
        return t0 <= t1;
    }
}

/// <summary>Zero-alloc scrolling airspeed or altitude tick tape.</summary>
internal sealed class GrozaTapeGraphic : MaskableGraphic
{
    public bool TicksOnRight;
    public float StepValue = 20f;
    public float PixelsPerStep = 28f;
    public bool ClampZero;
    public Color TrackColor;
    public Color TickColor;
    public Color BoxColor;
    public Color AccentColor;

    private SpringDamper valueSpring;
    private float lastVal = float.NaN;

    public static GrozaTapeGraphic Create(RectTransform parent, string name, in CockpitThemePalette palette, bool ticksOnRight)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(GrozaTapeGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<GrozaTapeGraphic>();
        g.TicksOnRight = ticksOnRight;
        g.TrackColor = palette.Surface.WithAlpha(0.88f);
        g.TickColor = palette.Dim;
        g.BoxColor = palette.Ground;
        g.AccentColor = palette.Accent;
        g.raycastTarget = false;
        return g;
    }

    public void Step(float target, float dt)
    {
        if (float.IsNaN(lastVal) || AvMotion.ReducedMotion)
        {
            valueSpring.Snap(target);
            lastVal = target;
            SetVerticesDirty();
            return;
        }
        float v = valueSpring.Step(target, dt, 14f, 0.90f);
        if (Mathf.Abs(v - lastVal) > 0.15f)
        {
            lastVal = v;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 4f || r.height <= 8f) return;

        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, TrackColor);

        float val = valueSpring.Value;
        float midY = r.center.y;
        float step = Mathf.Max(1f, StepValue);
        float pps = Mathf.Max(12f, PixelsPerStep);
        float nearby = Mathf.Floor(val / step) * step;

        for (int i = -6; i <= 7; i++)
        {
            float mark = nearby + i * step;
            if (!ClampZero || mark >= 0f)
            {
                float y = midY + (mark - val) / step * pps;
                if (y >= r.yMin + 6f && y <= r.yMax - 6f)
                {
                    float tx0 = TicksOnRight ? r.xMax - 12f : r.xMin;
                    float tx1 = TicksOnRight ? r.xMax : r.xMin + 12f;
                    AircraftCockpitUiKit.EmitQuad(vh, tx0, y - 1f, tx1, y + 1f, TickColor);
                }
            }
            float half = mark + step * 0.5f;
            if (!ClampZero || half >= 0f)
            {
                float hy = midY + (half - val) / step * pps;
                if (hy >= r.yMin + 6f && hy <= r.yMax - 6f)
                {
                    float hx0 = TicksOnRight ? r.xMax - 7f : r.xMin;
                    float hx1 = TicksOnRight ? r.xMax : r.xMin + 7f;
                    AircraftCockpitUiKit.EmitQuad(vh, hx0, hy - 0.7f, hx1, hy + 0.7f, TickColor.WithAlpha(0.55f));
                }
            }
        }

        // Current readout frame box
        float boxHalf = 18f;
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, midY - boxHalf, r.xMax, midY + boxHalf, BoxColor);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, midY + boxHalf - 1.5f, r.xMax, midY + boxHalf, AccentColor);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, midY - boxHalf, r.xMax, midY - boxHalf + 1.5f, AccentColor);
    }
}

/// <summary>Zero-alloc 60-second vertical speed trend line graphic.</summary>
internal sealed class GrozaTraceGraphic : MaskableGraphic
{
    public const int Capacity = 61;
    public Color TrackColor;
    public Color GridColor;
    public Color LineColor;
    public Color HeadColor;

    private readonly float[] samples = new float[Capacity];
    private int head;
    private int count;
    private float nextSampleTime;

    public static GrozaTraceGraphic Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(GrozaTraceGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<GrozaTraceGraphic>();
        g.TrackColor = palette.Surface.WithAlpha(0.85f);
        g.GridColor = palette.Hairline.WithAlpha(0.65f);
        g.LineColor = palette.Ready;
        g.HeadColor = palette.Accent;
        g.raycastTarget = false;
        return g;
    }

    public void Sample(float verticalSpeedMs, float now)
    {
        if (count != 0 && now - nextSampleTime >= 2f) count = 0;
        if (count == 0 || now >= nextSampleTime)
        {
            nextSampleTime = (count == 0 ? now : nextSampleTime) + 1f;
            samples[head] = verticalSpeedMs;
            head = (head + 1) % Capacity;
            if (count < Capacity) count++;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 8f || r.height <= 8f) return;
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, TrackColor);

        for (int i = 1; i < 4; i++)
        {
            float gx = r.xMin + r.width * (i / 4f);
            AircraftCockpitUiKit.EmitLine(vh, new Vector2(gx, r.yMin), new Vector2(gx, r.yMax), 1f, GridColor);
        }
        float midY = r.center.y;
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(r.xMin, midY), new Vector2(r.xMax, midY), 1.4f, GridColor.WithAlpha(0.95f));

        if (count == 0) return;
        float range = 10f;
        for (int i = 0; i < count; i++)
        {
            float a = Mathf.Abs(samples[(head + Capacity - i - 1) % Capacity]);
            float ceil = Mathf.Ceil(a * 0.1f) * 10f;
            if (ceil > range) range = ceil;
        }
        float halfH = r.height * 0.44f;
        Vector2 prev = Vector2.zero;
        for (int i = 0; i < count; i++)
        {
            float v = samples[(head + Capacity - i - 1) % Capacity];
            float x = r.xMax - 8f - (r.width - 16f) * (i / (float)(Capacity - 1));
            float y = midY + Mathf.Clamp(v / range, -1f, 1f) * halfH;
            Vector2 p = new Vector2(x, y);
            if (i == 0)
                AircraftCockpitUiKit.EmitQuad(vh, p.x - 4f, p.y - 4f, p.x + 4f, p.y + 4f, HeadColor);
            else
                AircraftCockpitUiKit.EmitLine(vh, prev, p, 2.2f, LineColor);
            prev = p;
        }
    }
}

/// <summary>Zero-alloc animated stick/rudder control position indicator.</summary>
internal sealed class GrozaControlsGraphic : MaskableGraphic
{
    public Color TrackColor;
    public Color GridColor;
    public Color MarkerColor;

    private SpringDamper rollSpring;
    private SpringDamper pitchSpring;
    private SpringDamper yawSpring;
    private float lastR, lastP, lastY;

    public static GrozaControlsGraphic Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(GrozaControlsGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<GrozaControlsGraphic>();
        g.TrackColor = palette.Surface.WithAlpha(0.88f);
        g.GridColor = palette.Hairline;
        g.MarkerColor = palette.Accent;
        g.raycastTarget = false;
        return g;
    }

    public void Step(float roll, float pitch, float yaw, float dt)
    {
        roll = Mathf.Clamp(roll, -1f, 1f);
        pitch = Mathf.Clamp(pitch, -1f, 1f);
        yaw = Mathf.Clamp(yaw, -1f, 1f);
        if (AvMotion.ReducedMotion)
        {
            rollSpring.Snap(roll); pitchSpring.Snap(pitch); yawSpring.Snap(yaw);
            SetVerticesDirty();
            return;
        }
        float r = rollSpring.Step(roll, dt, 18f, 0.85f);
        float p = pitchSpring.Step(pitch, dt, 18f, 0.85f);
        float y = yawSpring.Step(yaw, dt, 18f, 0.85f);
        if (Mathf.Abs(r - lastR) > 0.004f || Mathf.Abs(p - lastP) > 0.004f || Mathf.Abs(y - lastY) > 0.004f)
        {
            lastR = r; lastP = p; lastY = y;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 12f || r.height <= 16f) return;

        float yawBarH = 26f;
        Rect box = new Rect(r.xMin, r.yMin + yawBarH + 12f, r.width, r.height - yawBarH - 12f);
        AircraftCockpitUiKit.EmitQuad(vh, box.xMin, box.yMin, box.xMax, box.yMax, TrackColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(box.center.x, box.yMin), new Vector2(box.center.x, box.yMax), 1.4f, GridColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(box.xMin, box.center.y), new Vector2(box.xMax, box.center.y), 1.4f, GridColor);

        float mx = box.center.x + rollSpring.Value * (box.width * 0.44f);
        float my = box.center.y - pitchSpring.Value * (box.height * 0.44f);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(mx - 12f, my), new Vector2(mx + 12f, my), 2.2f, MarkerColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(mx, my - 12f), new Vector2(mx, my + 12f), 2.2f, MarkerColor);
        AircraftCockpitUiKit.EmitQuad(vh, mx - 5f, my - 5f, mx + 5f, my + 5f, MarkerColor);

        // Rudder bar
        float yy = r.yMin + yawBarH * 0.5f;
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, yy - 3f, r.xMax, yy + 3f, TrackColor);
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(r.center.x, yy - 10f), new Vector2(r.center.x, yy + 10f), 1.6f, GridColor);
        float yx = r.center.x + yawSpring.Value * (r.width * 0.45f);
        AircraftCockpitUiKit.EmitQuad(vh, yx - 6f, yy - 10f, yx + 6f, yy + 10f, MarkerColor);
    }
}

internal sealed partial class MegaplanePrimaryFlightDisplay
{
    internal const int LampWidth = 72, LampHeight = 32;
    internal const int LampAtlasWidth = 8 * LampWidth;
    internal const int LampAtlasHeight = 2 * LampHeight;

    private static readonly Dictionary<char, uint> Glyph = new Dictionary<char, uint>
    {
        ['0']=0x699996, ['1']=0x262227, ['2']=0x69124F, ['3']=0xE1611E, ['4']=0xAAAE22,
        ['5']=0xF8E11E, ['6']=0x68E996, ['7']=0xF12244, ['8']=0x696996, ['9']=0x699716,
        ['A']=0x69F999, ['B']=0xE9E99E, ['C']=0x788887, ['D']=0xE9999E, ['E']=0xF8E88F,
        ['F']=0xF8E888, ['G']=0x698B96, ['H']=0x99F999, ['I']=0x722227, ['K']=0x9ACCA9,
        ['L']=0x88888F, ['M']=0x9FF999, ['N']=0x9DDBB9, ['O']=0x699996, ['P']=0xE99E88,
        ['R']=0xE99EA9, ['S']=0x78861E, ['T']=0xF66666, ['U']=0x999996, ['V']=0x999966,
        ['W']=0x999FF9, ['Y']=0x996222, ['/']=0x112488, ['%']=0x910489, ['.']=0x000006,
        ['+']=0x026F60, ['-']=0x000F00, [' ']=0,
    };

    private sealed class LampSurface
    {
        private readonly Color32[] pixels;
        private readonly Texture2D texture;
        private readonly Material glass;
        private readonly int[] lastState = new int[14];
        private readonly Color32 lampOff, lampDimInk, lampDarkInk;
        internal readonly Color32 Good, Warn, Crit, Info;
        private bool dirty;
        private float lastEmission = -1f;

        internal LampSurface(Renderer renderer, in CockpitThemePalette pal)
        {
            Color32 lampBg = pal.Ground;
            lampOff = pal.Inert;
            lampDimInk = pal.Dim;
            lampDarkInk = pal.Ground;
            Good = pal.Ready;
            Warn = pal.Caution;
            Crit = pal.Danger;
            Info = pal.Info;
            pixels = new Color32[LampAtlasWidth * LampAtlasHeight];
            Array.Fill(pixels, lampBg);
            texture = new Texture2D(LampAtlasWidth, LampAtlasHeight, TextureFormat.RGBA32, false)
            {
                name = "Groza flight lamps",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Groza flight lamps glass" };
            glass.SetColor(ShaderIds.BaseColor, Color.black);
            glass.SetFloat(ShaderIds.Smoothness, 0f);
            glass.SetFloat("_SpecularHighlights", 0f);
            glass.SetFloat("_EnvironmentReflections", 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            glass.EnableKeyword("_EMISSION");
            glass.SetTexture(ShaderIds.EmissionMap, texture);
            glass.SetColor(ShaderIds.EmissionColor, Color.black);
            renderer.sharedMaterial = glass;
            for (int i = 0; i < lastState.Length; i++) lastState[i] = -1;
        }

        internal void SetGain(float gain)
        {
            if (Mathf.Abs(gain - lastEmission) < 0.01f) return;
            lastEmission = gain;
            glass.SetColor(ShaderIds.EmissionColor, Color.white * Mathf.Clamp(gain, 0f, 1.35f));
        }

        internal void Lamp(int i, string text, bool lit, Color32 color)
        {
            if (i < 0 || i >= lastState.Length) return;
            int key = (lit ? 1 : 0) | (color.r << 1) | (color.g << 9) | (color.b << 17);
            if (lastState[i] == key) return;
            lastState[i] = key;
            dirty = true;

            int ox = LampWidth * (i % 8);
            int oy = LampHeight * (i / 8);
            Color32 bg = lit ? color : lampOff;
            Rect(ox, oy, LampWidth, LampHeight, bg);
            int scale = text.Length <= 4 ? 3 : 2;
            int tx = ox + (LampWidth - (text.Length * 5 - 1) * scale) / 2;
            int ty = oy + LampHeight / 2 - 3 * scale;
            Color32 ink = lit ? lampDarkInk : lampDimInk;
            for (int k = 0; k < text.Length; k++)
            {
                DrawChar(tx, ty, text[k], ink, scale);
                tx += 5 * scale;
            }
        }

        internal void Flush()
        {
            if (!dirty) return;
            dirty = false;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        internal void Release()
        {
            Destroy(glass);
            Destroy(texture);
        }

        private void Rect(int x, int y, int w, int h, Color32 c)
        {
            int x1 = Math.Min(x + w, LampAtlasWidth);
            int y1 = Math.Min(y + h, LampAtlasHeight);
            for (int j = Math.Max(0, y); j < y1; j++)
            {
                int row = j * LampAtlasWidth;
                for (int i = Math.Max(0, x); i < x1; i++) pixels[row + i] = c;
            }
        }

        private void DrawChar(int x, int y, char c, Color32 ink, int scale)
        {
            if (!Glyph.TryGetValue(c, out uint g)) return;
            for (int r = 0; r < 6; r++)
                for (int col = 0; col < 4; col++)
                    if ((g & (1u << (r * 4 + 3 - col))) != 0)
                        Rect(x + col * scale, y + r * scale, scale, scale, ink);
        }
    }

    private sealed class AuxPageDeck
    {
        public Canvas[] Canvases = new Canvas[6];
        public CanvasGroup[] Groups = new CanvasGroup[6];
        public CockpitShellView[] Shells = new CockpitShellView[6];
        public EmiGlitchOverlay[] Glitches = new EmiGlitchOverlay[6];

        // Page 0: NAV / TRACK
        public AnimatedRadarSweep Radar;
        public TMP_Text NavHdg, NavTrk, NavGs;

        // Page 1: POD PROPULSION
        public AnimatedBarGauge[] PodBars = new AnimatedBarGauge[8];
        public TMP_Text[] PodValues = new TMP_Text[8];
        public AnimatedBarGauge ThrottleBar, AvailBar;

        // Page 2: LIFT / GEAR
        public AnimatedBarGauge LiftBar, NoseBar, DoorBar, LegBar;
        public TMP_Text GearLabel;

        // Page 3: CLIMB / 60S
        public GrozaTraceGraphic ClimbTrace;
        public TMP_Text ClimbVs, ClimbSpd;

        // Page 4: FLIGHT CONTROLS
        public GrozaControlsGraphic ControlsGraphic;
        public AnimatedBarGauge BrakeBar;

        // Page 5: APPROACH / BAY / GUN
        public TMP_Text AppAgl, AppVs, AppPath, AppGear, AppBay, AppGun;
        public AnimatedBarGauge GunBar;

        // Cached 4 Hz readout keys (avoid re-allocating unchanged strings)
        public int LastHdg = int.MinValue, LastTrk = int.MinValue, LastGs = int.MinValue;
        public int LastClimbTenth = int.MinValue, LastSpd = int.MinValue, LastAgl = int.MinValue;
        public int LastPathTenth = int.MinValue;
        public readonly int[] LastPodPct = { -1, -1, -1, -1, -1, -1, -1, -1 };
        public string LastBayText, LastGunText;
    }

    private AuxPageDeck auxDeck;
    private LampSurface lamps;
    private float nextPages;

    private static AuxPageDeck BuildAuxPages(
        Transform source,
        MegaplaneQuadFrame[] pageFrames,
        int layer,
        in CockpitThemeSpec spec,
        in CockpitThemePalette pal)
    {
        var deck = new AuxPageDeck();
        string[] titles =
        {
            "NAV / TRACK",
            "8-POD PROPULSION",
            "LIFT / GEAR",
            "CLIMB / 60S",
            "FLIGHT CONTROLS",
            "APPROACH / SMS"
        };

        for (int p = 0; p < 6; p++)
        {
            if (pageFrames[p].Width < 0.02f) continue;
            Canvas c = pageFrames[p].CreateWorldCanvas(source, "GrozaAuxPage_" + p, 512f, 512f, layer, 0.0022f, out RectTransform rt);
            var cg = c.gameObject.AddComponent<CanvasGroup>();
            cg.interactable = false;
            cg.blocksRaycasts = false;
            CockpitShellView shell = AircraftCockpitUiKit.BuildScreenShell(rt, "Shell", 512f, 512f, in spec, titles[p], "KY-44", null, 0f);
            deck.Canvases[p] = c;
            deck.Groups[p] = cg;
            deck.Shells[p] = shell;
            RectTransform ct = shell.Content;
            float cw = shell.Layout.Content.W;
            float ch = shell.Layout.Content.H;

            switch (p)
            {
                case 0: // NAV / TRACK
                {
                    float radSize = Mathf.Min(cw - 16f, ch - 76f);
                    deck.Radar = AnimatedRadarSweep.Create(ct, "Radar", in pal, 0.42f);
                    AvLay.Place(deck.Radar.rectTransform, (cw - radSize) * 0.5f, 8f, radSize, radSize);
                    float y = ch - 56f;
                    float colW = cw / 3f;
                    deck.NavHdg = BuildMetricCell(ct, "HDG", 0f, y, colW, in pal);
                    deck.NavTrk = BuildMetricCell(ct, "TRK", colW, y, colW, in pal);
                    deck.NavGs = BuildMetricCell(ct, "GS KM/H", colW * 2f, y, colW, in pal);
                    break;
                }
                case 1: // 8-POD PROPULSION
                {
                    float rowH = 38f;
                    for (int i = 0; i < 8; i++)
                    {
                        bool right = i >= 4;
                        int idx = i % 4;
                        float x = right ? cw * 0.52f : 8f;
                        float bw = cw * 0.44f;
                        float y = 12f + idx * (rowH + 14f);
                        string lbl = (right ? "R" : "L") + (idx + 1) + (idx < 2 ? " HVY" : " AUX");
                        TMP_Text label = AircraftCockpitUiKit.MakeLabel(ct, "PodLbl_" + i, AvTextRole.Micro, lbl, pal.Dim);
                        AvText.Fit(label, false);
                        AvLay.Place(label.rectTransform, x, y, bw * 0.58f, 18f);
                        deck.PodValues[i] = AircraftCockpitUiKit.MakeLabel(ct, "PodVal_" + i, AvTextRole.DataStrong, "100%", pal.Ink, TextAlignmentOptions.MidlineRight);
                        AvText.Fit(deck.PodValues[i], false);
                        AvLay.Place(deck.PodValues[i].rectTransform, x + bw * 0.55f, y, bw * 0.45f, 18f);
                        AnimatedBarGauge bar = AnimatedBarGauge.Create(ct, "PodBar_" + i, in pal, thrustRibbon: true);
                        bar.DangerStart01 = 0.96f;
                        bar.WarningStart01 = 0.84f;
                        AvLay.Place(bar.rectTransform, x, y + 21f, bw, idx < 2 ? 14f : 10f);
                        deck.PodBars[i] = bar;
                    }
                    float by = ch - 110f;
                    deck.ThrottleBar = BuildLabeledBar(ct, "THROTTLE", 8f, by, cw - 16f, in pal, true);
                    deck.AvailBar = BuildLabeledBar(ct, "AVAILABLE THRUST", 8f, by + 54f, cw - 16f, in pal, false);
                    deck.AvailBar.FillColor = pal.Ready;
                    break;
                }
                case 2: // LIFT / GEAR
                {
                    deck.LiftBar = BuildLabeledBar(ct, "LIFT BANKS", 10f, 20f, cw - 20f, in pal, true);
                    deck.NoseBar = BuildLabeledBar(ct, "NOSE ASSIST FANS", 10f, 92f, cw - 20f, in pal, true);
                    deck.DoorBar = BuildLabeledBar(ct, "GEAR DOORS", 10f, 164f, cw - 20f, in pal, false);
                    deck.LegBar = BuildLabeledBar(ct, "GEAR LEGS", 10f, 236f, cw - 20f, in pal, false);
                    TMP_Text gl = AircraftCockpitUiKit.MakeLabel(ct, "GearTag", AvTextRole.Label, "GEAR STATUS", pal.Dim);
                    AvLay.Place(gl.rectTransform, 14f, ch - 64f, 180f, 32f);
                    deck.GearLabel = AircraftCockpitUiKit.MakeLabel(ct, "GearState", AvTextRole.Display, "UP", pal.Ready, TextAlignmentOptions.MidlineRight);
                    AvText.Fit(deck.GearLabel, false);
                    AvLay.Place(deck.GearLabel.rectTransform, cw - 220f, ch - 70f, 206f, 40f);
                    break;
                }
                case 3: // CLIMB / 60S
                {
                    deck.ClimbTrace = GrozaTraceGraphic.Create(ct, "ClimbTrace", in pal);
                    AvLay.Place(deck.ClimbTrace.rectTransform, 10f, 12f, cw - 20f, ch - 110f);
                    deck.ClimbVs = BuildMetricCell(ct, "VS M/S", 8f, ch - 78f, cw * 0.48f, in pal);
                    deck.ClimbSpd = BuildMetricCell(ct, "SPD KM/H", cw * 0.50f, ch - 78f, cw * 0.48f, in pal);
                    break;
                }
                case 4: // FLIGHT CONTROLS
                {
                    deck.ControlsGraphic = GrozaControlsGraphic.Create(ct, "Controls", in pal);
                    AvLay.Place(deck.ControlsGraphic.rectTransform, 14f, 12f, cw - 28f, ch - 96f);
                    deck.BrakeBar = BuildLabeledBar(ct, "WHEEL BRAKE", 14f, ch - 68f, cw - 28f, in pal, true);
                    break;
                }
                case 5: // APPROACH / SMS
                {
                    float rowH = 50f;
                    deck.AppAgl = BuildMetricCell(ct, "AGL M", 8f, 12f, cw * 0.48f, in pal);
                    deck.AppVs = BuildMetricCell(ct, "VS M/S", cw * 0.50f, 12f, cw * 0.48f, in pal);
                    deck.AppPath = BuildMetricCell(ct, "PATH DEG", 8f, 12f + rowH + 14f, cw * 0.48f, in pal);
                    deck.AppGear = BuildMetricCell(ct, "GEAR", cw * 0.50f, 12f + rowH + 14f, cw * 0.48f, in pal);
                    deck.AppBay = BuildMetricCell(ct, "FIGHTER BAY", 8f, 12f + (rowH + 14f) * 2f, cw - 16f, in pal);
                    deck.AppGun = BuildMetricCell(ct, "BELLY WEAPON", 8f, 12f + (rowH + 14f) * 3f, cw - 16f, in pal);
                    deck.GunBar = AnimatedBarGauge.Create(ct, "GunBar", in pal, thrustRibbon: true);
                    AvLay.Place(deck.GunBar.rectTransform, 14f, ch - 44f, cw - 28f, 16f);
                    break;
                }
            }

            deck.Glitches[p] = EmiGlitchOverlay.Create(rt, "Glitch", in pal);
        }
        return deck;
    }

    private static TMP_Text BuildMetricCell(RectTransform parent, string title, float x, float y, float w, in CockpitThemePalette pal)
    {
        TMP_Text t = AircraftCockpitUiKit.MakeLabel(parent, title + "_Lbl", AvTextRole.Micro, title, pal.Dim, TextAlignmentOptions.Center);
        AvText.Fit(t, false);
        AvLay.Place(t.rectTransform, x, y, w, 18f);
        TMP_Text v = AircraftCockpitUiKit.MakeLabel(parent, title + "_Val", AvTextRole.Title, "---", pal.Ink, TextAlignmentOptions.Center);
        AvText.Fit(v, false);
        AvLay.Place(v.rectTransform, x, y + 18f, w, 28f);
        return v;
    }

    private static AnimatedBarGauge BuildLabeledBar(RectTransform parent, string label, float x, float y, float w, in CockpitThemePalette pal, bool ribbon)
    {
        TMP_Text t = AircraftCockpitUiKit.MakeLabel(parent, label + "_Lbl", AvTextRole.Micro, label, pal.Dim);
        AvText.Fit(t, false);
        AvLay.Place(t.rectTransform, x, y, w, 18f);
        AnimatedBarGauge bar = AnimatedBarGauge.Create(parent, label + "_Bar", in pal, thrustRibbon: ribbon);
        AvLay.Place(bar.rectTransform, x, y + 22f, w, 20f);
        return bar;
    }

    private string GearState() => aircraft.NetworkgearDeployed
        ? (gear != null && gear.Leg >= .999f ? "DOWN" : "TRANSIT")
        : (gear == null || (gear.Door <= .001f && gear.Leg <= .001f) ? "UP" : "TRANSIT");

    private void UpdateAuxPages(float dt, Vector3 velocity, int heading, int speed, int climb, int agl, bool inCockpit)
    {
        if (auxDeck == null) return;
        BootFrameState boot = bootHost != null ? bootHost.State : default;
        bool hasBoot = bootHost != null;
        float alpha = hasBoot ? (boot.IsDark ? 0f : (boot.Phase == BootPhase.Operational ? 1f : boot.IrisReveal01)) : 1f;

        for (int p = 0; p < 6; p++)
        {
            Canvas c = auxDeck.Canvases[p];
            if (c == null) continue;
            bool show = inCockpit && alpha > 0.01f;
            if (c.enabled != show) c.enabled = show;
            if (!show) continue;
            CanvasGroup cg = auxDeck.Groups[p];
            if (Mathf.Abs(cg.alpha - alpha) > 0.01f) cg.alpha = alpha;
            auxDeck.Shells[p].StepAmbient(dt);
            auxDeck.Glitches[p].Step(dt);
        }

        if (!inCockpit || alpha <= 0.01f) return;

        // Smooth animated widgets every visible cockpit frame (zero-alloc)
        if (auxDeck.Radar != null) auxDeck.Radar.Step(dt);
        ControlInputs input = aircraft.GetInputs();
        float throttle = input != null ? Mathf.Clamp01(input.throttle) : 0f;
        if (auxDeck.ThrottleBar != null) auxDeck.ThrottleBar.Step(throttle, dt);
        if (auxDeck.AvailBar != null && flight != null) auxDeck.AvailBar.Step(flight.Thrust, dt);
        if (auxDeck.LiftBar != null && flight != null) auxDeck.LiftBar.Step(flight.Lift, dt);
        if (auxDeck.NoseBar != null && flight != null) auxDeck.NoseBar.Step(flight.NoseAssist, dt);
        if (auxDeck.DoorBar != null && gear != null) auxDeck.DoorBar.Step(gear.Door, dt);
        if (auxDeck.LegBar != null && gear != null) auxDeck.LegBar.Step(gear.Leg, dt);
        if (auxDeck.BrakeBar != null && input != null) auxDeck.BrakeBar.Step(input.brake, dt);
        if (auxDeck.ControlsGraphic != null && input != null) auxDeck.ControlsGraphic.Step(input.roll, input.pitch, input.yaw, dt);

        if (auxDeck.PodBars[0] != null && pods != null)
        {
            for (int i = 0; i < 8 && i < pods.Length; i++)
            {
                float h = MegaplaneFlight.PodHealth(pods[i]);
                if (auxDeck.PodBars[i] != null) auxDeck.PodBars[i].Step(h * throttle, dt);
            }
        }
        if (auxDeck.GunBar != null && bellyGun != null)
            auxDeck.GunBar.Step(bellyGun.enabled ? bellyGun.Charge : 0f, dt);

        // Throttled text & radar blip refresh (4 Hz)
        if (Time.unscaledTime < nextPages) return;
        nextPages = Time.unscaledTime + 0.25f;

        float groundSpeed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
        int track = groundSpeed < 0.5f ? -1 : Mathf.RoundToInt(Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg + 360f) % 360;
        int gsKmh = Mathf.RoundToInt(groundSpeed * 3.6f);
        if (heading != auxDeck.LastHdg)
        {
            auxDeck.LastHdg = heading;
            AvText.Set(auxDeck.NavHdg, heading.ToString("000", CultureInfo.InvariantCulture));
        }
        if (track != auxDeck.LastTrk)
        {
            auxDeck.LastTrk = track;
            AvText.Set(auxDeck.NavTrk, track < 0 ? "---" : track.ToString("000", CultureInfo.InvariantCulture));
        }
        if (gsKmh != auxDeck.LastGs)
        {
            auxDeck.LastGs = gsKmh;
            AvText.Set(auxDeck.NavGs, gsKmh.ToString(CultureInfo.InvariantCulture));
        }

        UpdateRadarBlips(auxDeck.Radar, aircraft, 9000f);

        bool damaged = false;
        for (int i = 0; i < 8 && pods != null && i < pods.Length; i++)
        {
            float hp = MegaplaneFlight.PodHealth(pods[i]);
            int pct = Mathf.RoundToInt(hp * 100f);
            if (pct < 100) damaged = true;
            if (auxDeck.PodValues[i] != null)
            {
                if (pct != auxDeck.LastPodPct[i])
                {
                    auxDeck.LastPodPct[i] = pct;
                    AvText.Set(auxDeck.PodValues[i], pct.ToString(CultureInfo.InvariantCulture) + "%");
                }
                auxDeck.PodValues[i].color = hp <= 0f ? palette.Danger : (hp < 0.99f ? palette.Caution : palette.Ready);
            }
        }

        string gearState = GearState();
        bool gearTransit = gearState == "TRANSIT";
        if (auxDeck.GearLabel != null)
        {
            AvText.Set(auxDeck.GearLabel, gearState);
            auxDeck.GearLabel.color = gearTransit ? palette.Caution : palette.Ready;
        }
        if (auxDeck.ClimbTrace != null) auxDeck.ClimbTrace.Sample(climb * 0.1f, Time.time);
        if (climb != auxDeck.LastClimbTenth)
        {
            auxDeck.LastClimbTenth = climb;
            string climbText = (climb * 0.1f).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
            AvText.Set(auxDeck.ClimbVs, climbText);
            AvText.Set(auxDeck.AppVs, climbText);
        }
        if (speed != auxDeck.LastSpd)
        {
            auxDeck.LastSpd = speed;
            AvText.Set(auxDeck.ClimbSpd, speed.ToString(CultureInfo.InvariantCulture));
        }
        if (agl != auxDeck.LastAgl)
        {
            auxDeck.LastAgl = agl;
            AvText.Set(auxDeck.AppAgl, agl.ToString(CultureInfo.InvariantCulture));
        }
        int pathTenth = groundSpeed > 1f
            ? Mathf.RoundToInt(Mathf.Atan2(velocity.y, groundSpeed) * Mathf.Rad2Deg * 10f)
            : int.MinValue + 1;
        if (pathTenth != auxDeck.LastPathTenth)
        {
            auxDeck.LastPathTenth = pathTenth;
            AvText.Set(auxDeck.AppPath, pathTenth == int.MinValue + 1
                ? "---"
                : (pathTenth * 0.1f).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
        }
        AvText.Set(auxDeck.AppGear, gearState);
        if (auxDeck.AppBay != null)
        {
            string bayText = MegaplaneBayControls.TryBay(aircraft, out MegaplaneBay bay, out MegaplaneBayOperations ops)
                ? "F:" + MegaplaneBayControls.Label(ops.Phase(bay, 0)) + " A:" + MegaplaneBayControls.Label(ops.Phase(bay, 1))
                : "N/A";
            if (!string.Equals(bayText, auxDeck.LastBayText, StringComparison.Ordinal))
            {
                auxDeck.LastBayText = bayText;
                AvText.Set(auxDeck.AppBay, bayText);
            }
        }
        if (auxDeck.AppGun != null)
        {
            string gunText = bellyGun != null && bellyGun.enabled
                ? bellyGun.Label + " " + bellyGun.Status
                : "STOWED";
            if (!string.Equals(gunText, auxDeck.LastGunText, StringComparison.Ordinal))
            {
                auxDeck.LastGunText = gunText;
                AvText.Set(auxDeck.AppGun, gunText);
            }
        }

        // Physical engraved DeckLegend_Emit lamps
        if (lamps != null)
        {
            bool limited = reactor != null && reactor.AvailablePower < .99f;
            bool lowPower = flight != null && flight.Thrust < .5f;
            float gain = hasBoot ? (boot.IsDark ? 0f : boot.EmissionGain * boot.ScreenFlicker) : 1f;
            lamps.SetGain(gain);
            lamps.Lamp(0, "WARN", lowPower, lamps.Crit);
            lamps.Lamp(1, "CAUT", !lowPower && (limited || damaged), lamps.Warn);
            lamps.Lamp(2, "PWR", !limited, lamps.Good);
            lamps.Lamp(3, "LIFT", flight != null && flight.Lift > .05f, lamps.Good);
            lamps.Lamp(4, "NOSE", flight != null && flight.NoseAssist > .05f, lamps.Good);
            lamps.Lamp(5, "PODS", damaged, lamps.Warn);
            lamps.Lamp(6, "DERATE", limited, lamps.Warn);
            lamps.Lamp(7, "BRAKE", input != null && input.brake > .05f, lamps.Info);
            lamps.Lamp(8, "GEAR", gearState == "DOWN", lamps.Good);
            lamps.Lamp(9, "TRANS", gearTransit, lamps.Warn);
            lamps.Lamp(10, "DOOR", gear != null && gear.Door > .01f, lamps.Info);
            lamps.Lamp(11, "RAMP", ramp != null && ramp.Open > .01f, lamps.Warn);
            lamps.Lamp(12, "CLIMB", climb >= 10, lamps.Info);
            lamps.Lamp(13, "DESC", climb <= -10, lamps.Info);
            lamps.Flush();
        }
    }

    internal static void UpdateRadarBlips(AnimatedRadarSweep radar, Aircraft self, float rangeMeters)
    {
        if (radar == null || self == null) return;
        radar.ClearAllBlips();
        FactionHQ hq = self.NetworkHQ;
        Vector3 at = self.transform.position;
        float heading = self.transform.eulerAngles.y;
        List<Missile> missiles = ThreatScan.ActiveMissiles();
        int idx = 0;
        for (int i = 0; i < missiles.Count && idx < AnimatedRadarSweep.MaxBlips; i++)
        {
            Missile m = missiles[i];
            if (m == null || m.disabled) continue;
            Vector3 d = m.transform.position - at;
            float dist = Mathf.Sqrt(d.x * d.x + d.z * d.z);
            if (dist > rangeMeters) continue;
            bool hostile = hq == null || (m.NetworkHQ != null && m.NetworkHQ != hq);
            float brgDeg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - heading;
            float brg01 = AircraftUiEase.Wrap01(brgDeg / 360f);
            float rng01 = Mathf.Clamp01(dist / rangeMeters);
            AlertSeverity sev = hostile ? (dist < rangeMeters * 0.4f ? AlertSeverity.Danger : AlertSeverity.Caution) : AlertSeverity.Nominal;
            radar.SetBlip(idx++, brg01, rng01, sev, hostile && dist < rangeMeters * 0.55f);
        }
    }
}
