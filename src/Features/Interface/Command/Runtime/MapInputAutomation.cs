#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Runtime
{
    public static partial class MapInputAutomation
    {
        private const string TestOwner = "boscali.test.tool";

        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) ||
                GameManager.gameState != GameState.SinglePlayer || !GameAccess.IsServer())
                return Failure("MapInputAutomation", "guard", "requires a hosted single-player nomodkit scenario");
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null) return Failure("MapInputAutomation", "Step", "no map");
            switch (Text(args, "do"))
            {
                case "open":
                    if (!DynamicMap.mapMaximized) map.Maximize();
                    break;
                case "close":
                    if (DynamicMap.mapMaximized) map.Minimize();
                    break;
                case "select":
                    Select(map, Mathf.RoundToInt(Number(args, "count", 4f)));
                    break;
                case "clear":
                    MfdMapInteractions.ClearSelectionTool();
                    break;
                case "arm":
                    if (!MapPicker.TryArm(TestOwner, MapPicker.GestureRight, "TEST TOOL · RIGHT-CLICK THE MAP"))
                        return Failure("MapInputAutomation", "arm", "the map picker is busy");
                    break;
                case "disarm":
                    MapPicker.Disarm(TestOwner);
                    break;

                case "tools":
                    AvConsole.Open("MAP", "TOOLS");
                    break;
                case "mark":
                    MfdMapInteractions.ArmMark(MfdMapInteractions.MarkTool.Range);
                    break;
                case "unmark":
                    MapPicker.Disarm(MfdMapInteractions.MarkOwner);
                    break;
                case "card":
                    if (!OpenCard(map, Bool(args, "onTrack"))) return Failure("MapInputAutomation", "card", "no ground or track to open on");
                    break;
                case "drone-track":
                    if (!ModuleServices.TryGet(out IDroneCommand drones) || drones.LinkedIndex < 0)
                        return Failure("MapInputAutomation", "drone-track", "no selected drone");
                    Unit drone = drones.Track(drones.LinkedIndex);
                    if (drone == null || drone.disabled) return Failure("MapInputAutomation", "drone-track", "no live drone");
                    float droneOffset = DroneMapTracks.CentreOffset(drone);
                    return new Dictionary<string, object>
                    {
                        ["ok"] = true, ["visible"] = droneOffset >= 0f, ["offset"] = droneOffset
                    };

                case "uncap":
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    break;
                case "profile":
                    Core.Diagnostics.FootprintProfiler.Watch = Text(args, "watch") ?? "";
                    return new Dictionary<string, object> { ["mode"] = Core.Diagnostics.FootprintProfiler.Start(Bool(args, "deep")) };
                case "reset":
                    Core.Diagnostics.FootprintProfiler.ResetWindow();
                    break;
                case "snapshot":
                    return new Dictionary<string, object> { ["snapshot"] = Core.Diagnostics.FootprintProfiler.SnapshotJson() };
                case "turn":
                    ReliefNavigator.Turn(Number(args, "degrees", 30f));
                    ReliefNavigator.Tilt(Number(args, "tilt", 0f));
                    break;
                case "fit":
                    ReliefNavigator.Fit();
                    break;

                case "fold":
                    MfdColumnFold.Toggle();
                    break;
                case "controls-fold":
                    return ControlsAction(map, args);
                case "controls-press":
                    return PressDrawerControl(map, args);
                case "panel-key":
                    return PressPanelKey(map, args);
                case "strcard":
                    if (!OpenStrCard()) return Failure("MapInputAutomation", "strcard", "no STR pin on the map");
                    break;
                case "camerapath":
                    MfdTerrainRelief.DirectDrawOff = Bool(args, "on");
                    break;
                case "focus":
                    if (GameManager.GetLocalAircraft(out Aircraft flown) && flown != null) ReliefNavigator.Focus(flown.GlobalPosition(), true);
                    break;

                case "zone":
                    if (!GameManager.GetLocalAircraft(out Aircraft source) || source == null || map.HQ == null)
                        return Failure("MapInputAutomation", "zone", "no aircraft or HQ");
                    map.HQ.AddExclusionZone(source, (source.transform.position + source.transform.forward * 8000f).ToGlobalPosition(),
                        Number(args, "radius", 3000f));
                    break;

                case "waypoint":
                    if (!GameManager.GetLocalAircraft(out Aircraft lead) || lead == null) return Failure("MapInputAutomation", "waypoint", "no aircraft");
                    map.ClearWaypoints();
                    GlobalPosition start = lead.GlobalPosition();
                    foreach (Vector2 offset in new[] { new Vector2(0f, 6000f), new Vector2(5000f, 10000f) })
                    {
                        GlobalPosition fix = start;
                        fix.x += offset.x;
                        fix.z += offset.y;
                        map.constructWaypoints.Add(fix);
                        map.waypoints.Add(new MapWaypoint(Input.mousePosition, Vector3.zero,
                            UnityEngine.Object.Instantiate(map.mapWaypoint, map.iconLayer.transform),
                            UnityEngine.Object.Instantiate(map.mapWaypointVector, map.iconLayer.transform)));
                    }
                    break;
                case "waypointerr":
                    RectTransform image = MfdTerrainRelief.MapImageRect(map.mapImage);
                    float worst = -1f;
                    for (int i = 0; i < map.waypoints.Count && image != null; i++)
                    {
                        if (map.waypoints[i].vector == null ||
                            !MfdTerrainRelief.TryProject(map.constructWaypoints[i].x, map.constructWaypoints[i].z, image.rect, out Vector2 p)) continue;
                        Vector3 want = image.TransformPoint(new Vector3(p.x, p.y)), have = map.waypoints[i].vector.transform.position;
                        worst = Mathf.Max(worst, new Vector2(want.x - have.x, want.y - have.y).magnitude / Mathf.Max(.0001f, image.lossyScale.x));
                    }
                    return new Dictionary<string, object> { ["waypoints"] = map.waypoints.Count, ["worstPx"] = worst, ["relief"] = MfdTerrainRelief.IsDrawing };
                case "zones":
                    var zones = new System.Text.StringBuilder();
                    foreach (NuclearOption.ExclusionZone zone in map.HQ != null ? map.HQ.GetExclusionZones() : new List<NuclearOption.ExclusionZone>())
                        zones.Append($"{zone.position.x:0}/{zone.position.z:0}/{zone.radius:0} ");
                    GameManager.GetLocalAircraft(out Aircraft own);
                    GlobalPosition at = own != null ? own.GlobalPosition() : default;
                    return new Dictionary<string, object> { ["zones"] = zones.ToString(), ["player"] = $"{at.x:0}/{at.z:0}" };
            }
            return State(map);
        }

        private static bool OpenStrCard()
        {
            StrMapOverlay overlay = StrMapOverlay.Active;
            if (overlay == null || overlay.Hub == null) return false;
            overlay.RefreshNow();
            for (int i = 0; i < overlay.Plan.TagCount; i++)
            {
                if (!overlay.TryGetTagScreenPoint(overlay.Plan.Tags[i].Id, out _)) continue;
                overlay.Hub.Select(overlay.Plan.Tags[i].Id, false);
                overlay.RefreshNow();
                return overlay.CardView != null && overlay.CardView.Visible;
            }
            return false;
        }

        private static void Select(DynamicMap map, int count)
        {
            GameManager.GetLocalAircraft(out Aircraft own);
            int taken = 0;
            for (int i = 0; i < map.mapIcons.Count && taken < count; i++)
            {
                if (!(map.mapIcons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled || icon.unit == own ||
                    !icon.gameObject.activeInHierarchy || map.selectedIcons.Contains(icon)) continue;
                map.SelectIcon(icon.unit);
                taken++;
            }
        }

        private static bool OpenCard(DynamicMap map, bool onTrack)
        {
            if (!GameManager.GetLocalAircraft(out Aircraft own) || own == null) return false;
            Canvas canvas = map.mapBackground.canvas;
            Camera camera = MapUiPointer.UiCamera(canvas);
            RectTransform viewport = map.mapBackground.rectTransform;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, viewport.TransformPoint(viewport.rect.center));
            if (onTrack)
                for (int i = 0; i < map.mapIcons.Count; i++)
                {
                    if (!(map.mapIcons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit == own || icon.iconImage == null ||
                        !icon.iconImage.gameObject.activeInHierarchy) continue;
                    Vector2 at = RectTransformUtility.WorldToScreenPoint(camera, icon.iconImage.transform.position);
                    if (!MapUiPointer.Contains(viewport, at) || MapUiPointer.OverControls(at)) continue;
                    screen = at;
                    break;
                }
            Vector3 nose = own.transform.forward;
            GlobalPosition ground = own.GlobalPosition() + new Vector3(nose.x, 0f, nose.z).normalized * 3000f;
            MfdMapInteractions.OpenCardForTest(map, screen, ground);
            return MapContextCard.Visible;
        }

        private static Dictionary<string, object> State(DynamicMap map)
        {
            AvConsole mapConsole = AvConsole.Find("MAP");
            var text = new System.Text.StringBuilder();
            if (mapConsole != null && mapConsole.Root.gameObject.activeInHierarchy && mapConsole.CurrentPage >= 0)
                foreach (TMPro.TMP_Text t in mapConsole.Page(mapConsole.CurrentPage).Content.GetComponentsInChildren<TMPro.TMP_Text>(false))
                    text.Append(t.text).Append('|');
            string page = text.ToString();
            Dictionary<string, object> state = Read(map);
            state["mapPage"] = mapConsole != null && mapConsole.Root.gameObject.activeInHierarchy ? mapConsole.CurrentPageName : "";
            state["plotShown"] = page.Contains("MARKERS") ? 1f : 0f;
            state["markShown"] = page.Contains("LANDING ZONE") ? 1f : 0f;
            state["markArmed"] = MfdMapInteractions.ArmedMark != MfdMapInteractions.MarkTool.None ? 1f : 0f;
            ReadControls(map, state);
            return state;
        }

        private static Dictionary<string, object> Read(DynamicMap map) => new Dictionary<string, object>
        {
            ["screenWidth"] = Screen.width,
            ["screenHeight"] = Screen.height,
            ["open"] = DynamicMap.mapMaximized ? 1f : 0f,
            ["deck"] = MapSelectionDeck.Shown ? 1f : 0f,
            ["deckCount"] = MapSelectionDeck.CountText ?? "",
            ["deckFolded"] = MapSelectionDeck.Folded ? 1f : 0f,
            ["banner"] = MfdMapInteractions.BannerShown ? 1f : 0f,
            ["pauseHeld"] = MfdMapInteractions.PauseHeld ? 1f : 0f,
            ["pauseKey"] = GameplayUI.AllowPauseKeybind ? 1f : 0f,
            ["card"] = MapContextCard.Visible ? 1f : 0f,
            ["cardActions"] = (float)MapContextCard.ShownActions,
            ["cardFacts"] = (float)MapContextCard.ShownFacts,
            ["cardHeight"] = MapContextCard.ShownHeight,
            ["rightRule"] = MfdMapInteractions.RightRule(map).ToString(),
            ["selected"] = (float)(map.selectedIcons != null ? map.selectedIcons.Count : 0),
            ["windowHoldsMouse"] = MapUiPointer.WindowHoldsMouse() ? 1f : 0f,
            ["pose"] = MfdTerrainRelief.IsDrawing ? AvNum.Fixed(MfdTerrainRelief.Yaw, 2) + "/" + AvNum.Fixed(MfdTerrainRelief.Pitch, 2) + "/" +
                AvNum.Fixed(MfdTerrainRelief.Zoom, 3) + "/" + AvNum.Fixed(MfdTerrainRelief.Rig.FocusX, 2) + "/" + AvNum.Fixed(MfdTerrainRelief.Rig.FocusZ, 2) : "",
            ["directOff"] = MfdTerrainRelief.DirectDrawOff ? 1f : 0f,
            ["columnFolded"] = MfdColumnFold.Folded ? 1f : 0f,
            ["strTags"] = (float)(StrMapOverlay.Active != null ? StrMapOverlay.Active.Plan.TagCount : 0),
            ["strCard"] = StrMapOverlay.Active?.CardView != null && StrMapOverlay.Active.CardView.Visible ? 1f : 0f,
        };
    }
}
#endif
