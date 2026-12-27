using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

internal static class MfdMapInteractions
{
    private const float ContactRadius = 18f;
    private const int MaximumScannedIcons = 2048;
    private const int MaximumSelected = 128;
    private const float BannerWidth = 470f, BannerHeight = 40f;

    private static readonly List<Unit> candidates = new List<Unit>(MaximumSelected);
    private static readonly List<MapMenuAction> actions = new List<MapMenuAction>(16);
    private static readonly List<MapMenuRow> rows = new List<MapMenuRow>(12), wingRows = new List<MapMenuRow>(4);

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
    private static bool rightStrOrder;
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
        StrCommanderController.TakesRightClick(map),
        WingRosterState.MapMenu.TakesRightClick,
        NativeCommands(map));

    private static bool NativeCommands(DynamicMap map)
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
        bool overContact = !shiftHeld && ContactAt(map, Input.mousePosition) != null;
        return MapClickRules.NativeCommandApplies(
            GameManager.gameState == GameState.Editor,
            hasFriendlyCommandable,
            shiftHeld,
            overContact);
    }

    internal static bool BlockNativeControls(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return false;
        if (StrCommanderController.BlocksNativeControls(map)) return true;
        if (Input.GetMouseButtonDown(1)) return RightRule(map) != MapRightClick.Native;
        if (boxPress && (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))) return true;
        return (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0)) && BoxDrag() &&
            !BoxBlocked() && !MapUiPointer.OverControls() &&
            map.TryGetCursorCoordinates(out _);
    }

    internal static bool BlockIconClick() => DynamicMap.mapMaximized &&
        (StrCommanderController.BlocksUnitClick() || fireControlConsumedFrame == Time.frameCount || EndsRegion());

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
        if (!MapUiPointer.OverControls() && map.TryGetCursorCoordinates(out GlobalPosition pointer)) cursor = pointer;
        TickMarkTool(map);

        if (UnitControlState.IsFireControlMapActive)
        {
            HideMenu();
            rightPress = false;
            rightStrOrder = false;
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
            rightStrOrder = false;
        }
        if (BoxBlocked()) CancelBox();
        if (MapTool.CancelPressed())
        {
            SelectionArea.Cancel();
            MapCursorCue.Hide();
            CancelBox();
            HideMenu();
            rightPress = false;
            rightStrOrder = false;
            return;
        }

        if (Input.GetMouseButtonDown(1))
        {
            bool onMenu = ContainsMenu(Input.mousePosition);
            if (!onMenu) HideMenu();
            rightStart = Input.mousePosition;

            MapRightClick rule = RightRule(map);
            bool overMap = !onMenu && !StrCommanderController.IsOverUiChrome(rightStart) &&
                MapUiPointer.Contains(map.mapBackground.rectTransform, rightStart);
            rightStrOrder = overMap && rule == MapRightClick.StrOrder;
            rightPress = overMap && rule == MapRightClick.Card && !MapUiPointer.OverControls();
        }
        if (Input.GetMouseButtonUp(1))
        {
            GlobalPosition point = default;
            if (rightStrOrder)
            {
                rightStrOrder = false;
                rightPress = false;
                if (!MapPicker.IsBusy && !ReliefNavigator.BlockContextClick() &&
                    MapTool.IsClick(rightStart, Input.mousePosition))
                {
                    if (CommandOverlayState.ActiveStrTool != StrMapTool.None || StrCommanderController.IsDragging)
                        StrCommanderController.HandleRightClick(map, default, rightStart);
                    else if (!StrCommanderController.IsOverUiChrome(Input.mousePosition) &&
                             StrCommanderController.TryGetWorldAtCursor(map, out point))
                        StrCommanderController.HandleRightClick(map, point, rightStart);
                }
            }
            else
            {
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
                    if (open) ShowMenuAt(map, point, click, rightStart);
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
            clearPress = StrCommanderController.CommanderUiActive && !ControlHeld() && !ShiftHeld() && !closesCard &&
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
                    MapFocus.To(dblGround.x, dblGround.z, true);
                    Echo(MfdStrings.Map.AreaFramed);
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
            if (MapTool.IsClick(boxStart, Input.mousePosition) && !EndsRegion()) StrCommanderController.ClearSelection();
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
        StrMapHitLayer.HoveredKind != StrMapHitKind.None ||
        CommandOverlayState.ActiveStrTool != StrMapTool.None;

    internal static void SelectRegion(DynamicMap map, Rect region, MapBoxMode mode, SelectionGesture? area = null)
    {
        if (StrCommanderController.SelectGroups(mode, region, area)) return;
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

        int hitFrontId = 0;
        int hitGroupId = 0;
        StrMapHitKind strHitKind = StrMapHitKind.None;
        int strHitId = 0;
        if (StrMapHitLayer.TryPickAt(click, out StrMapHitKind hitKind, out int hitId))
        {
            strHitKind = hitKind;
            strHitId = hitId;
            if (hitKind == StrMapHitKind.Front) hitFrontId = hitId;
            else if (hitKind == StrMapHitKind.Group) hitGroupId = hitId;
        }
        MapContextCard.CollectCommandActions(ground.x, ground.z, hitFrontId, hitGroupId, actions, Closing);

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
        if (droneIndex >= 0)
        {
            title = AircraftCapabilityState.Drones.Name(droneIndex);
            kind = AircraftCapabilityState.Drones.Owns(droneIndex) ? MfdStrings.Chrome.KindOwnDrone : MfdStrings.Chrome.KindTeamDrone;
            tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
            rows.Insert(0, new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyStatus, Value = AircraftCapabilityState.Drones.State(droneIndex), Tone = tone });
        }
        else if (contact != null)
        {
            title = FirstLine(contact.GetInfoText());
            FactionMode side = DynamicMap.GetFactionMode(contact.unit.NetworkHQ, false);
            kind = side == FactionMode.Enemy ? MfdStrings.Chrome.KindHostileTrack : side == FactionMode.Friendly ? MfdStrings.Chrome.KindOwnTrack : MfdStrings.Chrome.KindTrack;
            tone = side == FactionMode.Enemy ? AvStyleHost.FuiColor("danger", AvTheme.Alert)
                : side == FactionMode.Friendly ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly) : AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
            if (contact.unit != null)
            {
                string possessor = UnitControlState.GetPossessorName(contact.unit.persistentID);
                if (!string.IsNullOrEmpty(possessor))
                    rows.Insert(0, new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyCtrl, Value = possessor.ToUpperInvariant(), Tone = AvStyleHost.FuiColor("select", AvTheme.Accent) });
            }
        }
        else if (airbase != null)
        {
            title = FirstLine(airbase.GetInfoText());
            kind = MfdStrings.Chrome.KindAirbase;
        }
        else if (TryPopulateStrReadout(strHitKind, strHitId, rows, out string strTitle, out string strKind, out Color strTone))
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

        if ((contact != null || airbase != null) && strHitKind != StrMapHitKind.None && strHitKind != StrMapHitKind.Zone)
            TryAppendStrCompactRow(strHitKind, strHitId, rows);

        rows.InsertRange(0, wingRows);
        MapContextCard.Show(parent, click, title, kind, tone, rows, actions);
    }

    private static bool TryPopulateStrReadout(
        StrMapHitKind hitKind,
        int hitId,
        List<MapMenuRow> dest,
        out string head,
        out string sub,
        out Color tone)
    {
        head = null;
        sub = null;
        tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        if (hitKind == StrMapHitKind.None || hitKind == StrMapHitKind.Zone || hitId <= 0 || !WarState.Available)
            return false;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color friendly = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);

        switch (hitKind)
        {
            case StrMapHitKind.Group:
                if (snap.Groups != null)
                {
                    for (int i = 0; i < snap.Groups.Length; i++)
                    {
                        WarGroupView g = snap.Groups[i];
                        if (g.Id != hitId) continue;
                        head = g.Name.ToUpperInvariant();
                        sub = MfdStrings.Chrome.KindBattleGroup(StrGeneralSeatModel.GroupTemplateLabel(g.Template).ToUpperInvariant());
                        tone = friendly;
                        int rdy = Mathf.RoundToInt(Mathf.Clamp01(g.Readiness) * 100f);
                        string sector = g.FrontId > 0
                            ? MfdStrings.Chrome.FrontNumber(g.FrontId)
                            : StrGeneralSeatModel.GroupMissionLabel(g.Mission).ToUpperInvariant();
                        dest.Insert(0, new MapMenuRow
                        {
                            Key = MfdStrings.Chrome.CtxKeyGroup,
                            Value = MfdStrings.Chrome.GroupReadout(g.AliveCount, g.MaxCount, sector),
                            Tone = friendly,
                        });
                        dest.Insert(1, new MapMenuRow
                        {
                            Key = MfdStrings.Chrome.CtxKeyReadiness,
                            Value = MfdStrings.Chrome.ReadinessReadout(rdy, StrGeneralSeatModel.GroupStanceShort(g.Stance)),
                            Tone = rdy < 50 ? caution : ink,
                        });
                        return true;
                    }
                }
                return false;

            case StrMapHitKind.AirPackage:
                if (snap.AirPackages != null)
                {
                    for (int i = 0; i < snap.AirPackages.Length; i++)
                    {
                        WarAirPackageView p = snap.AirPackages[i];
                        if (p.Id != hitId) continue;
                        head = p.Callsign.ToUpperInvariant();
                        sub = MfdStrings.Chrome.KindAirPackage(StrGeneralSeatModel.AirPackageKindLabel(p.Kind).ToUpperInvariant());
                        tone = select;
                        string tgt = p.TargetFrontId > 0
                            ? MfdStrings.Chrome.FrontNumber(p.TargetFrontId)
                            : p.TargetZoneId > 0
                                ? StrGeneralSeatModel.ZoneName(in snap, p.TargetZoneId).ToUpperInvariant()
                                : MfdStrings.Chrome.TheaterWord;
                        dest.Insert(0, new MapMenuRow
                        {
                            Key = MfdStrings.Chrome.CtxKeyFlight,
                            Value = MfdStrings.Chrome.FlightReadout(p.AliveCount, p.PlannedCount, StrGeneralSeatModel.AirPhaseLabel(p.Phase)),
                            Tone = select,
                        });
                        dest.Insert(1, new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyTasking, Value = tgt, Tone = ink });
                        return true;
                    }
                }
                return false;

            case StrMapHitKind.Front:
                if (snap.Fronts != null)
                {
                    for (int i = 0; i < snap.Fronts.Count; i++)
                    {
                        WarFrontView f = snap.Fronts[i];
                        if (f.Id != hitId) continue;
                        head = StrGeneralSeatModel.FrontLabel(in snap, f);
                        sub = MfdStrings.Chrome.KindFrontSector(StrGeneralSeatModel.PostureLabel(f.Posture));
                        tone = f.Posture == WarPosture.Breakthrough ? AvStyleHost.FuiColor("danger", AvTheme.Alert)
                            : f.Posture == WarPosture.Advance ? caution
                            : friendly;
                        int trench = Mathf.RoundToInt(StrGeneralSeatModel.ComputeFrontEntrench01(in snap, in f) * 100f);
                        string forces = StrGeneralSeatModel.FrontForces(f.GroupCount, -1, trench);
                        dest.Insert(0, new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyForces, Value = forces, Tone = tone });
                        if (f.Directive.ObjectiveId > 0)
                        {
                            string obj = StrGeneralSeatModel.ZoneName(in snap, f.Directive.ObjectiveId);
                            if (!string.IsNullOrEmpty(obj))
                                dest.Insert(1, new MapMenuRow { Key = MfdStrings.Chrome.CtxKeyObjective, Value = obj.ToUpperInvariant(), Tone = caution });
                        }
                        return true;
                    }
                }
                return false;

            case StrMapHitKind.General:
                if (snap.Generals != null)
                {
                    for (int i = 0; i < snap.Generals.Length; i++)
                    {
                        WarGeneralView g = snap.Generals[i];
                        if (g.Id != hitId) continue;
                        head = g.Name.ToUpperInvariant();
                        sub = MfdStrings.Chrome.KindCommandOfficer;
                        tone = AvStyleHost.FuiColor("picked", AvTheme.Picked);
                        dest.Insert(0, new MapMenuRow
                        {
                            Key = MfdStrings.Chrome.CtxKeyPost,
                            Value = StrGeneralSeatModel.GeneralAttachmentLabel(in snap, in g).ToUpperInvariant(),
                            Tone = tone,
                        });
                        dest.Insert(1, new MapMenuRow
                        {
                            Key = MfdStrings.Chrome.CtxKeyStatus,
                            Value = StrGeneralSeatModel.GeneralStatusLabel(in g),
                            Tone = ink,
                        });
                        return true;
                    }
                }
                return false;

            default:
                return false;
        }
    }

    private static void TryAppendStrCompactRow(StrMapHitKind hitKind, int hitId, List<MapMenuRow> dest)
    {
        if (hitId <= 0 || !WarState.Available) return;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        if (hitKind == StrMapHitKind.Group && snap.Groups != null)
        {
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                WarGroupView g = snap.Groups[i];
                if (g.Id != hitId) continue;
                dest.Insert(0, new MapMenuRow
                {
                    Key = MfdStrings.Chrome.CtxKeyGroup,
                    Value = MfdStrings.Chrome.CompactGroup(g.Name.ToUpperInvariant(), g.AliveCount, g.MaxCount),
                    Tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly),
                });
                return;
            }
        }
        else if (hitKind == StrMapHitKind.AirPackage && snap.AirPackages != null)
        {
            for (int i = 0; i < snap.AirPackages.Length; i++)
            {
                WarAirPackageView p = snap.AirPackages[i];
                if (p.Id != hitId) continue;
                dest.Insert(0, new MapMenuRow
                {
                    Key = MfdStrings.Chrome.CtxKeyAirPkg,
                    Value = MfdStrings.Chrome.CompactAirPkg(p.Callsign.ToUpperInvariant(), StrGeneralSeatModel.AirPackageKindShort(p.Kind), StrGeneralSeatModel.AirPhaseLabel(p.Phase)),
                    Tone = AvStyleHost.FuiColor("select", AvTheme.Accent),
                });
                return;
            }
        }
        else if (hitKind == StrMapHitKind.Front && snap.Fronts != null)
        {
            for (int i = 0; i < snap.Fronts.Count; i++)
            {
                WarFrontView f = snap.Fronts[i];
                if (f.Id != hitId) continue;
                dest.Insert(0, new MapMenuRow
                {
                    Key = MfdStrings.Chrome.CtxKeyFront,
                    Value = MfdStrings.Chrome.CompactFront(StrGeneralSeatModel.FrontLabel(in snap, f), StrGeneralSeatModel.PostureLabel(f.Posture)),
                    Tone = AvStyleHost.FuiColor("caution", AvTheme.Warning),
                });
                return;
            }
        }
    }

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
        markGlyph.localPosition = new Vector3(local.x, local.y, 0f);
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
        zoneGlyph.localPosition = new Vector3(local.x, local.y, 0f);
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

        banner.anchoredPosition = new Vector2(Mathf.Max(8f, (viewport.rect.width - BannerWidth) * .5f), 14f + BannerHeight);
        if (prompt == bannerPrompt) return;
        bannerPrompt = prompt;
        bannerWhat.text = prompt.ToUpperInvariant();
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

    private static UnitMapIcon ContactAt(DynamicMap map, Vector2 screen)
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
            float distance = (RectTransformUtility.WorldToScreenPoint(eye, icon.iconImage.transform.position) - screen).sqrMagnitude;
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
        UnitControlState.IsFireControlMapActive ||
        StrCommanderController.IsDragging ||
        (StrCommanderController.CommanderUiActive && StrCommanderController.LocalCanCommand &&
         CommandOverlayState.ActiveStrTool != StrMapTool.None);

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
        rows.Clear();
        wingRows.Clear();
        rightPress = false;
        rightStrOrder = false;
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
