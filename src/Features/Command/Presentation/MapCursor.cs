using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Chooses the mouse pointer's shape every frame from what a click on the big map would do (select, drop, box, pan, orbit,
/// place, move) and remembers the contact or airfield under it.
/// </summary>
internal static class MapCursor
{
    private const float HoverRefresh = .1f;
    private const float HoverMoveCooldown = .05f;

    private static Vector2 leftDown;
    private static bool leftOnMap;
    private static UnitMapIcon hover;
    private static AirbaseMapIcon hoverBase;
    private static Vector2 hoverAt = new Vector2(-1f, -1f);
    private static float hoverUntil;
    private static float hoverNextMoveAt;
    private static bool cachedCursorOn = true;
    private static float nextPrefPoll;
    private static bool prefHooked;

    private static void EnsurePrefHook()
    {
        if (prefHooked) return;
        prefHooked = true;
        CommandOverlayState.AppearanceChanged += InvalidatePrefCache;
    }

    private static void InvalidatePrefCache() => nextPrefPoll = 0f;

    private static bool CursorEnabled()
    {
        EnsurePrefHook();
        float now = Time.unscaledTime;
        if (now >= nextPrefPoll)
        {
            nextPrefPoll = now + 0.5f;
            cachedCursorOn = CommandSettings.Current?.MapCursor?.Value != false;
        }
        return cachedCursorOn;
    }

    internal static UnitMapIcon HoveredContact => hover != null && hover.unit != null && !hover.unit.disabled ? hover : null;
    internal static AirbaseMapIcon HoveredAirbase => hoverBase != null && hoverBase.airbase != null ? hoverBase : null;
    internal static CursorShape CurrentShape { get; private set; } = CursorShape.Arrow;
    internal static bool OverMap { get; private set; }

    internal static void Tick()
    {
        bool on = CursorEnabled();
        ModCursor.Base = on ? CursorShape.Arrow : CursorShape.None;
        if (MapUiPointer.WindowHoldsMouse())
        {
            if (ModCursor.Window != CursorShape.None) ModCursor.Set(ModCursor.Window);
            else if (ModCursor.Current != CursorShape.Blank) ModCursor.Restore();
            leftOnMap = false;
            OverMap = false;
            CurrentShape = ModCursor.Current;
            return;
        }
        CurrentShape = Shape();
        ModCursor.Set(on ? CurrentShape : CursorShape.None);
    }

    internal static void Reset()
    {
        hover = null;
        hoverBase = null;
        leftOnMap = false;
        OverMap = false;
        hoverUntil = 0f;
        hoverNextMoveAt = 0f;
        CommandOverlayState.AppearanceChanged -= InvalidatePrefCache;
        prefHooked = false;
        nextPrefPoll = 0f;
        CurrentShape = CursorShape.Arrow;
        ModCursor.Restore();
    }

    private static CursorShape Shape()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null)
        {
            leftOnMap = false;
            OverMap = false;
            hover = null;
            hoverBase = null;
            return CursorShape.Arrow;
        }
        Vector2 mouse = Input.mousePosition;
        bool overMap = !MapUiPointer.OverControls(mouse) && MapUiPointer.Contains(map.mapBackground.rectTransform, mouse);
        OverMap = overMap;
        if (Input.GetMouseButtonDown(0)) { leftDown = mouse; leftOnMap = overMap; }
        if (!Input.GetMouseButton(0)) leftOnMap = false;

        if (ReliefNavigator.Turning) return CursorShape.Orbit;
        if (ReliefNavigator.Grabbing) return CursorShape.Grab;
        MapBoxMode dragging = MfdMapInteractions.BoxDragging;
        if (dragging != MapBoxMode.None) return dragging == MapBoxMode.Drop ? CursorShape.BoxDrop : CursorShape.BoxAdd;

        if (leftOnMap && !MfdTerrainRelief.IsDrawing && !MapTool.IsClick(leftDown, mouse)) return CursorShape.Grab;

        if (!overMap)
        {
            hover = null;
            hoverBase = null;
            return CursorShape.Arrow;
        }
        if (MapPicker.IsBusy) return CursorShape.Place;
        if (MfdTerrainRelief.IsDrawing && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            return CursorShape.Orbit;
        MapBoxMode box = MfdMapInteractions.BoxModeNow();
        if (box != MapBoxMode.None) return box == MapBoxMode.Drop ? CursorShape.BoxDrop : CursorShape.BoxAdd;
        RefreshHover(map, mouse);
        UnitMapIcon contact = HoveredContact;
        if (contact != null) return map.selectedIcons != null && map.selectedIcons.Contains(contact) ? CursorShape.Drop : CursorShape.Select;
        if (HoveredAirbase != null) return CursorShape.Select;
        MapRightClick right = MfdMapInteractions.RightRule(map, overContact: false);
        return right == MapRightClick.Wing || right == MapRightClick.Native ? CursorShape.Move : CursorShape.Ground;
    }

    private static void RefreshHover(DynamicMap map, Vector2 mouse)
    {
        float now = Time.unscaledTime;
        bool moved = (mouse - hoverAt).sqrMagnitude > 1f;
        if ((moved && now >= hoverNextMoveAt) || now >= hoverUntil)
        {
            hover = MfdMapInteractions.HoverContact(map, mouse);
            hoverBase = hover == null ? MfdMapInteractions.HoverAirbase(map, mouse) : null;
            hoverAt = mouse;
            hoverUntil = now + HoverRefresh;
            hoverNextMoveAt = now + HoverMoveCooldown;
        }
    }
}
