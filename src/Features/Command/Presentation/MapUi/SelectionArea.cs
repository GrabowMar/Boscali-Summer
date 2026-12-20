using System;
using System.Runtime.CompilerServices;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Observe ordinary map presses. A tap or pan never has to wait for the hold delay.
internal static class SelectionArea
{
    private static SelectionGesture gesture;
    private static DynamicMap owner;
    private static Vector2 start;
    private static bool relief, consumed;
    private static int releaseFrame = -1;

    internal static bool Tracking => gesture.Tracking;
    internal static bool Previewing => gesture.Previewing;
    internal static double X => gesture.X;
    internal static double Z => gesture.Z;
    internal static float Radius => gesture.Radius;
    internal static bool BlockClick => consumed || releaseFrame == Time.frameCount;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Sample(out bool pressed, out bool held, out bool released,
        out bool focused, out Vector2 screen)
    {
        pressed = Input.GetMouseButtonDown(0);
        held = Input.GetMouseButton(0);
        released = Input.GetMouseButtonUp(0);
        focused = Application.isFocused;
        screen = Input.mousePosition;
    }

    private static bool Ground(DynamicMap map, Vector2 screen, out GlobalPosition world)
    {
        if (MfdTerrainRelief.IsDrawing) return MfdTerrainRelief.TryMapCursor(map, screen, out world);
        world = default;
        RectTransform sheet = MfdTerrainRelief.MapImageRect(map.mapImage);
        if (sheet == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(sheet, screen,
            MapUiPointer.UiCamera(map.maximizedMapCanvas), out Vector2 at)) return false;
        world = new GlobalPosition(at.x / map.mapDisplayFactor, 0f, at.y / map.mapDisplayFactor);
        return true;
    }

    private static bool Allowed(DynamicMap map, Vector2 screen)
    {
        if (CommandSettings.Current?.ExpandSelection?.Value != true || !MfdPresentation.Expanded ||
            !DynamicMap.mapMaximized || map.mapImage == null || !(map.mapDisplayFactor > 0f) ||
            !map.maximizedMapCanvas.isActiveAndEnabled || !map.mapBackground.gameObject.activeInHierarchy ||
            GameManager.gameState == GameState.Editor || GameplayUI.GameIsPaused ||
            (CursorManager.GetFlags() & (CursorFlags.Chat | CursorFlags.GameMenu | CursorFlags.SelectionMenu |
                CursorFlags.Dialogue | CursorFlags.Loading)) != 0 ||
            CommsState.BlocksBoxSelection || InputFieldChecker.InsideInputField || MapTool.Typing() ||
            MapTool.QuickMapOwnsInput || MapTool.QuickMapActive || MapPicker.IsBusy ||
            UnitControlState.IsFireControlMapActive ||
            CommandOverlayState.ActiveStrTool != StrMapTool.None ||
            StrCommanderController.IsDragging ||
            StrMapHitLayer.HoveredKind != StrMapHitKind.None ||
            MfdMapInteractions.ShiftHeld() || MfdMapInteractions.ControlHeld() ||
            Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
            Input.GetMouseButton(1) || Input.GetMouseButtonUp(1) || Input.GetMouseButton(2) ||
            MfdMapInteractions.BoxDragging != MapBoxMode.None || ReliefNavigator.BlockContextClick() ||
            (MfdTerrainRelief.IsDrawing && SatelliteOverlay.Mode != SatelliteMode.Tactical) ||
            !MapUiPointer.Contains(map.mapBackground.rectTransform, screen) || MapUiPointer.OverControls(screen))
            return false;
        RadialMenuMain wheel = SceneSingleton<RadialMenuMain>.i;
        return wheel == null || wheel.menuObject == null || !wheel.menuObject.activeSelf;
    }

    internal static void Tick(DynamicMap map, bool doubleClick)
    {
        try
        {
            Sample(out bool pressed, out bool held, out bool released, out bool focused, out Vector2 screen);
            if (pressed)
            {
                Reset();
                if (!held || released || !focused || doubleClick || !Allowed(map, screen) ||
                    (!MfdTerrainRelief.IsDrawing && MfdMapInteractions.HoverAirbase(map, screen) != null) ||
                    !Ground(map, screen, out GlobalPosition point)) return;
                owner = map;
                relief = MfdTerrainRelief.IsDrawing;
                start = screen;
                gesture.Begin(point.x, point.z);
                return;
            }
            if (consumed && (released || !held))
            {
                consumed = false;
                releaseFrame = Time.frameCount;
            }
            if (!Tracking) return;
            bool allowed = focused && map == owner && relief == MfdTerrainRelief.IsDrawing && Allowed(map, screen);
            SelectionResult result = gesture.Step(allowed, !MapTool.IsClick(start, screen), held, released,
                Time.unscaledDeltaTime);
            if (result == SelectionResult.Preview) consumed = true;
            if (result == SelectionResult.Commit && MapCursorCue.AreaVisible) Commit(map);
            if (!Tracking) owner = null;
        }
        catch (Exception e)
        {
            Cancel();
            PatchGuard.Report("Command.SelectionArea", e);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Commit(DynamicMap map) =>
        MfdMapInteractions.SelectRegion(map, default, MapBoxMode.Add, gesture);

    internal static void Cancel()
    {
        gesture.Reset();
        owner = null;
    }

    internal static void Reset()
    {
        Cancel();
        consumed = false;
        releaseFrame = -1;
    }
}
