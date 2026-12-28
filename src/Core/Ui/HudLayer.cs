using System;
using System.Collections.Generic;
using NuclearOption.PhysicalHUD;
using UnityEngine;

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

    private static bool hooked, running;
    private static int lastPassFrame = -1, errors;

    internal static void ResetScene()
    {
        if (HudCanvas != null) UnityEngine.Object.Destroy(HudCanvas.gameObject);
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
