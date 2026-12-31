using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Runs the mouse on the big map each frame: clicks and drag boxes that select contacts, the contents of the right-click
/// menu, double-click zoom, the range mark and the landing zone.
/// </summary>
internal static class MfdMapInteractions
{
    private const float ContactRadius = 18f;
    private const int MaximumScannedIcons = 2048;
    private const int MaximumSelected = 128;
    private const float BannerWidth = 470f, BannerHeight = 40f;

    private static readonly List<Unit> candidates = new List<Unit>(MaximumSelected);
    private static readonly List<MapMenuAction> actions = new List<MapMenuAction>(16);
    private static readonly List<MapMenuRow> rows = new List<MapMenuRow>(12), wingRows = new List<MapMenuRow>(4);
    private static readonly List<MapContextActionItem> visualFooter = new List<MapContextActionItem>(3);
    private static readonly MapContextCardVisual reusableCard = new MapContextCardVisual();
    private static readonly List<MapMenuAction> extraCmdActions = new List<MapMenuAction>(6);
    private static MapIcon lastFlatTooltipIcon;

    private static RectTransform box;

    private static GlobalPosition? mark;

    private static GlobalPosition? cursor;
    private static RectTransform markGlyph;
    private static RectTransform zoneGlyph;
    private static RectTransform banner;
    private static TMP_Text bannerWhat;
    private static string bannerPrompt;
    private static bool boxPress;
    private static bool boxDragged;
    private static MapBoxMode boxMode;
    private static Vector2 boxStart;
    private static int boxReleaseFrame = -1;
    private static bool fireControlPress;
    private static int fireControlButton = -1;
    private static Vector2 fireControlStart;
    private static int fireControlConsumedFrame = -1;
    private static bool rightPress;
    private static Vector2 rightStart;
    private static bool clearPress;
    private static float flatClickTime = -1f;
    private static Vector2 flatClickScreen;
    private const string PauseOwner = "command.map";
    private static bool pauseHeld;
    private static string feedback;
    private static float feedbackUntil;

    private static string group;

    internal static string Feedback => Time.unscaledTime < feedbackUntil ? feedback : null;

    internal static bool ContainsMenu(Vector2 screen) => MapContextCard.Contains(screen);

    internal static void ConsumeClick() => HideMenu();

    internal static MapRightClick RightRule(DynamicMap map) => MapClickRules.RightClick(
        MapPicker.IsBusy || UnitControlState.IsFireControlMapActive,
        WingRosterState.MapMenu.TakesRightClick,
        NativeCommands(map, checkContact: true, overContactKnown: false));

    internal static MapRightClick RightRule(DynamicMap map, bool overContact) => MapClickRules.RightClick(
        MapPicker.IsBusy || UnitControlState.IsFireControlMapActive,
        WingRosterState.MapMenu.TakesRightClick,
        NativeCommands(map, checkContact: false, overContactKnown: overContact));

    private static bool NativeCommands(DynamicMap map, bool checkContact, bool overContactKnown)
    {
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0)
            return false;
        bool hasFriendlyCommandable = map.selectedIcons[0] is UnitMapIcon icon &&
            icon.unit != null && !icon.unit.disabled && icon.unit is ICommandable &&
            DynamicMap.GetFactionMode(icon.unit.NetworkHQ, false) == FactionMode.Friendly;
        if (!hasFriendlyCommandable)
            return false;

