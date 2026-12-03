using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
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
        private static RectTransform banner;
        private static TMP_Text bannerWhat;
        private static string bannerPrompt;
        private static bool boxPress;
        private static bool boxDragged;
        private static MapBoxMode boxMode;
        private static Vector2 boxStart;
        private static int boxReleaseFrame = -1;
        private static bool rightPress;
        private static Vector2 rightStart;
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

        internal static MapRightClick RightRule(DynamicMap map) => MapClickRules.RightClick(MapPicker.IsBusy,
            ModuleServices.TryGet(out IMapWingMenu wing) && wing.TakesRightClick, NativeCommands(map));

        private static bool NativeCommands(DynamicMap map)
        {
            if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0 || GameManager.gameState == GameState.Editor)
                return false;
            return map.selectedIcons[0] is UnitMapIcon icon && icon.unit != null && !icon.unit.disabled && icon.unit is ICommandable &&
                DynamicMap.GetFactionMode(icon.unit.NetworkHQ, false) == FactionMode.Friendly;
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
            ((boxPress && (boxDragged || !MapTool.IsClick(boxStart, Input.mousePosition))) || boxReleaseFrame == Time.frameCount);

        internal static bool HandleUnitClick(UnitMapIcon icon, bool pointerEvent = false)
        {
            if (!DynamicMap.mapMaximized || (!pointerEvent && !Input.GetMouseButtonUp(0)))
                return false;
            if (BlockIconClick() || ReliefNavigator.BlockIconClick()) return true;
            if (BoxBlocked()) return true;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null || icon == null || icon.unit == null || icon.unit.disabled ||
                Excluded(icon.unit) || !MapUiPointer.Contains(map.mapBackground.rectTransform,
                    Input.mousePosition)) return true;
            if (GameManager.GetLocalAircraft(out Aircraft localAircraft) && icon.unit == localAircraft)
                return true;
            ConsumeClick();

            bool selected = map.selectedIcons.Contains(icon);
            if (Plugin.Settings?.Command?.MapClickAdds?.Value != false || ShiftHeld() || ControlHeld())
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
            Echo((map.selectedIcons?.Count ?? 0) + " TRACKS SELECTED");
            return true;
        }

        internal static void HandleAirbaseClick(AirbaseMapIcon icon)
        {
            if (!MfdTerrainRelief.IsDrawing || BoxBlocked() || BlockIconClick() ||
                ReliefNavigator.BlockIconClick() || icon == null || icon.airbase == null)
                return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null) return;
            ConsumeClick();
            if (ShiftHeld() || ControlHeld())
            {
                if (!map.selectedIcons.Contains(icon)) map.SelectIcon(icon.airbase);
                Echo((map.selectedIcons?.Count ?? 0) + " MAP MARKERS SELECTED");
            }
            else icon.ClickIcon(MapIcon.ClickSource.Mouse);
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
            DrawMark(map);
            DroneMapTracks.Draw(map);
            DrawBanner(map);
            MapSelectionDeck.Tick(map);
            MfdFieldLog.Tick(map);
            ReliefMapHud.Tick(map);
            MapCursorCue.Tick(map);
            if (!MapUiPointer.OverControls() && map.TryGetCursorCoordinates(out GlobalPosition pointer)) cursor = pointer;
            TickMarkTool(map);

            if (MapPicker.IsBusy)
            {
                HideMenu();
                rightPress = false;
            }
            if (BoxBlocked()) CancelBox();
            if (MapTool.CancelPressed())
            {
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

                rightPress = !onMenu && RightRule(map) == MapRightClick.Card &&
                    !MapUiPointer.OverControls() &&
                    MapUiPointer.Contains(map.mapBackground.rectTransform, rightStart);
            }
            if (Input.GetMouseButtonUp(1))
            {
                GlobalPosition point = default;
                bool open = rightPress && !MapPicker.IsBusy && !ReliefNavigator.BlockContextClick() &&
                    MapTool.IsClick(rightStart, Input.mousePosition) &&
                    !MapUiPointer.OverControls() && map.TryGetCursorCoordinates(out point);
                rightPress = false;
                if (open) ShowMenu(map, point, Input.mousePosition);
            }

            if (Input.GetMouseButtonDown(0))
            {
                if (!ContainsMenu(Input.mousePosition)) HideMenu();
                boxMode = BoxModeNow();
                boxPress = boxMode != MapBoxMode.None && !BoxBlocked() && !MapUiPointer.OverControls() &&
                    !MapTool.Typing() && map.TryGetCursorCoordinates(out _);
                boxDragged = false;
                if (boxPress) boxStart = Input.mousePosition;
                else if (!MfdTerrainRelief.IsDrawing && !BoxBlocked() && !MapUiPointer.OverControls() &&
                    !MapTool.Typing() && Configuration.CommandSettingsScope.Current?.MapDoubleClickZoom?.Value != false &&
                    map.TryGetCursorCoordinates(out GlobalPosition dblGround))
                {
                    Vector2 clickPos = Input.mousePosition;
                    bool overIcon = ContactAt(map, clickPos) != null || AirbaseAt(map, clickPos) != null;
                    if (!overIcon && Time.unscaledTime - flatClickTime < .3f &&
                        MapTool.IsClick(flatClickScreen, clickPos))
                    {
                        flatClickTime = -1f;
                        MapFocus.To(dblGround.x, dblGround.z, true);
                        Echo("AREA FRAMED");
                    }
                    else if (!overIcon)
                    {
                        flatClickTime = Time.unscaledTime;
                        flatClickScreen = clickPos;
                    }
                    else flatClickTime = -1f;
                }
            }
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
                    SelectBox(map, new Rect(Mathf.Min(boxStart.x, current.x),
                        Mathf.Min(boxStart.y, current.y), Mathf.Abs(current.x - boxStart.x),
                        Mathf.Abs(current.y - boxStart.y)), boxMode);
                    boxReleaseFrame = Time.frameCount;
                }
                CancelBox();
            }
            else if (boxDragged) DrawBox(map.maximizedMapCanvas, boxStart, current, boxMode);
        }

        private static void SelectBox(DynamicMap map, Rect region, MapBoxMode mode)
        {
            candidates.Clear();
            if (map.mapIcons == null) return;
            GameManager.GetLocalAircraft(out Aircraft localAircraft);
            MapBoxSide side = Configuration.CommandSettingsScope.Current?.MapBoxSide?.Value ?? MapBoxSide.All;
            int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
            for (int i = 0; i < limit; i++)
            {
                if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
                if (!MapClickRules.BoxTakes(side, icon.unit.NetworkHQ != null, icon.unit.NetworkHQ == map.HQ)) continue;
                Vector2 screen = IconScreen(icon);
                if (!region.Contains(screen) ||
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
            Echo(mode == MapBoxMode.Drop ? changed + " TRACKS DROPPED" : changed + " TRACKS ADDED");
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
            MapBoxSide side = Configuration.CommandSettingsScope.Current?.MapBoxSide?.Value ?? MapBoxSide.All;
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

        private static void ShowMenu(DynamicMap map, GlobalPosition ground, Vector2 click)
        {
            HideMenu();
            RectTransform parent = map.maximizedMapCanvas.transform as RectTransform;
            if (parent == null) return;
            UnitMapIcon contact = ContactAt(map, click);
            AirbaseMapIcon airbase = contact == null ? AirbaseAt(map, click) : null;
            Unit droneTrack = contact != null ? contact.unit : null;
            Unit droneAtCursor = DroneMapTracks.At(click, ContactRadius, out float droneDistance);
            if (airbase == null && droneAtCursor != null &&
                (contact == null || droneDistance < (IconScreen(contact) - click).sqrMagnitude))
            {
                if (droneAtCursor != droneTrack) contact = null;
                droneTrack = droneAtCursor;
            }
            ModuleServices.TryGet(out IDroneCommand drones);
            int droneIndex = DroneMfdPanel.IndexOf(drones, droneTrack);
            int nearby = CountNearby(map, click);
            int selected = map.selectedIcons?.Count ?? 0;
            bool hasWing = airbase == null && ModuleServices.TryGet(out IMapWingMenu _);
            actions.Clear();
            wingRows.Clear();

            if (contact != null)
            {
                Unit unit = contact.unit;
                group = "SELECT";
                Add("SELECT ONLY THIS", AvIcon.Target, () => SelectTrack(map, unit, false));

                bool held = selected > 0 && IsSelected(map, unit);
                Add(held ? "DROP FROM SELECTION" : "ADD TO SELECTION", held ? AvIcon.Minus : AvIcon.Plus,
                    () => SelectTrack(map, unit, true));
                int same = CountVisibleType(map, unit);
                if (same > 1) Add("ALL OF THIS TYPE  ·  " + same, AvIcon.Filter, () => SelectVisibleType(map, unit));
                if (nearby > 1) Add("THE STACK HERE  ·  " + nearby, AvIcon.Stack2, () => SelectNearby(map, click));
                AddClear(map, selected);
                if (hasWing) FillWing(unit, ground);
            }
            else if (airbase != null)
            {
                AirbaseMapIcon target = airbase;
                group = "SELECT";
                Add("SELECT BASE", AvIcon.Runway, () =>
                {
                    ClearSelection(map);
                    if (target != null && target.airbase != null) map.SelectIcon(target.airbase);
                });
                AddClear(map, selected);
            }
            else
            {
                if (hasWing) FillWing(null, ground);
                group = "SELECT";
                if (nearby > 0) Add("NEARBY TRACKS  ·  " + nearby, AvIcon.Stack2, () => SelectNearby(map, click));
                AddClear(map, selected);
            }

            if (droneIndex >= 0)
            {
                group = "DRONES";
                Add("OPEN DRONES PANEL", AvIcon.Drone, () => DroneMfdPanel.OpenTrack(droneTrack));
            }

            group = "MAP";
            if (droneIndex >= 0) Add("FRAME", AvIcon.Focus2, () =>
            {
                if (!MapFocus.ToAirTrack(droneTrack, true)) Focus(ground, true);
            }, true);
            else if (contact != null || airbase != null) Add("FRAME", AvIcon.Focus2, () => Focus(ground, true), true);
            else
            {
                Add("CENTER", AvIcon.CurrentLocation, () => Focus(ground, false), true);
                Add("ZOOM IN", AvIcon.Maximize, () => Focus(ground, true), true);
            }

            if (!GameManager.GetLocalAircraft(out Aircraft flown) || flown == null || flown.disabled)
            {
                Unit goTo = contact != null ? contact.unit : null;
                Add(goTo != null ? "GO TO UNIT" : "GO TO PLACE", AvIcon.Camera, () => GoTo(goTo, ground), true);
            }

            if (ZoneOffered)
            {
                bool zoned = TryZone(out _);
                Add(zoned ? "MOVE LZ" : "LANDING ZONE", AvIcon.Parachute, () => SetLandingZone(ground), true);
                if (zoned) Add("CLEAR LZ", AvIcon.Eraser, ClearLandingZone, true);
            }

            Color tone = MapContextRead.Fill(map, ground, mark, rows);
            string title, kind;
            if (droneIndex >= 0)
            {
                title = drones.Name(droneIndex);
                kind = drones.Owns(droneIndex) ? "OWN DRONE" : "TEAM DRONE";
                tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
                rows.Insert(0, new MapMenuRow { Key = "STATUS", Value = drones.State(droneIndex), Tone = tone });
            }
            else if (contact != null)
            {
                title = FirstLine(contact.GetInfoText());
                FactionMode side = DynamicMap.GetFactionMode(contact.unit.NetworkHQ, false);
                kind = side == FactionMode.Enemy ? "HOSTILE TRACK" : side == FactionMode.Friendly ? "OWN TRACK" : "TRACK";
                tone = side == FactionMode.Enemy ? AvStyleHost.FuiColor("danger", AvTheme.Alert)
                    : side == FactionMode.Friendly ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly) : AvStyleHost.FuiColor("muted", AvTheme.Dim);
            }
            else if (airbase != null)
            {
                title = FirstLine(airbase.GetInfoText());
                kind = "AIRBASE";
            }
            else
            {
                title = "GROUND FIX";
                kind = TakeRow("FIX") ?? "";
            }

            rows.InsertRange(0, wingRows);
            MapContextCard.Show(parent, click, title, kind, tone, rows, actions);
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
            Add("CLEAR SELECTION  ·  " + selected, AvIcon.Trash, () =>
            {
                ClearSelection(map);
                Echo("SELECTION CLEARED");
            });
        }

        private static void FillWing(Unit clicked, GlobalPosition ground)
        {
            if (!ModuleServices.TryGet(out IMapWingMenu wing)) return;
            int first = actions.Count;
            wing.Fill(clicked, ground, wingRows, actions);
            for (int i = first; i < actions.Count; i++)
            {
                MapMenuAction a = actions[i];
                a.Invoke = Closing(a.Invoke);
                if (string.IsNullOrEmpty(a.Group)) a.Group = "WING";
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
            AvNum.Fixed(MapFix.Bearing(from.x, from.z, to.x, to.z), 0).PadLeft(3, '0') + "° / " +
            AvNum.Fixed(MapFix.Range(from.x, from.z, to.x, to.z) / 1000f, 1) + " KM";

        internal static string FromMark(GlobalPosition to) => mark.HasValue ? LegText(mark.Value, to) : null;

        internal const string MarkOwner = "boscali.map.mark";
        internal enum MarkTool { None, Range, Zone, Fix }
        private static MarkTool markTool;
        private static bool markPress;

        internal static MarkTool ArmedMark => MapPicker.IsOwner(MarkOwner) ? markTool : MarkTool.None;

        internal static GlobalPosition? Mark => mark;
        internal static GlobalPosition? Cursor => cursor;

        internal static bool ZoneOffered => ModuleServices.TryGet(out ILandingZone _);

        internal static bool Zoned => TryZone(out _);

        internal static void ArmMark(MarkTool tool)
        {
            if (ArmedMark == tool || tool == MarkTool.None) { MapPicker.Disarm(MarkOwner); return; }
            string prompt = tool == MarkTool.Range ? "RANGE MARK · RIGHT-CLICK THE MAP"
                : tool == MarkTool.Zone ? "LANDING ZONE · RIGHT-CLICK THE MAP" : "COPY FIX · RIGHT-CLICK THE MAP";
            if (!MapPicker.TryArm(MarkOwner, MapPicker.GestureRight, prompt)) { Echo("THE MAP IS BUSY WITH ANOTHER PICK"); return; }
            markTool = tool;
            markPress = false;
        }

        internal static void ClearMarks()
        {
            mark = null;
            if (ModuleServices.TryGet(out ILandingZone zone)) zone.ClearLocal();
            Echo("RANGE MARK AND LANDING ZONE CLEARED");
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
                Echo("GROUND FIX COPIED");
            }
        }

        private static bool TryZone(out GlobalPosition point)
        {
            point = default;
            return ModuleServices.TryGet(out ILandingZone zone) && zone.TryGetLocal(out point);
        }

        private static void SetLandingZone(GlobalPosition point)
        {
            if (ModuleServices.TryGet(out ILandingZone zone)) zone.SetLocal(point);
            Echo("LANDING ZONE SET · PARATROOPERS AND GLIDERS AIM THERE");
        }

        private static void ClearLandingZone()
        {
            if (ModuleServices.TryGet(out ILandingZone zone)) zone.ClearLocal();
            Echo("LANDING ZONE CLEARED");
        }

        private static void SetMark(GlobalPosition point)
        {
            mark = point;
            Echo("RANGE MARK SET · CURSOR LINE READS FROM IT");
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
                if (markGlyph != null) markGlyph.gameObject.SetActive(false);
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
                markGlyph.sizeDelta = new Vector2(26f, 26f);
            }
            markGlyph.gameObject.SetActive(true);
            markGlyph.localPosition = new Vector3(local.x, local.y, 0f);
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
                if (banner != null && banner.gameObject.activeSelf) banner.gameObject.SetActive(false);
                return;
            }
            if (banner == null || banner.parent != viewport) BuildBanner(viewport);

            if (!banner.gameObject.activeSelf)
            {
                banner.gameObject.SetActive(true);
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
                "RIGHT CLICK PLACES  ·  ESC CANCELS  ·  LEFT BUTTON STILL PANS AND SELECTS", TextAlignmentOptions.Center);
            MfdChromeLay.Place(how.rectTransform, new Rect(10f, -23f, BannerWidth - 20f, 13f));
            how.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
            how.raycastTarget = false;
            AvText.Fit(how, false);
            bannerPrompt = null;
        }

        private static void Focus(GlobalPosition ground, bool zoom)
        {
            ReliefNavigator.Focus(ground, zoom);
            Echo(zoom ? "AREA FRAMED" : "VIEW CENTERED");
        }

        private static void GoTo(Unit unit, GlobalPosition ground)
        {
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            if (cameras == null) return;
            if (unit != null && !unit.disabled && (!GameManager.GetLocalHQ(out FactionHQ hq) ||
                unit.NetworkHQ == null || hq == unit.NetworkHQ || hq.IsTargetPositionAccurate(unit, 100f)))
            {
                cameras.SetFollowingUnit(unit);
                Echo("CAMERA ON UNIT");
                return;
            }
            Vector3 point = ground.ToLocalPosition();
            if (Physics.Raycast(new Vector3(point.x, 12000f, point.z), Vector3.down, out RaycastHit hit, 24000f))
                point.y = hit.point.y;

            Quaternion look = Quaternion.Euler(30f, cameras.transform.eulerAngles.y, 0f);
            cameras.FocusPosition(point, look, 400f);
            Echo("CAMERA MOVED");
        }

        private static void SelectTrack(DynamicMap map, Unit unit, bool add)
        {
            if (map == null || unit == null || unit.disabled || Excluded(unit)) return;
            if (GameManager.GetLocalAircraft(out Aircraft localAircraft) && unit == localAircraft) return;
            if (add && IsSelected(map, unit)) Deselect(map, unit);
            else
            {
                if (!add) ClearSelection(map);
                Select(map, unit);
            }
            Echo($"{map.selectedIcons?.Count ?? 0} TRACKS SELECTED");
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
            Echo(n == 1 ? "VIEW ON THE TRACK" : "VIEW ON " + n + " TRACKS");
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
            Echo($"{candidates.Count} TRACKS SELECTED");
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
            Echo(candidates.Count + " NEARBY TRACKS SELECTED");
        }

        private static AirbaseMapIcon AirbaseAt(DynamicMap map, Vector2 screen)
        {
            AirbaseMapIcon nearest = null;
            float best = 22f * 22f;
            if (map.mapIcons == null) return null;
            int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
            for (int i = 0; i < limit; i++)
            {
                if (!(map.mapIcons[i] is AirbaseMapIcon icon) || icon.airbase == null ||
                    icon.iconImage == null || !icon.iconImage.enabled ||
                    !icon.gameObject.activeInHierarchy || !icon.iconImage.gameObject.activeInHierarchy) continue;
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
            UnitMapIcon nearest = null;
            float best = ContactRadius * ContactRadius;
            if (map.mapIcons == null) return null;
            GameManager.GetLocalAircraft(out Aircraft localAircraft);
            int limit = Mathf.Min(map.mapIcons.Count, MaximumScannedIcons);
            for (int i = 0; i < limit; i++)
            {
                if (!Pickable(map.mapIcons[i], localAircraft, out UnitMapIcon icon)) continue;
                float distance = (IconScreen(icon) - screen).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = icon;
            }
            return nearest;
        }

        private static bool Pickable(MapIcon mapIcon, Aircraft localAircraft, out UnitMapIcon icon)
        {
            icon = mapIcon as UnitMapIcon;
            return icon != null && icon.unit != null && icon.unit != localAircraft && !icon.unit.disabled &&
                   icon.iconImage != null && icon.gameObject.activeInHierarchy && icon.iconImage.gameObject.activeInHierarchy &&
                   icon.iconImage.enabled && !Excluded(icon.unit);
        }

        private static Vector2 IconScreen(MapIcon icon)
        {
            Canvas canvas = icon.GetComponentInParent<Canvas>();
            Camera camera = MapUiPointer.UiCamera(canvas);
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
            if (string.IsNullOrEmpty(text)) return "TRACK";
            int end = text.IndexOf('\n');
            if (end < 0) end = text.Length;
            return text.Substring(0, Mathf.Min(end, 31));
        }

        internal static MapBoxMode BoxModeNow() => MapClickRules.BoxMode(ControlHeld(), ShiftHeld(),
            Plugin.Settings?.Command?.MapLeftDragBox?.Value == true);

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
            if (unit == null || Excluded(unit) || IsSelected(map, unit)) return;
            if (Flying(out CombatHUD hud)) hud.SelectUnit(unit);
            else map.SelectIcon(unit);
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
            Echo("SELECTION CLEARED");
        }

        internal static bool ControlHeld() => Input.GetKey(KeyCode.LeftControl) ||
            Input.GetKey(KeyCode.RightControl);
        internal static bool ShiftHeld() => Input.GetKey(KeyCode.LeftShift) ||
            Input.GetKey(KeyCode.RightShift);

        private static bool BoxBlocked() => ModuleServices.TryGet(out IMapBoxInput input) && input.BlocksBoxSelection;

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
            CancelBox();
            HideMenu();
            MapPicker.Disarm(MarkOwner);
            ReleasePause();
            MapSelectionDeck.Hide();
            MfdFieldLog.Hide();
            ReliefMapHud.Hide();
            MapCursorCue.Hide();
            DroneMapTracks.Hide();
            if (banner != null) banner.gameObject.SetActive(false);
            if (markGlyph != null) Object.Destroy(markGlyph.gameObject);
            markGlyph = null;
            rows.Clear();
            wingRows.Clear();
            rightPress = false;
            flatClickTime = -1f;
            boxReleaseFrame = -1;
            candidates.Clear();
            actions.Clear();
            feedback = null;
            feedbackUntil = 0f;
        }
    }

    internal sealed class AirbaseHitTarget : MonoBehaviour, IPointerClickHandler,
        IPointerEnterHandler, IPointerExitHandler
    {
        internal AirbaseMapIcon Icon;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                MfdMapInteractions.HandleAirbaseClick(Icon);
        }
        public void OnPointerEnter(PointerEventData eventData)
        { DynamicMap map = SceneSingleton<DynamicMap>.i; if (map != null) map.DisplayTooltip(Icon); }
        public void OnPointerExit(PointerEventData eventData)
        { DynamicMap map = SceneSingleton<DynamicMap>.i; if (map != null) map.HideTooltip(); }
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
}
