using System;
using System.Collections.Generic;
using NuclearOption.PhysicalHUD;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

/// <summary>The mod's visor: one canvas fixed to the helmet on the game's 3D HUD glass, with ordered layers every feature draws on.</summary>
internal static class HudLayer
{
    public static bool Enabled = true;

    public static RectTransform Under, Static, Data, Motion, Alerts;

    public static AvHudHost Over;
    public static Canvas HudCanvas;

    public static int LateFrames;

    private static readonly List<Action<HudView>> paint = new List<Action<HudView>>();

    public static event Action<HudView> Paint { add => Add(value); remove => paint.Remove(value); }

    public static HudView View { get; private set; }

    /// <summary>True while the pilot can see the visor.</summary>
    public static bool Up => HudCanvas != null && HudGlass.Up(out _);

    // The game adds the glass to the scene as light, so nothing dark drawn on it can be seen. What must be dark, the plates and the
    // soft edges of words, stands on a second canvas that the game's own camera draws before the glass is added.
    private static Canvas shade;
    private static RectTransform shadeStill, shadeSwaying;

    private static bool hooked, running;
    private static int lastPassFrame = -1, errors;

    internal static void ResetScene()
    {
        if (HudCanvas != null) UnityEngine.Object.Destroy(HudCanvas.gameObject);
        if (shade != null) UnityEngine.Object.Destroy(shade.gameObject);
        shade = null;
        shadeStill = shadeSwaying = null;
        Under = Static = Data = Motion = Alerts = null;
        HudView.LayerMotionParent = null;
        Over = null;
        HudCanvas = null;
        View = default;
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
        paint.Clear();
        errors = 0;
        running = false;
    }

    private static void Add(Action<HudView> handler)
    {
        if (handler != null && !paint.Contains(handler)) paint.Add(handler);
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
        if (HudCanvas != null && Under != null && Static != null) return true;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass == null || glass.HMDCenter == null) return false;
        if (HudCanvas != null) UnityEngine.Object.Destroy(HudCanvas.gameObject);
        if (shade != null) UnityEngine.Object.Destroy(shade.gameObject);
        var go = new GameObject("BoscaliVisorShade", typeof(RectTransform), typeof(Canvas), typeof(VisorShade));
        shade = go.GetComponent<Canvas>();
        shade.renderMode = RenderMode.ScreenSpaceCamera;
        shade.enabled = false;
        shade.sortingOrder = short.MaxValue;
        shadeSwaying = Holder("Swaying");
        shadeStill = Holder("Still");

        HudCanvas = HudGlass.Create(glass, glass.HMDCenter, "BoscaliVisor", HudGlass.View);
        var root = (RectTransform)HudCanvas.transform;
        Under = AvHudHost.Nested(root, "BoscaliHudUnder").Static;
        Over = AvHudHost.Nested(root, "BoscaliHudOver");
        Static = Over.Static;
        Data = Over.Data;
        Motion = Over.Motion;
        Alerts = Over.Alerts;
        HudView.LayerMotionParent = Motion;
        return true;
    }

    private const float PlaneDistance = 100f;
    private static Material overAll;

    /// <summary>The plain UI look without a depth test: the dark side stands far out and must still lie over the cockpit.</summary>
    public static Material OverAll
    {
        get
        {
            if (overAll != null) return overAll;
            overAll = new Material(Graphic.defaultGraphicMaterial) { name = "Boscali visor shade", hideFlags = HideFlags.HideAndDontSave };
            overAll.SetInt(ShaderIds.GuiZTest, (int)UnityEngine.Rendering.CompareFunction.Always);
            return overAll;
        }
    }

    private static RectTransform Holder(string name)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(shade.transform, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    /// <summary>Where the dark parts of something drawn on this layer belong, or null for a parent outside the visor.</summary>
    public static RectTransform ShadeOf(RectTransform parent)
    {
        if (shade == null || HudCanvas == null || !parent.IsChildOf(HudCanvas.transform)) return null;
        return parent == Static || parent == Data ? shadeSwaying : shadeStill;
    }

    internal static void FollowCamera()
    {
        if (shade == null) return;
        CameraStateManager state = Up ? SceneSingleton<CameraStateManager>.i : null;
        Camera cam = state == null ? null : state.cockpitCamRender != null && state.cockpitCamRender.enabled ? state.cockpitCamRender : state.mainCamera;
        shade.enabled = cam != null;
        if (cam == null) return;
        if (shade.worldCamera != cam)
        {
            shade.worldCamera = cam;
            int layer = 5;
            if ((cam.cullingMask & 1 << layer) == 0) for (layer = 0; layer < 31 && (cam.cullingMask & 1 << layer) == 0;) layer++;
            // What was drawn before the camera was known moves along, or it stays unseen.
            if (shade.gameObject.layer != layer) foreach (Transform part in shade.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = layer;
        }
        // Close to the eye a pixel is smaller than a world position's rounding step, and plates lose their shape far from the map's origin.
        shade.planeDistance = Mathf.Min(PlaneDistance, cam.farClipPlane * 0.5f);
        shade.scaleFactor = Screen.height / HudGlass.Height;
        // The glass does not stand still before the eye, so the dark side goes where the glass really is.
        Camera eye = SceneSingleton<PhysicalHUDRoot>.i.HUDOverlayCamera;
        Lay(shadeStill, eye, HudCanvas.transform);
        if (Data != null) Lay(shadeSwaying, eye, Data);
    }

    private static void Lay(RectTransform dark, Camera eye, Transform lit)
    {
        const float arm = 500f;
        Vector2 At(float x)
        {
            Vector3 p = eye.WorldToViewportPoint(lit.TransformPoint(x, 0f, 0f));
            return new Vector2((p.x - 0.5f) * HudGlass.View.x, (p.y - 0.5f) * HudGlass.Height);
        }
        Vector2 middle = At(0f), along = At(arm) - middle;
        float size = along.magnitude / arm;
        if (!(size > 0.01f && size < 100f)) return;
        dark.anchoredPosition = middle;
        dark.localScale = new Vector3(size, size, 1f);
        dark.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
    }

    private static void OnLate()
    {
        if (running || !Enabled || lastPassFrame == Time.frameCount || !Up) return;
        CameraStateManager state = SceneSingleton<CameraStateManager>.i;
        Camera cam = state != null ? state.mainCamera : null;
        if (cam == null) return;

        var rect = (RectTransform)HudCanvas.transform;
        Vector2 size = HudGlass.View;
        if (rect.sizeDelta != size) rect.sizeDelta = size;
        HudView view = new HudView(cam, size, Screen.height / HudGlass.Height);
        View = view;
        if (!view.Valid) return;

        lastPassFrame = view.Frame;
        LateFrames++;
        running = true;
        try { for (int i = 0; i < paint.Count; i++) Run(paint[i], view); }
        finally { running = false; }
    }

    private static void Run(Action<HudView> handler, HudView view)
    {
        try { handler(view); }
        catch (Exception e)
        {
            if (errors++ < 5) Plugin.Logger?.LogWarning("HUD layer: " + handler.Method.DeclaringType?.Name + "." + handler.Method.Name + " threw: " + e);
        }
    }
}

/// <summary>Moves the visor's dark side after the game (order 3) and the board have moved the glass. Later, inside the canvas pass, panels would lag one by one.</summary>
[DefaultExecutionOrder(100)]
internal sealed class VisorShade : MonoBehaviour
{
    private void LateUpdate() => HudLayer.FollowCamera();
}
