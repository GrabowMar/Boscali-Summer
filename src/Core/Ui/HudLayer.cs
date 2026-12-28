using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Layers under and over the game's combat HUD where our symbols are drawn, repainted once per frame just before rendering
/// so they stay locked to the camera view.
/// </summary>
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

    public static event Action<HudView> Repair { add => Add(repair, value); remove => repair.Remove(value); }
    public static event Action<HudView> Paint { add => Add(paint, value); remove => paint.Remove(value); }

    public static HudView View { get; private set; }

    private static bool hooked, running;
    private static int lastPassFrame = -1, errors;

    internal static void ResetScene()
    {
        Under = Static = Data = Motion = Alerts = null;
        HudView.LayerMotionParent = null;
        Over = null;
        HudCanvas = null;
        View = default;
        RepairOkFrame = -1;
        lastPassFrame = -1;
    }

    public static void Teardown()
    {
        if (hooked)
        {
            Canvas.preWillRenderCanvases -= OnLate;
            hooked = false;
        }
        ResetScene();
        repair.Clear();
        paint.Clear();
        errors = 0;
        running = false;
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
        HudView.LayerMotionParent = Motion;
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
        if (running || !Enabled || lastPassFrame == Time.frameCount) return;
        if (!Ensure() || !HudCanvas.isActiveAndEnabled) return;
        Pass();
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
