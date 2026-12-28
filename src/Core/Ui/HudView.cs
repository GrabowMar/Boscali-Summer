using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Snapshot of a camera for one frame, used by the HUD and the ARES editor's marks to project world points to canvas
/// positions and clip world lines to the screen edge.
/// </summary>
public readonly struct HudView
{
    public const float Near = 0.5f;

    internal static RectTransform LayerMotionParent;

    public readonly Camera Cam;
    public readonly Matrix4x4 Vp;
    public readonly Rect PixelRect;
    public readonly Vector2 CanvasSize;
    public readonly float Scale;
    public readonly Vector3 Eye;
    public readonly int Frame;
    public readonly bool Valid;

    public HudView(Camera cam, Vector2 canvasSize, float scale)
    {
        Cam = cam;
        Vp = cam.projectionMatrix * cam.worldToCameraMatrix;
        PixelRect = cam.pixelRect;
        CanvasSize = canvasSize;
        Scale = scale;
        Eye = cam.transform.position;
        Frame = Time.frameCount;
        Valid = scale > 1e-4f && canvasSize.x > 1f && canvasSize.y > 1f && PixelRect.width > 1f && PixelRect.height > 1f;
    }

    public bool Project(Vector3 worldLocal, out Vector2 canvasLocal)
    {
        Vector4 c = Vp * new Vector4(worldLocal.x, worldLocal.y, worldLocal.z, 1f);
        if (!Valid || c.w < Near) { canvasLocal = default; return false; }
        canvasLocal = FromClip(c.x / c.w, c.y / c.w);
        return true;
    }

    public Vector2 FromScreen(Vector2 px) => new Vector2(px.x / Scale - CanvasSize.x * 0.5f, px.y / Scale - CanvasSize.y * 0.5f);

    private Vector2 FromClip(float nx, float ny) =>
        new Vector2((nx * 0.5f + 0.5f) * CanvasSize.x - CanvasSize.x * 0.5f, (ny * 0.5f + 0.5f) * CanvasSize.y - CanvasSize.y * 0.5f);

    public bool Clip(Vector3 a, Vector3 b, out Vector2 ca, out Vector2 cb)
    {
        ca = cb = default;
        if (!Valid) return false;
        Vector4 p = Vp * new Vector4(a.x, a.y, a.z, 1f), q = Vp * new Vector4(b.x, b.y, b.z, 1f);
        if (p.w < Near && q.w < Near) return false;
        if (p.w < Near) p = Vector4.Lerp(p, q, (Near - p.w) / (q.w - p.w));
        else if (q.w < Near) q = Vector4.Lerp(q, p, (Near - q.w) / (p.w - q.w));
        Vector2 s = FromClip(p.x / p.w, p.y / p.w), e = FromClip(q.x / q.w, q.y / q.w);
        float lx = CanvasSize.x * 0.5f * 1.05f, ly = CanvasSize.y * 0.5f * 1.05f, dx = e.x - s.x, dy = e.y - s.y, t0 = 0f, t1 = 1f;
        if (!Edge(-dx, s.x + lx, ref t0, ref t1) || !Edge(dx, lx - s.x, ref t0, ref t1) || !Edge(-dy, s.y + ly, ref t0, ref t1) || !Edge(dy, ly - s.y, ref t0, ref t1))
            return false;
        ca = new Vector2(s.x + dx * t0, s.y + dy * t0);
        cb = new Vector2(s.x + dx * t1, s.y + dy * t1);
        return true;
    }

    private static bool Edge(float p, float q, ref float t0, ref float t1)
    {
        if (p == 0f) return q >= 0f;
        float r = q / p;
        if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
        else { if (r < t0) return false; if (r < t1) t1 = r; }
        return true;
    }
}
