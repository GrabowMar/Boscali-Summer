using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

internal static class HudLayer
{
    public static bool Enabled = true;

    public static RectTransform Under, Static, Data, Motion, Alerts;

    public static AvHudHost Over;
    public static Canvas HudCanvas;

    public static int RepairOkFrame = -1;
    public static int LateFrames, ForcedRebuilds;
    public static bool InNativeMarkers;

    private static readonly List<Action<HudView>> repair = new List<Action<HudView>>(), paint = new List<Action<HudView>>();
    private static readonly List<AvVector> dirtyVectors = new List<AvVector>(16);

    public static event Action<HudView> Repair { add => Add(repair, value); remove => repair.Remove(value); }
    public static event Action<HudView> Paint { add => Add(paint, value); remove => paint.Remove(value); }

    public static HudView View { get; private set; }

    private static bool hooked, running, recordDirtyVectors;
    private static int lastPassFrame = -1, errors;

    internal static void TrackDirtyVector(AvVector vector)
    {
        if (vector == null || !recordDirtyVectors) return;
        for (int i = 0; i < dirtyVectors.Count; i++)
            if (ReferenceEquals(dirtyVectors[i], vector)) return;
        dirtyVectors.Add(vector);
    }

    internal static void UntrackDirtyVector(AvVector vector)
    {
        if (vector == null) return;
        for (int i = dirtyVectors.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(dirtyVectors[i], vector))
            {
                dirtyVectors.RemoveAt(i);
                return;
            }
        }
    }

    internal static void FlushDirtyVectors()
    {
        for (int i = 0; i < dirtyVectors.Count; i++)
        {
            AvVector v = dirtyVectors[i];
            if (v != null) v.FlushGeometryIfDirty();
        }
        dirtyVectors.Clear();
    }

    internal static void ResetScene()
    {
        Under = Static = Data = Motion = Alerts = null;
        Over = null;
        HudCanvas = null;
        View = default;
        RepairOkFrame = -1;
        lastPassFrame = -1;
        recordDirtyVectors = false;
        dirtyVectors.Clear();
    }

    public static void Teardown()
    {
        if (hooked)
        {
            Canvas.preWillRenderCanvases -= OnLate;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            hooked = false;
        }
        ResetScene();
        repair.Clear();
        paint.Clear();
        errors = 0;
        running = false;
        recordDirtyVectors = false;
        InNativeMarkers = false;
    }

    private static void Add(List<Action<HudView>> list, Action<HudView> handler)
    {
        if (handler != null && !list.Contains(handler)) list.Add(handler);
        Hook();
    }

    private static void Hook()
    {
        if (hooked) return;
        hooked = true;
        Canvas.preWillRenderCanvases += OnLate;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
    }

    public static bool Ensure()
    {
        Hook();
        if (Under != null && Static != null && HudCanvas != null) return true;
        Canvas canvas = FindHudCanvas();
        if (canvas == null) return false;
        var root = (RectTransform)canvas.transform;
        if (Under != null) UnityEngine.Object.Destroy(Under.gameObject);
        Over?.Destroy();

        var under = new GameObject("BoscaliHudUnder", typeof(RectTransform), typeof(Canvas));
        Under = (RectTransform)under.transform;
        Under.SetParent(root, false);
        Under.anchorMin = Vector2.zero;
        Under.anchorMax = Vector2.one;
        Under.pivot = new Vector2(0.5f, 0.5f);
        Under.offsetMin = Under.offsetMax = Vector2.zero;
        Under.localScale = Vector3.one;
        under.GetComponent<Canvas>().overrideSorting = false;
        Under.SetAsFirstSibling();

        Over = AvHudHost.Nested(root, "BoscaliHudOver");
        Over.Root.transform.SetAsLastSibling();
        Static = Over.Static;
        Data = Over.Data;
        Motion = Over.Motion;
        Alerts = Over.Alerts;
        HudCanvas = canvas;
        return true;
    }

    private static Canvas FindHudCanvas()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || hud.iconLayer == null) return null;
        for (Transform t = hud.iconLayer; t != null; t = t.parent)
            if (t.TryGetComponent(out Canvas c)) return c;
        return null;
    }

    private static void OnLate()
    {
        if (running || !Enabled) return;
        if (!Ensure() || !HudCanvas.isActiveAndEnabled) return;
        Pass();
    }

    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (running || !Enabled || lastPassFrame != Time.frameCount) return;
        HudView v = View;

        if (!v.Valid || camera != v.Cam) return;
        if (camera.projectionMatrix * camera.worldToCameraMatrix == v.Vp && camera.pixelRect == v.PixelRect) return;
        if (CanvasUpdateRegistry.IsRebuildingGraphics() || CanvasUpdateRegistry.IsRebuildingLayout()) return;
        dirtyVectors.Clear();
        bool ok;
        recordDirtyVectors = true;
        try { ok = Pass(); }
        finally { recordDirtyVectors = false; }
        if (!ok) { dirtyVectors.Clear(); return; }
        ForcedRebuilds++;
        running = true;
        try { FlushDirtyVectors(); }
        finally { running = false; }
    }

    private static bool Pass()
    {
        CameraStateManager state = SceneSingleton<CameraStateManager>.i;
        Camera cam = state != null ? state.mainCamera : null;
        if (cam == null) return false;
        var canvasRect = (RectTransform)HudCanvas.transform;
        HudView view = new HudView(cam, canvasRect.rect.size, HudCanvas.scaleFactor);
        View = view;
        if (!view.Valid) return false;

        int frame = view.Frame;
        if (lastPassFrame != frame) LateFrames++;
        lastPassFrame = frame;
        running = true;
        try
        {
            bool ok = repair.Count > 0;
            for (int i = 0; i < repair.Count; i++) ok &= Run(repair[i], view);
            if (ok) RepairOkFrame = frame;
            for (int i = 0; i < paint.Count; i++) Run(paint[i], view);
        }
        finally { running = false; }
        return true;
    }

    private static bool Run(Action<HudView> handler, HudView view)
    {
        try
        {
            handler(view);
            return true;
        }
        catch (Exception e)
        {
            if (errors++ < 5) Plugin.Logger?.LogWarning("HUD layer: " + handler.Method.DeclaringType?.Name + "." + handler.Method.Name + " threw: " + e);
            return false;
        }
    }
}

public readonly struct HudView
{
    public const float Near = 0.5f;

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
        FromScreen(new Vector2(PixelRect.x + (nx * 0.5f + 0.5f) * PixelRect.width, PixelRect.y + (ny * 0.5f + 0.5f) * PixelRect.height));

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