        // Keep empty-ground RMB (and Shift+RMB queued waypoints) 100% vanilla, while letting RMB on any unit
        // icon open MapContextCard so unit control and track actions remain accessible regardless of selection.
        bool shiftHeld = ShiftHeld();
        bool overContact = !shiftHeld && (checkContact ? ContactAt(map, Input.mousePosition) != null : overContactKnown);
        return MapClickRules.NativeCommandApplies(
            GameManager.gameState == GameState.Editor,
            hasFriendlyCommandable,
            shiftHeld,
            overContact);
    }

    internal static bool BlockNativeControls(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return false;
        if (Input.GetMouseButtonDown(1)) return RightRule(map) != MapRightClick.Native;
        if (boxPress && (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))) return true;
        return (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0)) && BoxDrag() &&
            !BoxBlocked() && !MapUiPointer.OverControls() &&
            map.TryGetCursorCoordinates(out _);
    }

    internal static bool BlockIconClick() => DynamicMap.mapMaximized &&
        (fireControlConsumedFrame == Time.frameCount || EndsRegion());

    // The release that ends a box or a circle is no click, even back at the point where it began.
    internal static bool EndsRegion() => SelectionArea.BlockClick ||
        (boxPress && (boxDragged || !MapTool.IsClick(boxStart, Input.mousePosition))) ||
        boxReleaseFrame == Time.frameCount;

    internal static bool HandleUnitClick(UnitMapIcon icon, bool pointerEvent = false, Vector2? screenPoint = null)
    {
        if (!DynamicMap.mapMaximized || (!pointerEvent && !Input.GetMouseButtonUp(0)))
            return false;
        if (UnitControlState.IsFireControlMapActive)
        {
            if (fireControlConsumedFrame == Time.frameCount) return true;
            DynamicMap fcMap = SceneSingleton<DynamicMap>.i;
            Unit fcUnit = icon != null && icon.unit != null && !icon.unit.disabled ? icon.unit : null;
            if (TryForwardFireControlClick(fcMap, screenPoint ?? (Vector2)Input.mousePosition, fcUnit))
                return true;
        }
        if (BlockIconClick() || ReliefNavigator.BlockIconClick()) return true;
        if (BoxBlocked()) return true;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || icon == null || icon.unit == null || icon.unit.disabled ||
            Excluded(icon.unit) || !MapUiPointer.Contains(map.mapBackground.rectTransform,
                screenPoint ?? (Vector2)Input.mousePosition)) return true;
        // Choosing where to spawn, the airfield circle under the pointer takes the click from whatever is parked on it.
        if (pointerEvent && AirfieldState.Picking(map) && MapAirfields.FlatAt(map, screenPoint ?? (Vector2)Input.mousePosition) != null)
            return true;
        if (GameManager.GetLocalAircraft(out Aircraft localAircraft) && icon.unit == localAircraft)
            return true;
        ConsumeClick();
        int selectedCount = ClickSelect(map, icon);
        Echo(MfdStrings.Chrome.TracksSelected(selectedCount));
        return true;
    }

    /// <summary>One click on a contact: the rule the big map and the quick map share. Returns how many are selected.</summary>
    internal static int ClickSelect(DynamicMap map, UnitMapIcon icon)
    {
        bool selected = map.selectedIcons.Contains(icon);
        if (!selected && Excluded(icon.unit)) return map.selectedIcons.Count; // filtered out: not even "replace" clears for it
        if (CommandSettings.Current?.MapClickAdds?.Value != false || ShiftHeld() || ControlHeld())
        {
            if (selected) Deselect(map, icon.unit);
            else Select(map, icon.unit);
        }
        else
        {
            bool only = selected && map.selectedIcons.Count == 1;
            ClearSelection(map);
            if (!only) Select(map, icon.unit);
        }
        return map.selectedIcons?.Count ?? 0;
    }

    internal static void HandleAirbaseClick(AirbaseMapIcon icon)
    {
        if (!MfdTerrainRelief.IsDrawing || BoxBlocked() || BlockIconClick() ||
            ReliefNavigator.BlockIconClick() || icon == null || icon.airbase == null)
            return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!SatelliteOverlay.IsChartAirfield(map, icon)) return;
        ConsumeClick();
        if (ShiftHeld() || ControlHeld())
        {
            if (!map.selectedIcons.Contains(icon)) map.SelectIcon(icon.airbase);
            Echo(MfdStrings.Chrome.MapMarkersSelected(map.selectedIcons?.Count ?? 0));
        }
        else if (AirfieldState.Picking(map)) icon.ClickIcon(MapIcon.ClickSource.Mouse);
        else
        {
            ClearSelection(map);
            map.SelectIcon(icon.airbase);
        }
    }

    internal static void Tick(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || map.maximizedMapCanvas == null ||
            map.mapBackground == null)
        {
            Restore();
            return;
        }
        HoldPause();
        MapAirfields.TickFlat(map);
        if (MfdTerrainRelief.IsDrawing)
        {
            AvBind.Active(markGlyph, false);
            AvBind.Active(zoneGlyph, false);
            AvBind.Active(banner, false);
        }
        else
        {
            DrawMark(map);
            DrawZone(map);
            DroneMapTracks.Draw(map);
            DrawBanner(map);
        }
        MapSelectionDeck.Tick(map);
        MfdFieldLog.Tick(map);
        MfdMapControls.SyncMap(map);
        SyncFlatTooltip(map);
        if (!MapUiPointer.OverControls() && map.TryGetCursorCoordinates(out GlobalPosition pointer)) cursor = pointer;
        TickMarkTool(map);

        if (UnitControlState.IsFireControlMapActive)
        {
            HideMenu();
            rightPress = false;
            CancelBox();
            if (MapTool.CancelPressed())
            {
                fireControlPress = false;
                fireControlButton = -1;
                return;
            }
            if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
            {
                int btn = Input.GetMouseButtonDown(0) ? 0 : 1;
                Vector2 pos = Input.mousePosition;
                fireControlStart = pos;
                fireControlButton = btn;
                fireControlPress = !MapTool.Typing() && !MapUiPointer.OverControls() &&
                    MapUiPointer.Contains(map.mapBackground.rectTransform, pos);
            }
            if (fireControlPress && fireControlButton >= 0 && Input.GetMouseButtonUp(fireControlButton))
            {
                Vector2 pos = Input.mousePosition;
                bool isClick = MapTool.IsClick(fireControlStart, pos);
                fireControlPress = false;
                fireControlButton = -1;
                if (isClick && TryForwardFireControlClick(map, pos, null))
                    return;
            }
            if (fireControlConsumedFrame == Time.frameCount) return;
        }
        else
        {
            fireControlPress = false;
            fireControlButton = -1;
        }

        if (MapPicker.IsBusy)
        {
            HideMenu();
            rightPress = false;
        }
        if (BoxBlocked()) CancelBox();
        if (MapTool.CancelPressed())
        {
            SelectionArea.Cancel();
            MapCursorCue.Hide();
            CancelBox();
            HideMenu();
            rightPress = false;
            return;
        }

        if (Input.GetMouseButtonDown(1))
        {
            bool onMenu = ContainsMenu(Input.mousePosition);
            if (!onMenu) HideMenu();
            rightStart = Input.mousePosition;

            MapRightClick rule = RightRule(map);
            bool overMap = !onMenu && !SectorMapController.IsOverUiChrome(rightStart) &&
                MapUiPointer.Contains(map.mapBackground.rectTransform, rightStart);
            rightPress = overMap && rule == MapRightClick.Card && !MapUiPointer.OverControls();
        }
        if (Input.GetMouseButtonUp(1))
        {
            GlobalPosition point = default;
            bool open = rightPress && !MapPicker.IsBusy && !ReliefNavigator.BlockContextClick() &&
                MapTool.IsClick(rightStart, Input.mousePosition) &&
                !MapUiPointer.OverControls();
            rightPress = false;
            if (open)
            {
                Vector2 click = Input.mousePosition;
                if (!map.TryGetCursorCoordinates(out point))
                {
                    UnitMapIcon fallback = ContactAt(map, click);
                    if (fallback == null) fallback = ContactAt(map, rightStart);
                    if (fallback != null && fallback.unit != null && !fallback.unit.disabled)
                        point = fallback.unit.GlobalPosition();
                    else
                        open = false;
                }
                if (open)
                {
                    if (ControlHeld() && AirbaseAt(map, click) == null)
                    {
                        UnitMapIcon rmbContact = ContactAt(map, click);
                        if ((rmbContact == null || IsFortressUnit(rmbContact)) && SectorMapController.TryQuickDispatch(map, point))
                            return;
                    }
                    ShowMenuAt(map, point, click, rightStart);
                }
            }
        }

        bool doubleClick = false;
        if (Input.GetMouseButtonDown(0))
        {
            bool closesCard = MapContextCard.Visible;
            if (!ContainsMenu(Input.mousePosition)) HideMenu();
            boxMode = BoxModeNow();
            boxPress = boxMode != MapBoxMode.None && !BoxBlocked() && !MapUiPointer.OverControls() &&
                !MapTool.Typing() && map.TryGetCursorCoordinates(out _);
            boxDragged = false;
            boxStart = Input.mousePosition;
            clearPress = WarState.Available && !ControlHeld() && !ShiftHeld() && !closesCard &&
                !MapPicker.IsBusy && !BoxBlocked() && !MapUiPointer.OverControls() && !MapTool.Typing() &&
                map.TryGetCursorCoordinates(out _) && !OverMark(map, boxStart);
            if (!boxPress && !MfdTerrainRelief.IsDrawing && !BoxBlocked() && !MapUiPointer.OverControls() &&
                !MapTool.Typing() && CommandSettings.Current?.MapDoubleClickZoom?.Value != false &&
                map.TryGetCursorCoordinates(out GlobalPosition dblGround))
            {
                Vector2 clickPos = Input.mousePosition;
                bool overIcon = OverMark(map, clickPos);
                if (!overIcon && Time.unscaledTime - flatClickTime < .3f &&
                    MapTool.IsClick(flatClickScreen, clickPos))
                {
                    flatClickTime = -1f;
                    doubleClick = true;
                    if (!SectorMapController.HasSectorAt(map, clickPos))
                    {
                        MapFocus.To(dblGround.x, dblGround.z, true);
                        Echo(MfdStrings.Map.AreaFramed);
                    }
                }
                else if (!overIcon)
                {
                    flatClickTime = Time.unscaledTime;
                    flatClickScreen = clickPos;
                }
                else flatClickTime = -1f;
            }
        }
        SelectionArea.Tick(map, doubleClick);
        // The circle and the name are a bigger target than the game's own airport picture underneath.
        if (Input.GetMouseButtonUp(0) && AirfieldState.Picking(map) && MapTool.IsClick(boxStart, Input.mousePosition) &&
            !BlockIconClick() && !BoxBlocked() && !MapPicker.IsBusy && !MapTool.Typing() && !MapUiPointer.OverControls() &&
            !ContainsMenu(Input.mousePosition) && map.TryGetCursorCoordinates(out _))
        {
            AirbaseMapIcon field = MapAirfields.FlatAt(map, Input.mousePosition);
            if (field != null) field.ClickIcon(MapIcon.ClickSource.Mouse);
        }
        if (clearPress && Input.GetMouseButtonUp(0))
        {
            clearPress = false;
            if (MapTool.IsClick(boxStart, Input.mousePosition) && !EndsRegion())
            {
                if (!SectorMapController.TryHandleLeftClick(map, Input.mousePosition, ShiftHeld(), doubleClick))
                    SectorMapController.ClearSelection();
            }
        }
        else if (Input.GetMouseButtonUp(0) && !boxDragged && !EndsRegion() && !MapPicker.IsBusy &&
                 !MapUiPointer.OverControls() && !MapTool.Typing() && MapTool.IsClick(boxStart, Input.mousePosition))
        {
            SectorMapController.TryHandleLeftClick(map, Input.mousePosition, ShiftHeld(), doubleClick);
        }
        if (!MfdTerrainRelief.IsDrawing || SelectionArea.Tracking) MapCursorCue.Tick(map);
        else MapCursorCue.Hide();

        if (!boxPress) return;
        if (MapUiPointer.OverControls() || !map.TryGetCursorCoordinates(out _))
        {
            CancelBox();
            return;
        }
        Vector2 current = Input.mousePosition;
        if (!MapTool.IsClick(boxStart, current)) boxDragged = true;
        if (Input.GetMouseButtonUp(0))
        {
            if (boxDragged)
            {
                SelectRegion(map, new Rect(Mathf.Min(boxStart.x, current.x),
                    Mathf.Min(boxStart.y, current.y), Mathf.Abs(current.x - boxStart.x),
                    Mathf.Abs(current.y - boxStart.y)), boxMode);
                boxReleaseFrame = Time.frameCount;
            }
            CancelBox();
        }
        else if (boxDragged) DrawBox(map.maximizedMapCanvas, boxStart, current, boxMode);
    }

    private static bool OverMark(DynamicMap map, Vector2 screen) =>
        ContactAt(map, screen) != null || AirbaseAt(map, screen) != null ||
        SectorMapController.HasHitAt(map, screen);

    internal static void SelectRegion(DynamicMap map, Rect region, MapBoxMode mode, SelectionGesture? area = null)
    {
        if (SectorMapController.SelectGroupsInRegion(map, mode, region, area)) return;
        candidates.Clear();
        if (map.mapIcons == null) return;
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        MapBoxSide side = CommandSettings.Current?.MapBoxSide?.Value ?? MapBoxSide.All;
        int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
        for (int i = 0; i < limit; i++)
        {
            if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
            if (!MapClickRules.BoxTakes(side, icon.unit.NetworkHQ != null, icon.unit.NetworkHQ == map.HQ)) continue;
            if (area.HasValue)
            {
                // The native icon already carries the last reported point at the map's display scale.
                Vector3 shown = icon.globalPosition;
                if (icon.iconImage.color.a < .02f ||
                    !area.Value.Contains(shown.x / map.mapDisplayFactor, shown.z / map.mapDisplayFactor)) continue;
            }
            Vector2 screen = IconScreen(icon);
            if ((!area.HasValue && !region.Contains(screen)) ||
                !MapUiPointer.Contains(map.mapBackground.rectTransform, screen)) continue;
            if (candidates.Count < MaximumSelected) candidates.Add(icon.unit);
        }
        int changed = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            bool held = IsSelected(map, candidates[i]);
            if (mode == MapBoxMode.Drop && held) { Deselect(map, candidates[i]); changed++; }
            else if (mode == MapBoxMode.Add && !held) { Select(map, candidates[i]); changed++; }
        }
        Echo(mode == MapBoxMode.Drop ? MfdStrings.Map.TracksDropped(changed) : MfdStrings.Map.TracksAdded(changed));
    }

    internal static MapBoxMode BoxDragging => boxPress && boxDragged ? boxMode : MapBoxMode.None;

    internal static Rect CurrentBoxScreenRect
    {
        get
        {
            if (!boxPress || !boxDragged) return default;
            Vector2 cur = Input.mousePosition;
            return new Rect(Mathf.Min(boxStart.x, cur.x), Mathf.Min(boxStart.y, cur.y),
                Mathf.Abs(cur.x - boxStart.x), Mathf.Abs(cur.y - boxStart.y));
        }
    }

    internal static int PreviewBoxCount(DynamicMap map, Rect region, MapBoxMode mode)
    {
        if (map == null || map.mapIcons == null || mode == MapBoxMode.None) return 0;
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        MapBoxSide side = CommandSettings.Current?.MapBoxSide?.Value ?? MapBoxSide.All;
        int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons), count = 0;
        for (int i = 0; i < limit && count < MaximumSelected; i++)
        {
            if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
            if (!MapClickRules.BoxTakes(side, icon.unit.NetworkHQ != null, icon.unit.NetworkHQ == map.HQ)) continue;
            Vector2 screen = IconScreen(icon);
            if (!region.Contains(screen) || !MapUiPointer.Contains(map.mapBackground.rectTransform, screen)) continue;
            bool held = IsSelected(map, icon.unit);
            if (mode == MapBoxMode.Drop ? held : !held) count++;
        }
        return count;
    }

    internal static UnitMapIcon HoverContact(DynamicMap map, Vector2 screen) => ContactAt(map, screen);

    internal static AirbaseMapIcon HoverAirbase(DynamicMap map, Vector2 screen) => AirbaseAt(map, screen);

    private static void ShowMenu(DynamicMap map, GlobalPosition ground, Vector2 click) =>
        ShowMenuAt(map, ground, click, click);

    private static void ShowMenuAt(DynamicMap map, GlobalPosition ground, Vector2 click, Vector2 press)
    {
        HideMenu();
        RectTransform parent = map.maximizedMapCanvas.transform as RectTransform;
        if (parent == null) return;
        UnitMapIcon contact = ContactAt(map, click);
        if (contact == null && (press - click).sqrMagnitude > 0.25f)
            contact = ContactAt(map, press);
        AirbaseMapIcon airbase = contact == null ? AirbaseAt(map, click) : null;
        Unit droneTrack = contact != null ? contact.unit : null;
        Unit droneAtCursor = DroneMapTracks.At(click, ContactRadius, out float droneDistance);
        if (airbase == null && droneAtCursor != null &&
            (contact == null || droneDistance < (IconScreen(contact) - click).sqrMagnitude))
        {
            if (droneAtCursor != droneTrack) contact = null;
            droneTrack = droneAtCursor;
        }
        int droneIndex = DroneMfdPanel.IndexOf(droneTrack);
        int nearby = CountNearby(map, click);
        int selected = map.selectedIcons?.Count ?? 0;
        bool hasWing = airbase == null && WingRosterState.MapMenu.Available;
        actions.Clear();
        wingRows.Clear();

        if (contact != null)
        {
            Unit unit = contact.unit;
            if (unit != null && !unit.disabled &&
                UnitControlState.TryGetMapAction(unit, out UnitControlAction controlAction) && controlAction.Available)
            {
                group = MfdStrings.Chrome.GroupControl;
                Unit controlTarget = unit;
                bool isRelease = controlAction.IsRelease;
                string controlLabel = string.IsNullOrEmpty(controlAction.Label)
                    ? (isRelease ? MfdStrings.Chrome.ReleaseControl : MfdStrings.Chrome.TakeControl)
                    : controlAction.Label;
                Add(controlLabel, IconForControl(controlAction), () => InvokeUnitControl(controlTarget, isRelease, "map-menu"));
            }
            group = MfdStrings.Chrome.GroupSelect;
            Add(MfdStrings.Map.SelectOnlyThis, AvIcon.Target, () => SelectTrack(map, unit, false));

            bool held = selected > 0 && IsSelected(map, unit);
            Add(held ? MfdStrings.Map.DropFromSelection : MfdStrings.Map.AddToSelection, held ? AvIcon.Minus : AvIcon.Plus,
                () => SelectTrack(map, unit, true));
            int same = CountVisibleType(map, unit);
            if (same > 1) Add(MfdStrings.Map.AllOfThisType(same), AvIcon.Filter, () => SelectVisibleType(map, unit));
            if (nearby > 1) Add(MfdStrings.Map.TheStackHere(nearby), AvIcon.Stack2, () => SelectNearby(map, click));
            AddClear(map, selected);
            if (hasWing) FillWing(unit, ground);
        }
        else if (airbase != null)
        {
            AirbaseMapIcon target = airbase;
            group = MfdStrings.Chrome.GroupSelect;
            Add(MfdStrings.Map.SelectBase, AvIcon.Runway, () =>
            {
                ClearSelection(map);
                if (target != null && target.airbase != null) map.SelectIcon(target.airbase);
            });
            AddClear(map, selected);
        }
        else
        {
            if (hasWing) FillWing(null, ground);
            group = MfdStrings.Chrome.GroupSelect;
            if (nearby > 0) Add(MfdStrings.Map.NearbyTracks(nearby), AvIcon.Stack2, () => SelectNearby(map, click));
            AddClear(map, selected);
        }

        if (droneIndex >= 0)
        {
            group = MfdStrings.Chrome.GroupDrones;
            Add(MfdStrings.Map.OpenDronesPanel, AvIcon.Drone, () => DroneMfdPanel.OpenTrack(droneTrack));
        }

        visualFooter.Clear();
        Color footTone = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
        int hitGroupId = SectorMapController.HoverGroup(map, click);
        bool fortressHit = IsFortressUnit(contact);
        if ((contact == null || fortressHit) && airbase == null && droneIndex < 0 && (hitGroupId <= 0 || fortressHit))
        {
            visualFooter.Add(new MapContextActionItem(MfdStrings.Chrome.MapCenterShort, AvIcon.CurrentLocation, footTone, false, Closing(() => Focus(ground, false))));
            visualFooter.Add(new MapContextActionItem(MfdStrings.Chrome.MapZoomShort, AvIcon.Maximize, footTone, false, Closing(() => Focus(ground, true))));
            if (ZoneOffered)
                visualFooter.Add(new MapContextActionItem(MfdStrings.Chrome.MapLzShort, AvIcon.Parachute, footTone, false, Closing(() => SetLandingZone(ground))));
            if (SectorMapController.TryBuildVisualSectorCard(map, ground, visualFooter, HideMenu, out MapContextCardVisual visual))
            {
                MapContextCard.ShowVisual(parent, click, visual);
                return;
            }
        }

        if (hitGroupId <= 0 || contact != null || airbase != null || droneIndex >= 0)
        {
            BuildVisualCard(map, parent, ground, click, contact, airbase, droneTrack, droneIndex, nearby, selected, hasWing, hitGroupId);
            return;
        }

        MapContextCard.CollectCommandActions(ground.x, ground.z, hitGroupId, actions, Closing);

        group = MfdStrings.Chrome.GroupMap;
        if (droneIndex >= 0) Add(MfdStrings.Map.Frame, AvIcon.Focus2, () =>
        {
            if (!MapFocus.ToAirTrack(droneTrack, true)) Focus(ground, true);
        }, true);
        else if (contact != null || airbase != null) Add(MfdStrings.Map.Frame, AvIcon.Focus2, () => Focus(ground, true), true);
        else
        {
            Add(MfdStrings.Map.Center, AvIcon.CurrentLocation, () => Focus(ground, false), true);
            Add(MfdStrings.Map.ZoomIn, AvIcon.Maximize, () => Focus(ground, true), true);
        }

        if (!GameManager.GetLocalAircraft(out Aircraft flown) || flown == null || flown.disabled)
        {
            Unit goTo = contact != null ? contact.unit : null;
            Add(goTo != null ? MfdStrings.Map.GoToUnit : MfdStrings.Map.GoToPlace, AvIcon.Camera, () => GoTo(goTo, ground), true);
        }

        if (ZoneOffered)
        {
            bool zoned = TryZone(out _);
            Add(zoned ? MfdStrings.Map.MoveLz : MfdStrings.Map.LandingZone, AvIcon.Parachute, () => SetLandingZone(ground), true);
            if (zoned) Add(MfdStrings.Map.ClearLz, AvIcon.Eraser, ClearLandingZone, true);
        }

        Color tone = MapContextRead.Fill(map, ground, mark, rows);
        string title, kind;
        if (SectorMapController.TryPopulateReadout(map, click, ground.x, ground.z, rows, out string strTitle, out string strKind, out Color strTone, out _))
        {
            title = strTitle;
            kind = strKind;
            tone = strTone;
        }
        else
        {
            title = MfdStrings.Map.GroundFix;
            kind = TakeRow(MfdStrings.Chrome.CtxKeyFix) ?? "";
        }

        rows.InsertRange(0, wingRows);
        MapContextCard.Show(parent, click, title, kind, tone, rows, actions);
    }

    private static void SyncFlatTooltip(DynamicMap map)
    {
        if (MfdTerrainRelief.IsDrawing || MapContextCard.Visible || BoxDragging != MapBoxMode.None || MapUiPointer.OverControls())
        {
            if (lastFlatTooltipIcon != null)
            {
                lastFlatTooltipIcon = null;
                map.HideTooltip();
            }
            return;
        }

        MapIcon hovered = MapCursor.HoveredContact;
        if (hovered == null) hovered = MapCursor.HoveredAirbase;
        if (hovered == lastFlatTooltipIcon) return;
        lastFlatTooltipIcon = hovered;
        if (hovered != null) map.DisplayTooltip(hovered);
        else map.HideTooltip();
    }

    private static void BuildVisualCard(
        DynamicMap map,
        RectTransform parent,
        GlobalPosition ground,
        Vector2 click,
        UnitMapIcon contact,
        AirbaseMapIcon airbase,
        Unit droneTrack,
        int droneIndex,
        int nearby,
        int selected,
        bool hasWing,
        int hitGroupId)
    {
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color friendly = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color hostile = AvStyleHost.FuiColor("danger", AvTheme.Alert);
        Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
        Color ready = AvStyleHost.FuiColor("ready", AvTheme.Accent);
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);

        bool spectator = !GameManager.GetLocalAircraft(out Aircraft flown) || flown == null || flown.disabled;
        FactionHQ hq = map != null ? map.HQ : null;
        reusableCard.Clear();
        reusableCard.BarValue01 = 1f;

        if (contact != null || droneIndex >= 0)
        {
            Unit unit = contact != null ? contact.unit : droneTrack;
            bool hasLiveUnit = unit != null && !unit.disabled;
            FactionMode side = hasLiveUnit ? DynamicMap.GetFactionMode(unit.NetworkHQ, false) : FactionMode.Friendly;
            bool ownOrAccurate = !hasLiveUnit || hq == null || unit.NetworkHQ == hq || hq.IsTargetPositionAccurate(unit, 150f);
            Color tone = side == FactionMode.Enemy ? hostile : side == FactionMode.Friendly ? friendly : muted;

            reusableCard.AnchorIcon = droneIndex >= 0 ? AvIcon.Drone : ClassIconForUnit(unit);
            reusableCard.Title = droneIndex >= 0
                ? AircraftCapabilityState.Drones.Name(droneIndex).ToUpperInvariant()
                : FirstLine(contact.GetInfoText()).ToUpperInvariant();
            reusableCard.Tone = tone;
            reusableCard.BarColor = tone;

            string possessor = hasLiveUnit ? UnitControlState.GetPossessorName(unit.persistentID) : string.Empty;
            if (!string.IsNullOrEmpty(possessor))
            {
                reusableCard.StatusPill = MfdStrings.Chrome.CtxKeyCtrl + ":" + possessor.ToUpperInvariant();
                reusableCard.StatusPillColor = ready;
            }
            else if (droneIndex >= 0)
            {
                reusableCard.StatusPill = AircraftCapabilityState.Drones.State(droneIndex).ToUpperInvariant();
                reusableCard.StatusPillColor = friendly;
            }
            else
            {
                reusableCard.StatusPill = side == FactionMode.Enemy ? MfdStrings.Chrome.ChipFoe
                    : side == FactionMode.Friendly ? MfdStrings.Chrome.ChipOwn
                    : MfdStrings.Chrome.KindTrack.ToUpperInvariant();
                reusableCard.StatusPillColor = tone;
            }

            string sideLabel = droneIndex >= 0
                ? (AircraftCapabilityState.Drones.Owns(droneIndex) ? MfdStrings.Chrome.KindOwnDrone : MfdStrings.Chrome.KindTeamDrone)
                : (side == FactionMode.Enemy ? MfdStrings.Chrome.KindHostileTrack
                    : side == FactionMode.Friendly ? MfdStrings.Chrome.KindOwnTrack
                    : MfdStrings.Chrome.KindTrack);
            reusableCard.Subline = BuildDistSubline(sideLabel.ToUpperInvariant(), ground, flown, spectator, out int etaSec);

            // Up to 5 crisp non-zero icon chips (single row so card stays <= 240px).
            if (hasLiveUnit)
            {
                if (ownOrAccurate && Mathf.Abs(unit.speed) > 1f)
                    AddChip(reusableCard, AvIcon.Gauge, Mathf.RoundToInt(Mathf.Abs(unit.speed) * 3.6f).ToString(CultureInfo.InvariantCulture) + " KMH", ink);
                if (ownOrAccurate && unit is Aircraft && unit.GlobalPosition().y > 5f)
                    AddChip(reusableCard, AvIcon.ArrowUp, Mathf.RoundToInt(unit.GlobalPosition().y).ToString(CultureInfo.InvariantCulture) + " M", ink);
                float radarM = ThreatMapOverlay.GetSensorRange(unit);
                if (radarM >= 1000f)
                    AddChip(reusableCard, AvIcon.RadarDish, MfdStrings.Chrome.ChipRadar + " " + Mathf.RoundToInt(radarM * 0.001f).ToString(CultureInfo.InvariantCulture) + "KM", friendly);
                float aaM = ThreatMapOverlay.GetAaWeaponRange(unit);
                if (aaM >= 1000f)
                    AddChip(reusableCard, AvIcon.Sam, MfdStrings.Chrome.ChipAa + " " + Mathf.RoundToInt(aaM * 0.001f).ToString(CultureInfo.InvariantCulture) + "KM", hostile);
            }
            if (etaSec >= 0 && reusableCard.Chips.Count < 5)
                AddChip(reusableCard, AvIcon.Clock, MfdChromeLay.TwoDigits(etaSec / 60) + ":" + MfdChromeLay.TwoDigits(etaSec % 60), ink);
            if (nearby > 1 && reusableCard.Chips.Count < 5)
                AddChip(reusableCard, AvIcon.Stack2, nearby.ToString(CultureInfo.InvariantCulture), picked);
            if (reusableCard.Chips.Count == 0 && selected > 0)
                AddChip(reusableCard, AvIcon.Target, selected.ToString(CultureInfo.InvariantCulture) + " " + MfdStrings.Chrome.ChipSel, picked);

            // Hero CTA priority: (1) Take/Release Control, (2) Open Drone, (3) Select Only / Drop.
            bool controlIsHero = false;
            bool droneIsHero = false;
            if (hasLiveUnit && UnitControlState.TryGetMapAction(unit, out UnitControlAction controlAction) && controlAction.Available)
            {
                controlIsHero = true;
                Unit ctrlTarget = unit;
                bool isRelease = controlAction.IsRelease;
                string ctrlLabel = string.IsNullOrEmpty(controlAction.Label)
                    ? (isRelease ? MfdStrings.Chrome.ReleaseUpper : MfdStrings.Chrome.TakeControlUpper)
                    : controlAction.Label.ToUpperInvariant();
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(ctrlLabel, IconForControl(controlAction),
                    isRelease ? hostile : ready, true,
                    Closing(() => InvokeUnitControl(ctrlTarget, isRelease, "map-menu")));
            }
            else if (droneIndex >= 0)
            {
                droneIsHero = true;
                Unit dTarget = droneTrack;
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(MfdStrings.Chrome.OpenDrone, AvIcon.Drone, ready, true,
                    Closing(() => DroneMfdPanel.OpenTrack(dTarget)));
            }
            else if (hasLiveUnit)
            {
                bool held = selected > 0 && IsSelected(map, unit);
                Unit selTarget = unit;
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(
                    held ? MfdStrings.Map.DropFromSelection : MfdStrings.Map.SelectOnlyThis,
                    held ? AvIcon.Minus : AvIcon.Target, held ? caution : ready, true,
                    Closing(() => SelectTrack(map, selTarget, held)));
            }

            // Secondary grid (max 6).
            if (hasLiveUnit)
            {
                bool held = selected > 0 && IsSelected(map, unit);
                Unit selTarget = unit;
                if (controlIsHero || droneIsHero)
                    AddSecondary(reusableCard, MfdStrings.Map.SelectOnlyThis, AvIcon.Target, friendly, () => SelectTrack(map, selTarget, false));
                else
                    AddSecondary(reusableCard, held ? MfdStrings.Map.DropFromSelection : MfdStrings.Map.AddToSelection,
                        held ? AvIcon.Minus : AvIcon.Plus, friendly, () => SelectTrack(map, selTarget, true));

                int same = CountVisibleType(map, unit);
                if (same > 1)
                    AddSecondary(reusableCard, MfdStrings.Chrome.ChipSame + " (" + same.ToString(CultureInfo.InvariantCulture) + ")", AvIcon.Filter, friendly, () => SelectVisibleType(map, selTarget));
            }
            if (nearby > 1)
                AddSecondary(reusableCard, MfdStrings.Map.TheStackHere(nearby), AvIcon.Stack2, friendly, () => SelectNearby(map, click));
            if (droneIndex >= 0 && !droneIsHero)
            {
                Unit dTarget = droneTrack;
                AddSecondary(reusableCard, MfdStrings.Chrome.OpenDrone, AvIcon.Drone, picked, () => DroneMfdPanel.OpenTrack(dTarget));
            }
            if (hasWing)
                AppendWingSecondary(reusableCard, unit, ground, friendly, 3);
            AppendExternalCommandSecondary(reusableCard, ground.x, ground.z, hitGroupId, picked);
            if (selected > 0 && reusableCard.Secondary.Count < 6)
                AddSecondary(reusableCard, MfdStrings.Chrome.ChipClear + " (" + selected.ToString(CultureInfo.InvariantCulture) + ")", AvIcon.Trash, muted, () =>
                {
                    ClearSelection(map);
                    Echo(MfdStrings.Map.SelectionCleared);
                });

            // Footer (Frame | Go To | LZ).
            if (droneIndex >= 0)
            {
                Unit dTarget = droneTrack;
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.ChipFrame, AvIcon.Focus2, muted, false,
                    Closing(() => { if (!MapFocus.ToAirTrack(dTarget, true)) Focus(ground, true); })));
            }
            else
            {
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.ChipFrame, AvIcon.Focus2, muted, false,
                    Closing(() => Focus(ground, true))));
            }
            if (spectator)
            {
                Unit goTo = hasLiveUnit ? unit : null;
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Map.GoToUnit, AvIcon.Camera, muted, false,
                    Closing(() => GoTo(goTo, ground))));
            }
            if (ZoneOffered)
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.MapLzShort, AvIcon.Parachute, muted, false,
                    Closing(() => SetLandingZone(ground))));
        }
        else if (airbase != null)
        {
            Airbase ab = airbase.airbase;
            FactionMode side = ab != null ? DynamicMap.GetFactionMode(ab.CurrentHQ, false) : FactionMode.Spectator;
            Color tone = side == FactionMode.Enemy ? hostile : side == FactionMode.Friendly ? friendly : muted;

            reusableCard.AnchorIcon = AvIcon.Runway;
            reusableCard.Title = FirstLine(airbase.GetInfoText()).ToUpperInvariant();
            reusableCard.Tone = tone;
            reusableCard.BarColor = tone;
            reusableCard.StatusPill = side == FactionMode.Enemy ? MfdStrings.Chrome.ChipFoe
                : side == FactionMode.Friendly ? MfdStrings.Chrome.ChipOwn
                : MfdStrings.Chrome.KindAirbase.ToUpperInvariant();
            reusableCard.StatusPillColor = tone;
            reusableCard.Subline = BuildDistSubline(MfdStrings.Chrome.KindAirbase.ToUpperInvariant(), ground, flown, spectator, out _);

            if (ab != null)
            {
                int rwys = ab.runways != null ? ab.runways.Length : 0;
                int pads = ab.verticalLandingPoints != null ? ab.verticalLandingPoints.Length : 0;
                if (rwys > 0 || pads > 0)
                    AddChip(reusableCard, AvIcon.Runway, rwys.ToString(CultureInfo.InvariantCulture) + "R/" + pads.ToString(CultureInfo.InvariantCulture) + "P", ink);
                if (hq != null && ab.CurrentHQ == hq)
                {
                    AirfieldUse use = AirfieldState.Use(ab, hq);
                    string useTag = use == AirfieldUse.Open ? MfdStrings.Chrome.FilterReady.ToUpperInvariant()
                        : use == AirfieldUse.OutOfAction ? MfdStrings.Chrome.NoDataShort.ToUpperInvariant()
                        : use.ToString().ToUpperInvariant();
                    AddChip(reusableCard, AvIcon.BuildingFactory, useTag, use == AirfieldUse.Open ? ready : caution);
                }
                if (ThreatPictureService.Active != null && hq != null &&
                    ThreatPictureService.Active.IsReady(hq.GetInstanceID()) &&
                    ThreatPictureService.Active.TryGetCoverage(hq.GetInstanceID(), ground.x, ground.z, 1000f, out _, out int rings) && rings > 0)
                    AddChip(reusableCard, AvIcon.Sam, rings.ToString(CultureInfo.InvariantCulture), hostile);
            }

            AirbaseMapIcon target = airbase;
            reusableCard.HasHero = true;
            reusableCard.Hero = new MapContextActionItem(MfdStrings.Chrome.SelectBaseShort, AvIcon.Runway, ready, true, Closing(() =>
            {
                ClearSelection(map);
                if (target != null && target.airbase != null) map.SelectIcon(target.airbase);
            }));

            if (selected > 0)
                AddSecondary(reusableCard, MfdStrings.Chrome.ChipClear + " (" + selected.ToString(CultureInfo.InvariantCulture) + ")", AvIcon.Trash, muted, () =>
                {
                    ClearSelection(map);
                    Echo(MfdStrings.Map.SelectionCleared);
                });

            reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.ChipFrame, AvIcon.Focus2, muted, false,
                Closing(() => Focus(ground, true))));
            if (spectator)
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Map.GoToPlace, AvIcon.Camera, muted, false,
                    Closing(() => GoTo(null, ground))));
            if (ZoneOffered)
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.MapLzShort, AvIcon.Parachute, muted, false,
                    Closing(() => SetLandingZone(ground))));
        }
        else
        {
            Color tone = MapContextRead.Fill(map, ground, mark, rows);
            string fix = TakeRow(MfdStrings.Chrome.CtxKeyFix) ?? MfdStrings.Chrome.NoDataShort;
            string elev = TakeRow(MfdStrings.Chrome.CtxKeyTerrain);
            string hold = TakeRow(MfdStrings.Chrome.CtxKeyGround) ?? MfdStrings.Chrome.HoldUnclaimed;

            reusableCard.AnchorIcon = AvIcon.Crosshair;
            reusableCard.Title = MfdStrings.Chrome.GroundFixUpper;
            reusableCard.Subline = string.IsNullOrEmpty(elev) ? fix : fix + " | " + elev;
            reusableCard.Tone = tone;
            reusableCard.BarColor = tone;
            reusableCard.StatusPill = hold.Length > 10 ? hold.Substring(0, 10).ToUpperInvariant() : hold.ToUpperInvariant();
            reusableCard.StatusPillColor = tone;

            string fromYou = TakeRow(MfdStrings.Chrome.CtxKeyFromYou);
            if (!string.IsNullOrEmpty(fromYou)) AddChip(reusableCard, AvIcon.MapPin, fromYou, ink);
            string etaText = TakeRow(MfdStrings.Chrome.CtxKeyEta);
            if (!string.IsNullOrEmpty(etaText))
            {
                int sp = etaText.IndexOf(' ');
                AddChip(reusableCard, AvIcon.Clock, sp > 0 ? etaText.Substring(0, sp) : etaText, ink);
            }
            string airDef = TakeRow(MfdStrings.Chrome.CtxKeyAirDef);
            if (!string.IsNullOrEmpty(airDef) && airDef != MfdStrings.Chrome.NoDataDash && !airDef.StartsWith("None", StringComparison.OrdinalIgnoreCase))
                AddChip(reusableCard, AvIcon.Sam, MfdStrings.Chrome.ChipAa, hostile);
            string enemy = TakeRow(MfdStrings.Chrome.CtxKeyEnemy);
            if (!string.IsNullOrEmpty(enemy))
                AddChip(reusableCard, AvIcon.AlertTriangle, MfdStrings.Chrome.ChipFoe, hostile);
            string urban = TakeRow(MfdStrings.Chrome.CtxKeyUrban);
            if (!string.IsNullOrEmpty(urban) && reusableCard.Chips.Count < 5)
                AddChip(reusableCard, AvIcon.Building, MfdStrings.Chrome.CtxKeyUrban.ToUpperInvariant(), caution);

            // Hero: top Wingman order -> Set LZ -> Go To -> Zoom.
            int wingSkipped = 0;
            if (hasWing)
            {
                FillWing(null, ground);
                if (actions.Count > 0 && actions[0].Invoke != null)
                {
                    MapMenuAction topWing = actions[0];
                    wingSkipped = 1;
                    reusableCard.HasHero = true;
                    reusableCard.Hero = new MapContextActionItem(topWing.Label, topWing.Icon, friendly, true, topWing.Invoke);
                }
            }
            if (!reusableCard.HasHero && ZoneOffered)
            {
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(TryZone(out _) ? MfdStrings.Map.MoveLz : MfdStrings.Map.LandingZone,
                    AvIcon.Parachute, ready, true, Closing(() => SetLandingZone(ground)));
            }
            else if (!reusableCard.HasHero && spectator)
            {
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(MfdStrings.Map.GoToPlace, AvIcon.Camera, ready, true,
                    Closing(() => GoTo(null, ground)));
            }
            else if (!reusableCard.HasHero)
            {
                reusableCard.HasHero = true;
                reusableCard.Hero = new MapContextActionItem(MfdStrings.Map.ZoomIn, AvIcon.Maximize, ready, true,
                    Closing(() => Focus(ground, true)));
            }

            for (int i = wingSkipped; i < actions.Count && reusableCard.Secondary.Count < 4; i++)
            {
                MapMenuAction wa = actions[i];
                if (string.IsNullOrEmpty(wa.Label) || wa.Invoke == null) continue;
                reusableCard.Secondary.Add(new MapContextActionItem(wa.Label, wa.Icon, friendly, false, wa.Invoke));
            }
            AppendExternalCommandSecondary(reusableCard, ground.x, ground.z, 0, picked);
            if (nearby > 0 && reusableCard.Secondary.Count < 6)
                AddSecondary(reusableCard, MfdStrings.Map.NearbyTracks(nearby), AvIcon.Stack2, friendly, () => SelectNearby(map, click));
            if (selected > 0 && reusableCard.Secondary.Count < 6)
                AddSecondary(reusableCard, MfdStrings.Chrome.ChipClear + " (" + selected.ToString(CultureInfo.InvariantCulture) + ")", AvIcon.Trash, muted, () =>
                {
                    ClearSelection(map);
                    Echo(MfdStrings.Map.SelectionCleared);
                });

            reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.MapCenterShort, AvIcon.CurrentLocation, muted, false,
                Closing(() => Focus(ground, false))));
            reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.MapZoomShort, AvIcon.Maximize, muted, false,
                Closing(() => Focus(ground, true))));
            if (ZoneOffered)
                reusableCard.Footer.Add(new MapContextActionItem(MfdStrings.Chrome.MapLzShort, AvIcon.Parachute, muted, false,
                    Closing(() => SetLandingZone(ground))));
        }

        MapContextCard.ShowVisual(parent, click, reusableCard);
    }

    private static void AddChip(MapContextCardVisual card, AvIcon icon, string text, Color color)
    {
        if (card.Chips.Count >= 5 || string.IsNullOrEmpty(text)) return;
        card.Chips.Add(new MapContextChip(icon, text, color));
    }

    private static void AddSecondary(MapContextCardVisual card, string label, AvIcon icon, Color tint, Action invoke)
    {
        if (card.Secondary.Count >= 6 || string.IsNullOrEmpty(label) || invoke == null) return;
        card.Secondary.Add(new MapContextActionItem(label, icon, tint, false, Closing(invoke)));
    }

    private static void AppendWingSecondary(MapContextCardVisual card, Unit clicked, GlobalPosition ground, Color tint, int maxAdd)
    {
        if (!WingRosterState.MapMenu.Available || card.Secondary.Count >= 6) return;
        actions.Clear();
        wingRows.Clear();
        FillWing(clicked, ground);
        int added = 0;
        for (int i = 0; i < actions.Count && added < maxAdd && card.Secondary.Count < 6; i++)
        {
            MapMenuAction wa = actions[i];
            if (string.IsNullOrEmpty(wa.Label) || wa.Invoke == null) continue;
            card.Secondary.Add(new MapContextActionItem(wa.Label, wa.Icon, tint, false, wa.Invoke));
            added++;
        }
    }

    private static void AppendExternalCommandSecondary(MapContextCardVisual card, float x, float z, int groupId, Color tint)
    {
        if (card.Secondary.Count >= 6) return;
        extraCmdActions.Clear();
        MapContextCard.CollectCommandActions(x, z, groupId, extraCmdActions, Closing);
        for (int i = 0; i < extraCmdActions.Count && card.Secondary.Count < 6; i++)
        {
            MapMenuAction a = extraCmdActions[i];
            if (string.IsNullOrEmpty(a.Label) || a.Invoke == null) continue;
            card.Secondary.Add(new MapContextActionItem(a.Label, a.Icon, tint, false, a.Invoke));
        }
    }

    private static string BuildDistSubline(string prefix, GlobalPosition ground, Aircraft flown, bool spectator, out int etaSec)
    {
        etaSec = -1;
        if (spectator || flown == null) return prefix;
        GlobalPosition own = flown.GlobalPosition();
        float distM = MapFix.Range(own.x, own.z, ground.x, ground.z);
        etaSec = MapFix.EtaSeconds(distM, flown.speed);
        string kmText = AvNum.Fixed(distM * 0.001f, 0) + " KM";
        return prefix + " - " + kmText;
    }

    private static AvIcon ClassIconForUnit(Unit unit)
    {
        if (unit == null) return AvIcon.Crosshair;
        if (unit is Ship) return AvIcon.Ship;
        if (unit is Aircraft ac)
            return ac.definition != null && ac.definition.aircraftParameters != null && ac.definition.aircraftParameters.takeoffSpeed < 5f
                ? AvIcon.Helicopter
                : AvIcon.Plane;
        if (unit.radar is Radar) return AvIcon.RadarDish;
        if (ThreatMapOverlay.GetAaWeaponRange(unit) >= 1000f) return AvIcon.Sam;
        if (unit is GroundVehicle) return AvIcon.Tank;
        return AvIcon.Crosshair;
    }

    private static bool IsFortressUnit(UnitMapIcon icon) =>
        icon != null && icon.unit != null && !string.IsNullOrEmpty(icon.unit.UniqueName) &&
        icon.unit.UniqueName.StartsWith("BoscaliSummer:Fortress:", StringComparison.Ordinal);

    private static void Add(string label, AvIcon icon, Action invoke, bool half = false) =>
        actions.Add(new MapMenuAction { Label = label, Group = group, Icon = icon, Invoke = Closing(invoke), Half = half });

    private static Action Closing(Action invoke) => () =>
    {
        HideMenu();
        invoke?.Invoke();
    };

    private static void AddClear(DynamicMap map, int selected)
    {
        if (selected <= 0) return;
        Add(MfdStrings.Map.ClearSelection(selected), AvIcon.Trash, () =>
        {
            ClearSelection(map);
            Echo(MfdStrings.Map.SelectionCleared);
        });
    }

    private static void FillWing(Unit clicked, GlobalPosition ground)
    {
        if (!WingRosterState.MapMenu.Available) return;
        int first = actions.Count;
        WingRosterState.MapMenu.Fill(clicked, ground, wingRows, actions);
        for (int i = first; i < actions.Count; i++)
        {
            MapMenuAction a = actions[i];
            a.Invoke = Closing(a.Invoke);
            if (string.IsNullOrEmpty(a.Group)) a.Group = MfdStrings.Chrome.GroupWing;
            actions[i] = a;
        }
    }

    private static string TakeRow(string key)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Key != key) continue;
            string value = rows[i].Value;
            rows.RemoveAt(i);
            return value;
        }
        return null;
    }

    internal static string LegText(GlobalPosition from, GlobalPosition to) =>
        MfdStrings.Chrome.LegKm(
            AvNum.Fixed(MapFix.Bearing(from.x, from.z, to.x, to.z), 0).PadLeft(3, '0'),
            AvNum.Fixed(MapFix.Range(from.x, from.z, to.x, to.z) / 1000f, 1));

    internal static string FromMark(GlobalPosition to) => mark.HasValue ? LegText(mark.Value, to) : null;

    internal const string MarkOwner = "boscali.map.mark";
    internal enum MarkTool { None, Range, Zone, Fix }
    private static MarkTool markTool;
    private static bool markPress;

    internal static MarkTool ArmedMark => MapPicker.IsOwner(MarkOwner) ? markTool : MarkTool.None;

    internal static GlobalPosition? Mark => mark;
    internal static GlobalPosition? Cursor => cursor;

    internal static bool ZoneOffered => LandingZoneState.Available;

    internal static bool Zoned => TryZone(out _);

    internal static void ArmMark(MarkTool tool)
    {
        if (ArmedMark == tool || tool == MarkTool.None) { MapPicker.Disarm(MarkOwner); return; }
        string prompt = tool == MarkTool.Range ? MfdStrings.Chrome.PromptRangeMark
            : tool == MarkTool.Zone ? MfdStrings.Chrome.PromptLandingZone : MfdStrings.Chrome.PromptCopyFix;
        if (!MapPicker.TryArm(MarkOwner, MapPicker.GestureRight, prompt)) { Echo(MfdStrings.Map.TheMapIsBusyWithAnotherPick); return; }
        markTool = tool;
        markPress = false;
    }

    internal static void ClearMarks()
    {
        mark = null;
        if (LandingZoneState.Available) LandingZoneState.ClearLocal();
        Echo(MfdStrings.Map.RangeMarkAndLandingZoneCleared);
    }

    private static void TickMarkTool(DynamicMap map)
    {
        if (ArmedMark == MarkTool.None) { markPress = false; return; }
        if (MapTool.CancelPressed()) { MapPicker.Disarm(MarkOwner); return; }
        if (Input.GetMouseButtonDown(MapTool.Button))
        {
            rightStart = Input.mousePosition;
            markPress = !MapTool.Typing() && !MapUiPointer.OverControls() && MapUiPointer.Contains(map.mapBackground.rectTransform, rightStart);
        }
        if (!markPress || !Input.GetMouseButtonUp(MapTool.Button)) return;
        markPress = false;
        if (!MapTool.IsClick(rightStart, Input.mousePosition) || !map.TryGetCursorCoordinates(out GlobalPosition ground)) return;
        MarkTool tool = markTool;
        MapPicker.Disarm(MarkOwner);
        if (tool == MarkTool.Range) SetMark(ground);
        else if (tool == MarkTool.Zone) SetLandingZone(ground);
        else
        {
            GUIUtility.systemCopyBuffer = "X " + AvNum.Fixed(ground.x, 0) + "  Z " + AvNum.Fixed(ground.z, 0);
            Echo(MfdStrings.Map.GroundFixCopied);
        }
    }

    private static bool TryZone(out GlobalPosition point)
    {
        point = default;
        return LandingZoneState.Available && LandingZoneState.TryGetLocal(out point);
    }

    private static void SetLandingZone(GlobalPosition point)
    {
        if (LandingZoneState.Available) LandingZoneState.SetLocal(point);
        Echo(MfdStrings.Map.LandingZoneSetParatroopersAndGlidersAim);
    }

    private static void ClearLandingZone()
    {
        if (LandingZoneState.Available) LandingZoneState.ClearLocal();
        Echo(MfdStrings.Map.LandingZoneCleared);
    }

    private static void SetMark(GlobalPosition point)
    {
        mark = point;
        Echo(MfdStrings.Map.RangeMarkSetCursorLineReadsFrom);
    }

    private static void DrawMark(DynamicMap map)
    {
        RectTransform viewport = map.mapBackground.rectTransform;
        RectTransform sheet = mark.HasValue ? MfdTerrainRelief.MapImageRect(map.mapImage) : null;
        Vector2 point = default;
        Vector3 local = default;
        bool projected = sheet != null && (MfdTerrainRelief.IsDrawing
            ? MfdTerrainRelief.TryProject(mark.Value.x, mark.Value.z, sheet.rect, out point)
            : map.mapDisplayFactor > 0f && FlatPoint(mark.Value, map.mapDisplayFactor, out point));
        bool shown = projected && viewport.rect.Contains(local = viewport.InverseTransformPoint(sheet.TransformPoint(point)));
        if (!shown)
        {
            AvBind.Active(markGlyph, false);
            return;
        }
        if (markGlyph == null || markGlyph.parent != viewport)
        {
            if (markGlyph != null) Object.Destroy(markGlyph.gameObject);
            TMP_Text glyph = AvIcons.Make(viewport, AvIcon.Crosshair, 22f,
                AvStyleHost.FuiColor("select", AvTheme.Accent));
            glyph.name = "NOAvionics.MapMark";
            glyph.raycastTarget = false;
            markGlyph = glyph.rectTransform;
            AvLay.Nest(markGlyph, false);
            markGlyph.sizeDelta = new Vector2(26f, 26f);
        }
        AvBind.Active(markGlyph, true);
        Vector3 markPos = new Vector3(local.x, local.y, 0f);
        if (markGlyph.localPosition != markPos) markGlyph.localPosition = markPos;
    }

    // The comms layer draws the zone when it is on the map; otherwise the zone would leave no mark at all.
    private static void DrawZone(DynamicMap map)
    {
        RectTransform viewport = map.mapBackground.rectTransform;
        bool commsDraws = CommsState.PlotScreen.Available && CommsState.PlotScreen.ShowOnMap;
        RectTransform sheet = !commsDraws && TryZone(out _) ? MfdTerrainRelief.MapImageRect(map.mapImage) : null;
        Vector2 point = default;
        Vector3 local = default;
        bool shown = false;
        if (sheet != null && TryZone(out GlobalPosition zone) && map.mapDisplayFactor > 0f && FlatPoint(zone, map.mapDisplayFactor, out point))
            shown = viewport.rect.Contains(local = viewport.InverseTransformPoint(sheet.TransformPoint(point)));
        if (!shown)
        {
            AvBind.Active(zoneGlyph, false);
            return;
        }
        if (zoneGlyph == null || zoneGlyph.parent != viewport)
        {
            if (zoneGlyph != null) Object.Destroy(zoneGlyph.gameObject);
            TMP_Text glyph = AvIcons.Make(viewport, AvIcon.Parachute, 22f, AvTheme.Friendly);
            glyph.name = "NOAvionics.MapLandingZone";
            glyph.raycastTarget = false;
            zoneGlyph = glyph.rectTransform;
            AvLay.Nest(zoneGlyph, false);
            zoneGlyph.sizeDelta = new Vector2(26f, 26f);
        }
        AvBind.Active(zoneGlyph, true);
        Vector3 zonePos = new Vector3(local.x, local.y, 0f);
        if (zoneGlyph.localPosition != zonePos) zoneGlyph.localPosition = zonePos;
    }

    private static bool FlatPoint(GlobalPosition world, float factor, out Vector2 point)
    {
        point = new Vector2(world.x, world.z) * factor;
        return float.IsFinite(point.x) && float.IsFinite(point.y);
    }

    private static void HoldPause()
    {
        pauseHeld = !Application.isBatchMode &&
            ((MapPicker.IsBusy && !MapPicker.IsOwner(MapPicker.WingPoint)) || MapContextCard.Visible);
        PauseKey.Hold(PauseOwner, pauseHeld);
    }

    private static void ReleasePause()
    {
        pauseHeld = false;
        PauseKey.Hold(PauseOwner, false);
    }

    private static void DrawBanner(DynamicMap map)
    {
        string prompt = MapPicker.IsBusy ? MapPicker.Prompt : null;
        RectTransform viewport = map.mapBackground.rectTransform;
        if (string.IsNullOrEmpty(prompt) || MfdMapControls.Shown)
        {
            AvBind.Active(banner, false);
            return;
        }
        if (banner == null || banner.parent != viewport) BuildBanner(viewport);

        if (AvBind.Active(banner, true))
        {
            banner.SetAsLastSibling();
        }

        Vector2 nextBannerPos = new Vector2(Mathf.Max(8f, (viewport.rect.width - BannerWidth) * .5f), 14f + BannerHeight);
        if (banner.anchoredPosition != nextBannerPos) banner.anchoredPosition = nextBannerPos;
        if (prompt == bannerPrompt) return;
        bannerPrompt = prompt;
        AvText.Set(bannerWhat, prompt);
    }

    private static void BuildBanner(RectTransform viewport)
    {
        if (banner != null) Object.Destroy(banner.gameObject);
        var go = new GameObject("NOAvionics.MapToolBanner", typeof(RectTransform));
        banner = go.GetComponent<RectTransform>();
        banner.SetParent(viewport, false);
        AvLay.Nest(banner, false);
        banner.anchorMin = banner.anchorMax = new Vector2(0f, 0f);
        banner.pivot = new Vector2(0f, 1f);
        banner.sizeDelta = new Vector2(BannerWidth, BannerHeight);
        Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
        AvFrame back = MfdChromeLay.Panel(banner, "Back", new Rect(0f, 0f, BannerWidth, BannerHeight),
            AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.94f), caution, AvChamfer.Diagonal(5f));
        back.raycastTarget = false;
        MfdChromeLay.Rule(banner, "Rail", new Rect(1f, -5f, 3f, BannerHeight - 10f), caution).raycastTarget = false;
        bannerWhat = AvText.Make(banner, "What", AvTextRole.Head, "", TextAlignmentOptions.Center);
        MfdChromeLay.Place(bannerWhat.rectTransform, new Rect(10f, -3f, BannerWidth - 20f, 19f));
        bannerWhat.color = caution;
        bannerWhat.raycastTarget = false;
        AvText.Fit(bannerWhat, false);
        TMP_Text how = AvText.Make(banner, "How", AvTextRole.Micro,
            MfdStrings.Map.RightClickPlacesEscCancelsLeftButton, TextAlignmentOptions.Center);
        MfdChromeLay.Place(how.rectTransform, new Rect(10f, -23f, BannerWidth - 20f, 13f));
        how.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        how.raycastTarget = false;
        AvText.Fit(how, false);
        bannerPrompt = null;
    }

    private static void Focus(GlobalPosition ground, bool zoom)
    {
        ReliefNavigator.Focus(ground, zoom);
        Echo(zoom ? MfdStrings.Map.AreaFramed : MfdStrings.Map.ViewCentered);
    }

    private static void GoTo(Unit unit, GlobalPosition ground)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (cameras == null) return;
        if (unit != null && !unit.disabled && (!GameManager.GetLocalHQ(out FactionHQ hq) ||
            unit.NetworkHQ == null || hq == unit.NetworkHQ || hq.IsTargetPositionAccurate(unit, 100f)))
        {
            cameras.SetFollowingUnit(unit);
            Echo(MfdStrings.Map.CameraOnUnit);
            return;
        }
        Vector3 point = ground.ToLocalPosition();
        if (Physics.Raycast(new Vector3(point.x, 12000f, point.z), Vector3.down, out RaycastHit hit, 24000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            point.y = hit.point.y;

        Quaternion look = Quaternion.Euler(30f, cameras.transform.eulerAngles.y, 0f);
        cameras.FocusPosition(point, look, 400f);
        Echo(MfdStrings.Map.CameraMoved);
    }

    private static void SelectTrack(DynamicMap map, Unit unit, bool add)
    {
        if (map == null || unit == null || unit.disabled || Excluded(unit)) return;
        if (GameAccess.TryGetLiveLocalAircraft(out Aircraft localAircraft, allowEjected: true) && unit == localAircraft) return;
        if (add && IsSelected(map, unit)) Deselect(map, unit);
        else
        {
            if (!add) ClearSelection(map);
            Select(map, unit);
        }
        int selectedCount = map.selectedIcons?.Count ?? 0;
        Echo(MfdStrings.Chrome.TracksSelected(selectedCount));
    }

    internal static void FrameSelection()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.selectedIcons == null) return;
        GameManager.GetLocalHQ(out FactionHQ hq);
        float x = 0f, z = 0f;
        int n = 0;
        for (int i = 0; i < map.selectedIcons.Count; i++)
        {
            if (!(map.selectedIcons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled) continue;
            GlobalPosition at;
            if (hq == null || icon.unit.NetworkHQ == hq) at = icon.unit.GlobalPosition();
            else if (!hq.TryGetKnownPosition(icon.unit, out at)) continue;
            x += at.x;
            z += at.z;
            n++;
        }
        if (n == 0 || !MapFocus.To(x / n, z / n, n == 1)) return;
        Echo(n == 1 ? MfdStrings.Map.ViewOnTheTrack : MfdStrings.Map.ViewOnTracks(n));
    }

    internal static void SelectSameType()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.selectedIcons == null) return;
        for (int i = 0; i < map.selectedIcons.Count; i++)
        {
            if (!(map.selectedIcons[i] is UnitMapIcon icon) || icon.unit == null) continue;
            SelectVisibleType(map, icon.unit);
            return;
        }
    }

    private static void SelectVisibleType(DynamicMap map, Unit exemplar)
    {
        if (map == null || exemplar == null || exemplar.definition == null || map.mapIcons == null) return;
        candidates.Clear();
        CollectVisibleType(map, exemplar);
        ClearSelection(map);
        for (int i = 0; i < candidates.Count; i++) Select(map, candidates[i]);
        Echo(MfdStrings.Chrome.TracksSelected(candidates.Count));
    }

    private static int CountVisibleType(DynamicMap map, Unit exemplar)
    {
        if (map == null || exemplar == null || exemplar.definition == null || map.mapIcons == null) return 0;
        candidates.Clear();
        CollectVisibleType(map, exemplar);
        int count = candidates.Count;
        candidates.Clear();
        return count;
    }

    private static void CollectVisibleType(DynamicMap map, Unit exemplar)
    {
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
        for (int i = 0; i < limit && candidates.Count < MaximumSelected; i++)
        {
            if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon) ||
                icon.unit.definition != exemplar.definition ||
                icon.unit.NetworkHQ != exemplar.NetworkHQ) continue;
            if (MapUiPointer.Contains(map.mapBackground.rectTransform, IconScreen(icon))) candidates.Add(icon.unit);
        }
    }

    private static int CountNearby(DynamicMap map, Vector2 screen)
    {
        if (map.mapIcons == null) return 0;
        int count = 0;
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
        for (int i = 0; i < limit; i++)
        {
            if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
            if ((IconScreen(icon) - screen).sqrMagnitude <= 28f * 28f) count++;
        }
        return count;
    }

    private static void SelectNearby(DynamicMap map, Vector2 screen)
    {
        candidates.Clear();
        if (map.mapIcons != null)
        {
            GameManager.GetLocalAircraft(out Aircraft localAircraft);
            int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
            for (int i = 0; i < limit && candidates.Count < MaximumSelected; i++)
            {
                if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
                if ((IconScreen(icon) - screen).sqrMagnitude <= 28f * 28f)
                    candidates.Add(icon.unit);
            }
        }
        ClearSelection(map);
        for (int i = 0; i < candidates.Count; i++) Select(map, candidates[i]);
        Echo(MfdStrings.Map.NearbyTracksSelected(candidates.Count));
    }

    private static AirbaseMapIcon AirbaseAt(DynamicMap map, Vector2 screen)
    {
        if (MfdTerrainRelief.IsDrawing) return SatelliteOverlay.TargetAt(map, screen) as AirbaseMapIcon;
        AirbaseMapIcon marked = MapAirfields.FlatAt(map, screen);
        if (marked != null) return marked;
        AirbaseMapIcon nearest = null;
        float best = 22f * 22f;
        if (map.airbaseIconLookup == null) return null;
        foreach (AirbaseMapIcon icon in map.airbaseIconLookup.Values)
        {
            if (icon == null || icon.airbase == null || icon.iconImage == null || !icon.iconImage.isActiveAndEnabled) continue;
            Vector2 point = IconScreen(icon);
            float distance = (point - screen).sqrMagnitude;
            if (distance >= best) continue;
            nearest = icon;
            best = distance;
        }
        return nearest;
    }

    private static int contactCacheFrame = -1;
    private static DynamicMap contactCacheMap;
    private static Vector2 contactCacheScreen;
    private static UnitMapIcon contactCacheResult;

    private static UnitMapIcon ContactAt(DynamicMap map, Vector2 screen)
    {
        if (map == null) return null;
        int frame = Time.frameCount;
        if (frame == contactCacheFrame && ReferenceEquals(map, contactCacheMap) &&
            (screen - contactCacheScreen).sqrMagnitude <= 0.25f)
        {
            if (ReferenceEquals(contactCacheResult, null) ||
                (contactCacheResult != null && contactCacheResult.unit != null && !contactCacheResult.unit.disabled))
                return contactCacheResult;
        }
        UnitMapIcon found = FindContactAt(map, screen);
        contactCacheFrame = frame;
        contactCacheMap = map;
        contactCacheScreen = screen;
        contactCacheResult = found;
        return found;
    }

    private static UnitMapIcon FindContactAt(DynamicMap map, Vector2 screen)
    {
        if (MfdTerrainRelief.IsDrawing)
        {
            UnitMapIcon picked = SatelliteOverlay.TargetAt(map, screen) as UnitMapIcon;
            return SatelliteOverlay.Mode == SatelliteMode.Tactical
                ? PreferSelectedContact(map, screen, picked)
                : picked;
        }
        UnitMapIcon nearest = null;
        float best = ContactRadius * ContactRadius;
        if (map.mapIcons == null) return null;
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
        // One canvas for the whole scan: IconScreen re-reads it from Unity for every icon.
        Camera eye = MapUiPointer.UiCamera(map.maximizedMapCanvas);
        for (int i = 0; i < limit; i++)
        {
            // Distance first: Pickable runs the vanilla exclusion filters, worth paying only for icons under the cursor.
            if (!(map.mapIcons[i] is UnitMapIcon icon) || icon.iconImage == null) continue;
            Vector3 iconPos = icon.iconImage.transform.position;
            Vector2 pt = eye == null ? new Vector2(iconPos.x, iconPos.y) : RectTransformUtility.WorldToScreenPoint(eye, iconPos);
            float dx = pt.x - screen.x, dy = pt.y - screen.y;
            float distance = dx * dx + dy * dy;
            if (distance >= best || !Pickable(icon, localAircraft, out _)) continue;
            best = distance;
            nearest = icon;
        }
        return PreferSelectedContact(map, screen, nearest);
    }

    private static UnitMapIcon PreferSelectedContact(DynamicMap map, Vector2 screen, UnitMapIcon picked)
    {
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0) return picked;
        if (picked != null && picked.isSelected) return picked;
        GameManager.GetLocalAircraft(out Aircraft localAircraft);
        float bestSq = ContactRadius * ContactRadius;
        UnitMapIcon bestSelected = null;
        int limit = Mathf.Min(map.selectedIcons.Count, MaximumSelected);
        for (int i = 0; i < limit; i++)
        {
            if (!Pickable(map.selectedIcons[i], localAircraft, out UnitMapIcon icon)) continue;
            float dSq = (IconScreen(icon) - screen).sqrMagnitude;
            if (dSq >= bestSq) continue;
            bestSq = dSq;
            bestSelected = icon;
        }
        if (bestSelected == null) return picked;
        if (picked == null) return bestSelected;
        float pickedDist = Vector2.Distance(IconScreen(picked), screen);
        float selectedDist = Mathf.Sqrt(bestSq);
        return MapClickRules.PreferSelectedPick(selectedDist, true, pickedDist, false, 4f) ? bestSelected : picked;
    }

    private static bool Pickable(MapIcon mapIcon, Aircraft localAircraft, out UnitMapIcon icon)
    {
        icon = mapIcon as UnitMapIcon;
        return icon != null && icon.unit != null && icon.unit != localAircraft && !icon.unit.disabled &&
               icon.iconImage != null && icon.gameObject.activeInHierarchy && icon.iconImage.gameObject.activeInHierarchy &&
               icon.iconImage.enabled && !Excluded(icon.unit);
    }

    private static Canvas cachedIconCanvas;

    private static Vector2 IconScreen(MapIcon icon)
    {
        if (cachedIconCanvas == null || !cachedIconCanvas.isActiveAndEnabled)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            cachedIconCanvas = map != null && map.maximizedMapCanvas != null
                ? map.maximizedMapCanvas
                : icon.GetComponentInParent<Canvas>();
        }
        Camera camera = MapUiPointer.UiCamera(cachedIconCanvas);
        return RectTransformUtility.WorldToScreenPoint(camera, icon.iconImage.transform.position);
    }

    private static bool Excluded(Unit unit)
    {
        TargetListSelector selector = SceneSingleton<TargetListSelector>.i;
        return selector != null && selector.CheckExclusions(unit);
    }

    private static void DrawBox(Canvas canvas, Vector2 start, Vector2 end, MapBoxMode mode)
    {
        RectTransform parent = canvas.transform as RectTransform;
        if (parent == null || !ToCanvas(parent, start, out Vector2 a) ||
            !ToCanvas(parent, end, out Vector2 b)) return;
        if (box == null)
        {
            var go = new GameObject("NOAvionics.SelectionBox", typeof(RectTransform), typeof(CanvasRenderer));
            box = go.GetComponent<RectTransform>();
            box.SetParent(parent, false);
            AvLay.Nest(box, false);
            box.anchorMin = box.anchorMax = box.pivot = Vector2.zero;
            AvFrame frame = go.AddComponent<AvFrame>();
            frame.Chamfer = AvChamfer.All(0f);
            frame.Stroke = 1.5f;
            frame.raycastTarget = false;

            if (mode == MapBoxMode.Drop)
                frame.Paint(AvStyleHost.FuiColor("caution", AvTheme.Warning).WithAlpha(.1f), AvStyleHost.FuiColor("caution", AvTheme.Warning));
            else
                frame.Paint(AvStyleHost.FuiColor("info", AvTheme.RailInfo).WithAlpha(.13f), AvStyleHost.FuiColor("select", AvTheme.Accent));
        }
        box.anchoredPosition = Vector2.Min(a, b);
        box.sizeDelta = new Vector2(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
        box.SetAsLastSibling();
    }

    private static bool ToCanvas(RectTransform parent, Vector2 screen, out Vector2 point)
    {
        Canvas canvas = parent.GetComponentInParent<Canvas>();
        Camera camera = MapUiPointer.UiCamera(canvas);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen,
                camera, out Vector2 local))
        {
            point = default;
            return false;
        }
        point = local + Vector2.Scale(parent.rect.size, parent.pivot);
        return true;
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return MfdStrings.Map.Track;
        int end = text.IndexOf('\n');
        if (end < 0) end = text.Length;
        return text.Substring(0, Mathf.Min(end, 31));
    }

    internal static MapBoxMode BoxModeNow() => MapClickRules.BoxMode(ControlHeld(), ShiftHeld(),
        CommandSettings.Current?.MapLeftDragBox?.Value == true);

    internal static bool BoxDrag() => BoxModeNow() != MapBoxMode.None;

    private static bool Flying(out CombatHUD hud)
    {
        hud = SceneSingleton<CombatHUD>.i;
        return hud != null && hud.aircraft != null && !hud.aircraft.disabled;
    }

    private static bool IsSelected(DynamicMap map, Unit unit)
    {
        for (int i = 0; i < map.selectedIcons.Count; i++)
            if (map.selectedIcons[i] is UnitMapIcon icon && icon.unit == unit) return true;
        return false;
    }

    private static void Select(DynamicMap map, Unit unit)
    {
        if (unit == null || IsSelected(map, unit) || Excluded(unit)) return;
        if (Flying(out CombatHUD hud))
        {
            hud.SelectUnit(unit);
            if (!MfdTerrainRelief.IsDrawing || IsSelected(map, unit)) return;
        }
        // The satellite can inspect a visible map contact outside the cockpit marker list.
        map.SelectIcon(unit);
    }

    private static void Deselect(DynamicMap map, Unit unit)
    {
        if (unit == null) return;
        if (Flying(out CombatHUD hud) && hud.GetTargetList().Contains(unit)) hud.DeSelectUnit(unit);
        else map.DeselectIcon(unit);
    }

    internal static void ClearSelection(DynamicMap map)
    {
        if (map == null) return;
        if (Flying(out CombatHUD hud)) hud.DeselectAll(false);
        map.UnselectAll();
    }

    internal static void ClearSelectionTool()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        ClearSelection(map);
        Echo(MfdStrings.Map.SelectionCleared);
    }

    internal static bool ControlHeld() => Input.GetKey(KeyCode.LeftControl) ||
        Input.GetKey(KeyCode.RightControl);
    internal static bool ShiftHeld() => Input.GetKey(KeyCode.LeftShift) ||
        Input.GetKey(KeyCode.RightShift);

    private static bool TryForwardFireControlClick(DynamicMap map, Vector2 screenPoint, Unit iconUnit)
    {
        if (!UnitControlState.IsFireControlMapActive || fireControlConsumedFrame == Time.frameCount)
            return false;
        if (map == null || map.mapBackground == null || MapUiPointer.OverControls() || MapTool.Typing())
            return false;
        if (!MapUiPointer.Contains(map.mapBackground.rectTransform, screenPoint))
            return false;

        Unit clickedUnit = iconUnit != null && !iconUnit.disabled ? iconUnit : null;
        if (clickedUnit == null)
        {
            UnitMapIcon contact = ContactAt(map, screenPoint);
            if (contact != null && contact.unit != null && !contact.unit.disabled)
                clickedUnit = contact.unit;
        }

        if (!map.TryGetCursorCoordinates(out GlobalPosition worldPos))
        {
            if (clickedUnit == null) return false;
            worldPos = clickedUnit.GlobalPosition();
        }

        if (!UnitControlState.TryConsumeFireControlMapClick(worldPos, clickedUnit))
            return false;

        fireControlConsumedFrame = Time.frameCount;
        fireControlPress = false;
        fireControlButton = -1;
        HideMenu();
        return true;
    }

    internal static AvIcon IconForControl(UnitControlAction action)
    {
        if (action.IsRelease) return AvIcon.ArrowBackUp;
        switch (action.Kind)
        {
            case UnitControlKind.GroundVehicle: return AvIcon.Tank;
            case UnitControlKind.Ship: return AvIcon.Ship;
            case UnitControlKind.Emplacement: return AvIcon.Crosshair;
            case UnitControlKind.Aircraft: return AvIcon.Plane;
            default: return AvIcon.Pilot;
        }
    }

    internal static void InvokeUnitControl(Unit unit, bool isRelease, string releaseReason = "map-menu")
    {
        if (isRelease)
        {
            UnitControlState.ReleaseControl(releaseReason);
            MfdMapControls.RequestRefresh();
            return;
        }
        if (unit != null && !unit.disabled && UnitControlState.RequestPossess(unit))
            MfdMapControls.RequestRefresh();
    }

    private static bool BoxBlocked() => CommsState.BlocksBoxSelection ||
        UnitControlState.IsFireControlMapActive;

    internal static void Echo(string value)
    {
        feedback = value;
        feedbackUntil = Time.unscaledTime + 2f;
    }

    internal static bool Typing() => MapTool.Typing();

    private static void CancelBox()
    {
        boxPress = false;
        boxDragged = false;
        if (box != null) Object.Destroy(box.gameObject);
        box = null;
    }

    private static void HideMenu() => MapContextCard.Hide();

    internal static void Reset()
    {
        Restore();
        MapAirfields.DestroyFlat();
        DroneMapTracks.Reset();
        MapContextCard.Destroy();
        if (banner != null) Object.Destroy(banner.gameObject);
        banner = null;
        bannerWhat = null;
        bannerPrompt = null;
        MapSelectionDeck.Reset();
        MfdFieldLog.Reset();
        ReliefMapHud.Reset();
        MapCursorCue.Reset();
        mark = null;
        cursor = null;
    }

    internal static void Restore()
    {
        SelectionArea.Reset();
        CancelBox();
        HideMenu();
        MapPicker.Disarm(MarkOwner);
        ReleasePause();
        MapSelectionDeck.Hide();
        MfdFieldLog.Hide();
        ReliefMapHud.Hide();
        MapCursorCue.Hide();
        DroneMapTracks.Hide();
        MapAirfields.HideFlat();
        AvBind.Active(banner, false);
        if (markGlyph != null) Object.Destroy(markGlyph.gameObject);
        markGlyph = null;
        if (zoneGlyph != null) Object.Destroy(zoneGlyph.gameObject);
        zoneGlyph = null;
        cachedIconCanvas = null;
        contactCacheFrame = -1;
        contactCacheMap = null;
        contactCacheResult = null;
        lastFlatTooltipIcon = null;
        rows.Clear();
        wingRows.Clear();
        rightPress = false;
        clearPress = false;
        fireControlPress = false;
        fireControlButton = -1;
        fireControlConsumedFrame = -1;
        flatClickTime = -1f;
        boxReleaseFrame = -1;
        candidates.Clear();
        actions.Clear();
        feedback = null;
        feedbackUntil = 0f;
    }
}

internal sealed class UnitHitTarget : MonoBehaviour, IPointerClickHandler,
    IPointerEnterHandler, IPointerExitHandler
{
    internal UnitMapIcon Icon;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            MfdMapInteractions.HandleUnitClick(Icon, true);
    }
    public void OnPointerEnter(PointerEventData eventData)
    { DynamicMap map = SceneSingleton<DynamicMap>.i; if (map != null) map.DisplayTooltip(Icon); }
    public void OnPointerExit(PointerEventData eventData)
    { DynamicMap map = SceneSingleton<DynamicMap>.i; if (map != null) map.HideTooltip(); }
}
