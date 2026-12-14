using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

internal enum StrMapHitKind : byte
{
    None = 0,
    Brigade = 1,
    General = 2,
    Front = 3,
    Zone = 4,
}

// Fold-safe HoI4 theater map commander controller:
// owns direct map drawing gestures (Front, Fallback, Offensive), 1-click tools (Assign Brigade,
// Garrison, Patrol, Assign General), direct RMB move/attack/assign orders, context menu actions,
// and coordinates StrMapHitLayer + StrMapToolbar across both 2D Flat and 3D Relief map modes.
internal sealed class StrCommanderController : MonoBehaviour, ISceneService
{
    private const string PauseOwner = "command.str";
    private const string ContextKey = "boscali.str.context";
    private const int DragProbePriority = 100;
    private const int MaxDragPoints = 20;
    private const float MinDragSpanMeters = 150f;
    private const float MinDragSampleMeters = 350f;
    private const float DragSampleScreenStepPx = 22f;
    private const float ContextZonePickPaddingMeters = 2200f;
    private const float ContextFrontPickMeters = 6000f;

    private static readonly WarPoint[] EmptyPoints = Array.Empty<WarPoint>();
    private static readonly List<int> brigadeScratch = new List<int>(16);

    internal static StrCommanderController Active { get; private set; }
    internal static bool SamplingCursor { get; private set; }

    private readonly List<WarPoint> dragPoints = new List<WarPoint>(MaxDragPoints);
    private bool registered;
    private bool pauseHeld;
    private bool commanderUiActive;
    private bool localSeated;
    private byte localSide;

    private bool dragging;
    private StrMapTool dragTool;
    private WarPoint dragStartWorld;
    private WarPoint dragCurrentWorld;
    private int hoverSnapZoneId;
    private int dragReleaseFrame = -1;

    internal static bool IsDragging => Active != null && Active.dragging;
    internal static StrMapTool DragTool => Active != null ? Active.dragTool : StrMapTool.None;
    internal static IReadOnlyList<WarPoint> DragPoints => Active != null ? Active.dragPoints : EmptyPoints;
    internal static WarPoint DragStartWorld => Active != null ? Active.dragStartWorld : default;
    internal static WarPoint DragCurrentWorld => Active != null ? Active.dragCurrentWorld : default;
    internal static int HoverSnapZoneId => Active != null ? Active.hoverSnapZoneId : 0;
    internal static bool LocalSeated => Active != null && Active.localSeated;
    internal static byte LocalSide => Active != null ? Active.localSide : (byte)0;
    internal static bool CommanderUiActive => Active != null && Active.commanderUiActive;

    internal static bool HoldsPause =>
        !Application.isBatchMode &&
        Active != null &&
        Active.commanderUiActive &&
        (Active.dragging ||
         CommandOverlayState.ActiveStrTool != StrMapTool.None ||
         CommandOverlayState.SelectedBrigadeIds.Count > 0);

    internal static bool IsDragTool(StrMapTool tool) =>
        tool == StrMapTool.DrawFront ||
        tool == StrMapTool.DrawFallback ||
        tool == StrMapTool.DrawOffensive;

    internal static bool IsOverUiChrome(Vector2 screenPoint)
    {
        if (MapUiPointer.WindowHoldsMouse()) return true;
        if (MfdPanelDock.ContainsScreenPoint(screenPoint)) return true;
        if (MapControlRects.OverRects(screenPoint)) return true;
        if (MapSelectionDeck.Contains(screenPoint)) return true;
        if (MfdMapOrbitControls.Contains(screenPoint)) return true;
        if (MfdMapInteractions.ContainsMenu(screenPoint)) return true;
        return MfdRail.TryGetRail(out RectTransform rail) && MapUiPointer.Contains(rail, screenPoint);
    }

    internal static bool TryGetWorldAtCursor(DynamicMap map, out GlobalPosition world)
    {
        world = default;
        if (map == null) return false;
        bool prev = SamplingCursor;
        SamplingCursor = true;
        try
        {
            return map.TryGetCursorCoordinates(out world);
        }
        finally
        {
            SamplingCursor = prev;
        }
    }

    internal static bool BlocksNativeControls(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || Active == null || !Active.commanderUiActive)
            return false;
        if (Active.dragging || Active.dragReleaseFrame == Time.frameCount)
            return true;
        if (Active.localSeated &&
            IsDragTool(CommandOverlayState.ActiveStrTool) &&
            (Input.GetMouseButton(0) || Input.GetMouseButtonDown(0)) &&
            !IsOverUiChrome(Input.mousePosition))
            return true;
        return false;
    }

    internal static bool BlocksUnitClick()
    {
        if (!DynamicMap.mapMaximized || Active == null || !Active.commanderUiActive)
            return false;
        return Active.dragging ||
               Active.dragReleaseFrame == Time.frameCount ||
               CommandOverlayState.ActiveStrTool != StrMapTool.None ||
               StrMapHitLayer.ConsumedClickThisFrame;
    }

    internal static bool ShouldBlockAirbaseClick() => BlocksUnitClick();

    internal static bool ShouldBlockJumpCamera()
    {
        if (!DynamicMap.mapMaximized || Active == null || !Active.commanderUiActive)
            return false;
        return Active.dragging ||
               Active.dragReleaseFrame == Time.frameCount ||
               CommandOverlayState.ActiveStrTool != StrMapTool.None ||
               StrMapHitLayer.HoveredKind != StrMapHitKind.None ||
               StrMapHitLayer.ConsumedClickThisFrame;
    }

    internal static bool TakesRightClick(DynamicMap map)
    {
        if (!DynamicMap.mapMaximized || map == null || Active == null || !Active.commanderUiActive)
            return false;
        if (Active.dragging || CommandOverlayState.ActiveStrTool != StrMapTool.None)
            return true;
        if (!Active.localSeated)
            return false;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
            return false;
        return CommandOverlayState.SelectedBrigadeIds.Count > 0;
    }

    internal static void HandleRightClick(DynamicMap map, GlobalPosition ground, Vector2 screen)
    {
        if (Active == null || map == null) return;
        Active.ExecuteRightClick(map, ground, screen);
    }

    internal static void HandleMapClick(StrMapHitKind hitKind, int hitId, float worldX, float worldZ, bool shiftHeld)
    {
        if (Active == null) return;
        Active.ExecuteMapClick(hitKind, hitId, worldX, worldZ, shiftHeld);
    }

    internal static void ToggleTool(StrMapTool tool)
    {
        if (Active == null) return;
        if (tool == StrMapTool.None || CommandOverlayState.ActiveStrTool == tool)
        {
            Active.CancelDrag();
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }
        if (!Active.localSeated)
        {
            MfdMapInteractions.Echo("TAKE COMMAND SEAT FIRST");
            return;
        }
        Active.CancelDrag();
        CommandOverlayState.SetCommanderMode(true);
        CommandOverlayState.StrPlanning = true;
        CommandOverlayState.SetActiveStrTool(tool);
    }

    internal static void ToggleSelectedFrontExecute()
    {
        if (Active == null || !Active.localSeated)
        {
            MfdMapInteractions.Echo("TAKE COMMAND SEAT FIRST");
            return;
        }
        WarSnapshotView snap = WarState.Snapshot;
        int frontId = Active.ResolveActiveFrontId(in snap, 0f, 0f, usePositionFallback: false);
        if (frontId <= 0 || !TryFindFront(in snap, frontId, out WarFrontView front))
        {
            MfdMapInteractions.Echo("SELECT A FRONT FIRST");
            return;
        }
        WarOrderResult res = WarState.SetFrontExecute(frontId, !front.ExecutePlan);
        EchoResult(res, !front.ExecutePlan ? "FRONT PLAN EXECUTING" : "FRONT PLAN HALTED");
    }

    internal static void ExitCommanderMode()
    {
        if (Active != null) Active.CancelDrag();
        CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        CommandOverlayState.ClearSelectedBrigades();
        CommandOverlayState.SetCommanderMode(false);
        CommandOverlayState.StrPlanning = false;
        if (MfdPanelDock.IsStrOpen())
        {
            MfdPage str = MfdPages.Find(MfdSlots.Str);
            if (str != null && str.Screen != null && str.Screen.isActive)
                MfdColumnFold.Fold(str.Screen);
            CommandOverlayState.SetCommanderMode(false);
            CommandOverlayState.StrPlanning = false;
        }
    }

    private void OnEnable()
    {
        Active = this;
        RegisterHooks();
    }

    private void OnDisable()
    {
        CancelDrag();
        ReleasePause();
        UnregisterHooks();
        StrMapToolbar.Hide();
        StrMapHitLayer.Hide();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    private void OnDestroy()
    {
        OnDisable();
        StrMapToolbar.Reset();
        StrMapHitLayer.Reset();
    }

    public void ResetForScene()
    {
        CancelDrag();
        ReleasePause();
        commanderUiActive = false;
        localSeated = false;
        localSide = 0;
        dragReleaseFrame = -1;
        StrMapToolbar.Reset();
        StrMapHitLayer.Reset();
    }

    private void RegisterHooks()
    {
        if (registered) return;
        registered = true;
        MapControlRects.RegisterDragProbe(DragProbePriority, OnDragProbe);
        CommandOverlayState.RegisterContextContributor(ContextKey, ContributeContextActions);
    }

    private void UnregisterHooks()
    {
        if (!registered) return;
        registered = false;
        MapControlRects.UnregisterDragProbe(OnDragProbe);
        CommandOverlayState.UnregisterContextContributor(ContextKey);
    }

    private bool OnDragProbe(Vector2 screenPos)
    {
        if (!DynamicMap.mapMaximized || !commanderUiActive || !localSeated)
            return false;
        if (!IsDragTool(CommandOverlayState.ActiveStrTool))
            return false;
        if (TypingBlocked())
            return false;
        if (IsOverUiChrome(screenPos))
            return false;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapBackground == null)
            return false;
        return MapUiPointer.Contains(map.mapBackground.rectTransform, screenPos);
    }

    private void LateUpdate()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null)
        {
            CancelDrag();
            commanderUiActive = false;
            SyncPause(false);
            StrMapHitLayer.Hide();
            StrMapToolbar.Hide();
            return;
        }

        bool warUp = WarState.Available;
        localSide = warUp ? WarState.LocalSide : (byte)0;
        WarSeatView seat = warUp && localSide != 0 ? WarState.GetSeat(localSide) : default;
        localSeated = warUp && localSide != 0 && seat.HasPlayerSeat && seat.LocalCanTake;

        bool strOpen = MfdPanelDock.IsStrOpen();
        if (strOpen && warUp && localSide != 0)
        {
            if (!CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(true);
            CommandOverlayState.StrPlanning = true;
        }

        bool nonStrOpen = !strOpen && !MfdColumnFold.Folded && HasOtherOpenPanel();
        commanderUiActive = warUp && localSide != 0 &&
            (strOpen ||
             (!nonStrOpen && CommandOverlayState.IsCommanderActive) ||
             CommandOverlayState.ActiveStrTool != StrMapTool.None);

        if (!commanderUiActive || !localSeated)
        {
            if (!localSeated && CommandOverlayState.ActiveStrTool != StrMapTool.None)
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            if (nonStrOpen && CommandOverlayState.ActiveStrTool != StrMapTool.None)
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            CancelDrag();
        }

        if (commanderUiActive)
        {
            PruneStaleSelection();
            HandleEscapeAndKeys();
            TickDragGesture(map);
        }

        SyncPause(HoldsPause);
        StrMapHitLayer.Sync(map, commanderUiActive);
        StrMapToolbar.Sync(map, commanderUiActive);
    }

    private static bool HasOtherOpenPanel()
    {
        MFDScreen active = Patches.MfdSinglePanelPatch.ActiveScreen;
        return active != null && active.isActive && !MfdColumnFold.IsStrScreen(active);
    }

    private static bool TypingBlocked() =>
        MapTool.Typing() ||
        CursorManager.GetFlag(CursorFlags.Chat) ||
        MapTool.QuickMapOwnsInput;

    private void SyncPause(bool hold)
    {
        if (pauseHeld == hold) return;
        pauseHeld = hold;
        PauseKey.Hold(PauseOwner, hold);
    }

    private void ReleasePause()
    {
        if (!pauseHeld) return;
        pauseHeld = false;
        PauseKey.Hold(PauseOwner, false);
    }

    private void HandleEscapeAndKeys()
    {
        if (TypingBlocked()) return;

        if (MapTool.CancelPressed())
        {
            if (dragging)
            {
                CancelDrag();
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
                MfdMapInteractions.Echo("ORDER CANCELLED");
                return;
            }
            if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
            {
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
                MfdMapInteractions.Echo("STR TOOL CLEARED");
                return;
            }
            if (CommandOverlayState.SelectedBrigadeIds.Count > 0 && !MapContextCard.Visible && !MapPicker.IsBusy)
            {
                CommandOverlayState.ClearSelectedBrigades();
                MfdMapInteractions.Echo("BRIGADE SELECTION CLEARED");
            }
        }
    }

    private void TickDragGesture(DynamicMap map)
    {
        if (!localSeated)
        {
            CancelDrag();
            return;
        }

        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        if (!dragging)
        {
            hoverSnapZoneId = 0;
            if (!IsDragTool(armed) || TypingBlocked()) return;
            if (!Input.GetMouseButtonDown(0)) return;
            Vector2 mouse = Input.mousePosition;
            if (IsOverUiChrome(mouse)) return;
            if (!MapUiPointer.Contains(map.mapBackground.rectTransform, mouse)) return;
            if (!TryGetWorldAtCursor(map, out GlobalPosition downWorld)) return;

            dragging = true;
            dragTool = armed;
            dragStartWorld = new WarPoint(downWorld.x, downWorld.z);
            dragCurrentWorld = dragStartWorld;
            dragPoints.Clear();
            dragPoints.Add(dragStartWorld);
            return;
        }

        if (Input.GetMouseButtonDown(1))
        {
            CancelDrag();
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            MfdMapInteractions.Echo("ORDER CANCELLED");
            return;
        }

        bool hasWorld = TryGetWorldAtCursor(map, out GlobalPosition curWorld);
        if (hasWorld && float.IsFinite(curWorld.x) && float.IsFinite(curWorld.z))
            dragCurrentWorld = new WarPoint(curWorld.x, curWorld.z);

        if (Input.GetMouseButton(0))
        {
            if (dragTool == StrMapTool.DrawFront || dragTool == StrMapTool.DrawFallback)
            {
                if (hasWorld && dragPoints.Count < MaxDragPoints)
                {
                    WarPoint prev = dragPoints[dragPoints.Count - 1];
                    float mpp = StrMapHitLayer.EstimateMetersPerPixel(map);
                    float step = Mathf.Max(MinDragSampleMeters, mpp * DragSampleScreenStepPx);
                    float dx = dragCurrentWorld.X - prev.X;
                    float dz = dragCurrentWorld.Z - prev.Z;
                    if (dx * dx + dz * dz >= step * step)
                        dragPoints.Add(dragCurrentWorld);
                }
            }
            else if (dragTool == StrMapTool.DrawOffensive)
            {
                WarSnapshotView snap = WarState.Snapshot;
                hoverSnapZoneId = FindNearestHostileZoneId(in snap, dragCurrentWorld.X, dragCurrentWorld.Z, 16000f);
            }
            return;
        }

        // Mouse released — commit immediately (zero confirm-order ping-pong).
        CommitDrag(map);
        dragReleaseFrame = Time.frameCount;
        CancelDrag();
    }

    private void CommitDrag(DynamicMap map)
    {
        WarSnapshotView snap = WarState.Snapshot;

        if (dragTool == StrMapTool.DrawFront || dragTool == StrMapTool.DrawFallback)
        {
            if (dragPoints.Count > 0 && dragPoints.Count < MaxDragPoints)
            {
                WarPoint last = dragPoints[dragPoints.Count - 1];
                float dx = dragCurrentWorld.X - last.X;
                float dz = dragCurrentWorld.Z - last.Z;
                if (dx * dx + dz * dz >= 2500f)
                    dragPoints.Add(dragCurrentWorld);
            }

            if (dragPoints.Count < 2 || TotalSpanMeters(dragPoints) < MinDragSpanMeters)
            {
                MfdMapInteractions.Echo("DRAG LONGER TO PLACE LINE");
                return;
            }

            WarPoint[] pts = new WarPoint[dragPoints.Count];
            for (int i = 0; i < dragPoints.Count; i++) pts[i] = dragPoints[i];

            bool fallback = dragTool == StrMapTool.DrawFallback;
            WarOrderResult res = WarState.DrawFrontLine(0, fallback, pts);
            WarPoint mid = pts[pts.Length / 2];
            if (res.Accepted)
            {
                CommandOverlayState.EmitOrderPing(mid.X, mid.Z, 1);
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            }
            EchoResult(res, fallback ? "FALLBACK LINE DRAWN" : "FRONTLINE DRAWN");
            return;
        }

        if (dragTool == StrMapTool.DrawOffensive)
        {
            int frontId = ResolveActiveFrontId(in snap, dragStartWorld.X, dragStartWorld.Z, usePositionFallback: true);
            if (frontId <= 0 || !TryFindFront(in snap, frontId, out WarFrontView front))
            {
                MfdMapInteractions.Echo("NO FRIENDLY FRONT FOR OFFENSIVE");
                return;
            }

            int targetZoneId = hoverSnapZoneId > 0
                ? hoverSnapZoneId
                : FindNearestHostileZoneId(in snap, dragCurrentWorld.X, dragCurrentWorld.Z, 30000f);
            if (targetZoneId <= 0 || !TryFindZone(in snap, targetZoneId, out WarZoneView targetZone))
            {
                MfdMapInteractions.Echo("DRAG ONTO A HOSTILE OBJECTIVE");
                return;
            }

            IssueOffensiveOrder(front, targetZone);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            _ = map;
        }
    }

    private void ExecuteMapClick(StrMapHitKind hitKind, int hitId, float worldX, float worldZ, bool shiftHeld)
    {
        if (!commanderUiActive) return;

        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        WarSnapshotView snap = WarState.Snapshot;

        if (armed == StrMapTool.None)
        {
            switch (hitKind)
            {
                case StrMapHitKind.Brigade:
                    if (shiftHeld) CommandOverlayState.ToggleSelectedBrigade(hitId);
                    else CommandOverlayState.SetSelectedBrigade(hitId);
                    if (TryFindBrigade(in snap, hitId, out WarBrigadeView brigade))
                    {
                        if (brigade.FrontId > 0) CommandOverlayState.SetSelectedFrontId(brigade.FrontId);
                        int count = CommandOverlayState.SelectedBrigadeIds.Count;
                        MfdMapInteractions.Echo(count > 1 ? count + " BRIGADES SELECTED" : brigade.Name.ToUpperInvariant());
                    }
                    break;

                case StrMapHitKind.Front:
                    CommandOverlayState.SetSelectedFrontId(hitId);
                    CommandOverlayState.SelectStrFront(hitId);
                    if (TryFindFront(in snap, hitId, out WarFrontView front))
                        MfdMapInteractions.Echo("FRONT #" + front.Id + " SELECTED");
                    break;

                case StrMapHitKind.General:
                    CommandOverlayState.SetPendingGeneralId(hitId);
                    if (TryFindGeneral(in snap, hitId, out WarGeneralView general))
                    {
                        if (general.AttachmentKind == WarGeneralAttachmentKind.Front && general.AttachmentTargetId > 0)
                            CommandOverlayState.SetSelectedFrontId(general.AttachmentTargetId);
                        MfdMapInteractions.Echo(general.Name.ToUpperInvariant());
                    }
                    break;
            }
            return;
        }

        if (!localSeated)
        {
            MfdMapInteractions.Echo("TAKE COMMAND SEAT FIRST");
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }

        switch (armed)
        {
            case StrMapTool.AssignBrigade:
                CommitAssignBrigadeClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
            case StrMapTool.PlaceGarrison:
                CommitGarrisonClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
            case StrMapTool.PlacePatrol:
                CommitPatrolClick(in snap, worldX, worldZ);
                break;
            case StrMapTool.AssignGeneral:
                CommitAssignGeneralClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
        }
    }

    private void CommitAssignBrigadeClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        CollectTargetBrigades(in snap, brigadeScratch);
        if (brigadeScratch.Count == 0)
        {
            MfdMapInteractions.Echo("SELECT A BRIGADE FIRST");
            return;
        }

        int frontId = hitKind == StrMapHitKind.Front && hitId > 0
            ? hitId
            : FindNearestFriendlyFrontId(in snap, wx, wz, 25000f);
        if (frontId <= 0)
        {
            MfdMapInteractions.Echo("CLICK A FRIENDLY FRONT");
            return;
        }

        WarOrderResult last = default;
        bool anyAccepted = false;
        for (int i = 0; i < brigadeScratch.Count; i++)
        {
            int bId = brigadeScratch[i];
            last = WarState.CommandBrigade(bId, WarBrigadeMission.Frontline, frontId, StanceOf(in snap, bId));
            if (last.Accepted) anyAccepted = true;
        }
        if (anyAccepted)
        {
            CommandOverlayState.SetSelectedFrontId(frontId);
            CommandOverlayState.EmitOrderPing(wx, wz, 1);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(last, "BRIGADE ASSIGNED TO FRONT");
    }

    private void CommitGarrisonClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        CollectTargetBrigades(in snap, brigadeScratch);
        if (brigadeScratch.Count == 0)
        {
            MfdMapInteractions.Echo("SELECT A BRIGADE FIRST");
            return;
        }

        int zoneId = 0;
        if (hitKind == StrMapHitKind.Zone && TryFindZone(in snap, hitId, out WarZoneView clicked) && clicked.Owner == localSide)
            zoneId = clicked.Id;
        if (zoneId <= 0)
            zoneId = FindNearestFriendlyZoneId(in snap, wx, wz, 22000f);
        if (zoneId <= 0 || !TryFindZone(in snap, zoneId, out WarZoneView zone))
        {
            MfdMapInteractions.Echo("CLICK A FRIENDLY ZONE");
            return;
        }

        WarOrderResult last = default;
        bool anyAccepted = false;
        for (int i = 0; i < brigadeScratch.Count; i++)
        {
            int bId = brigadeScratch[i];
            last = WarState.CommandBrigade(bId, WarBrigadeMission.Garrison, zone.Id, StanceOf(in snap, bId), zone.X, zone.Z);
            if (last.Accepted) anyAccepted = true;
        }
        if (anyAccepted)
        {
            CommandOverlayState.EmitOrderPing(zone.X, zone.Z, 1);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(last, "GARRISON ORDERED: " + zone.Name.ToUpperInvariant());
    }

    private void CommitPatrolClick(in WarSnapshotView snap, float wx, float wz)
    {
        CollectTargetBrigades(in snap, brigadeScratch);
        if (brigadeScratch.Count == 0)
        {
            MfdMapInteractions.Echo("SELECT A BRIGADE FIRST");
            return;
        }

        int zoneId = FindNearestAnyZoneId(in snap, wx, wz, 25000f);
        WarOrderResult last = default;
        bool anyAccepted = false;
        for (int i = 0; i < brigadeScratch.Count; i++)
        {
            int bId = brigadeScratch[i];
            last = WarState.CommandBrigade(bId, WarBrigadeMission.Patrol, zoneId, StanceOf(in snap, bId), wx, wz);
            if (last.Accepted) anyAccepted = true;
        }
        if (anyAccepted)
        {
            CommandOverlayState.EmitOrderPing(wx, wz, 0);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(last, "PATROL SECTOR ORDERED");
    }

    private void CommitAssignGeneralClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        int generalId = ResolveGeneralForAssignment(in snap);
        if (generalId <= 0)
        {
            MfdMapInteractions.Echo("NO AVAILABLE GENERAL");
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }

        WarGeneralAttachmentKind attachKind = WarGeneralAttachmentKind.Unassigned;
        int targetId = 0;

        if (hitKind == StrMapHitKind.Front && hitId > 0)
        {
            attachKind = WarGeneralAttachmentKind.Front;
            targetId = hitId;
        }
        else if (hitKind == StrMapHitKind.Zone && TryFindZone(in snap, hitId, out WarZoneView clickedZone) && clickedZone.Owner == localSide)
        {
            attachKind = clickedZone.Kind == WarZoneKind.Factory ? WarGeneralAttachmentKind.Factory : WarGeneralAttachmentKind.City;
            targetId = clickedZone.Id;
        }
        else
        {
            int nearFront = FindNearestFriendlyFrontId(in snap, wx, wz, 10000f);
            if (nearFront > 0)
            {
                attachKind = WarGeneralAttachmentKind.Front;
                targetId = nearFront;
            }
            else
            {
                int nearZone = FindNearestFriendlyZoneId(in snap, wx, wz, 16000f);
                if (nearZone > 0 && TryFindZone(in snap, nearZone, out WarZoneView z))
                {
                    attachKind = z.Kind == WarZoneKind.Factory ? WarGeneralAttachmentKind.Factory : WarGeneralAttachmentKind.City;
                    targetId = z.Id;
                }
            }
        }

        if (attachKind == WarGeneralAttachmentKind.Unassigned || targetId <= 0)
        {
            MfdMapInteractions.Echo("CLICK A FRIENDLY FRONT, FACTORY OR CITY");
            return;
        }

        WarOrderResult res = WarState.AssignGeneral(generalId, attachKind, targetId);
        if (res.Accepted)
        {
            CommandOverlayState.EmitOrderPing(wx, wz, 1);
            CommandOverlayState.SetPendingGeneralId(0);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(res, "GENERAL DISPATCHED");
    }

    private void ExecuteRightClick(DynamicMap map, GlobalPosition ground, Vector2 screen)
    {
        if (dragging || CommandOverlayState.ActiveStrTool != StrMapTool.None)
        {
            CancelDrag();
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            MfdMapInteractions.Echo("STR TOOL CANCELLED");
            return;
        }

        if (!localSeated) return;
        IReadOnlyList<int> selected = CommandOverlayState.SelectedBrigadeIds;
        if (selected.Count == 0) return;

        WarSnapshotView snap = WarState.Snapshot;

        // 1. Right-click hostile unit -> Focus Target Attack!
        UnitMapIcon contact = MfdMapInteractions.HoverContact(map, screen);
        if (contact != null && contact.unit != null && !contact.unit.disabled &&
            DynamicMap.GetFactionMode(contact.unit.NetworkHQ, false) == FactionMode.Enemy)
        {
            float tx = ground.x;
            float tz = ground.z;
            if (MapUiAccess.TryPosition(contact.unit, map.HQ, out Vector3 uPos))
            {
                tx = uPos.x;
                tz = uPos.z;
            }
            int focusId = unchecked((int)contact.unit.persistentID.Id);
            WarOrderResult res = default;
            bool accepted = false;
            for (int i = 0; i < selected.Count; i++)
            {
                int bId = selected[i];
                res = WarState.CommandBrigade(bId, WarBrigadeMission.MicroOverride, 0, StanceOf(in snap, bId), tx, tz, focusId);
                if (res.Accepted) accepted = true;
            }
            if (accepted) CommandOverlayState.EmitOrderPing(tx, tz, 2);
            EchoResult(res, "FOCUS TARGET ORDERED");
            return;
        }

        // 2. Right-click a friendly front -> Assign to Frontline!
        if (StrMapHitLayer.TryPickAt(screen, out StrMapHitKind hitKind, out int hitId))
        {
            if (hitKind == StrMapHitKind.Front && hitId > 0)
            {
                WarOrderResult res = default;
                bool accepted = false;
                for (int i = 0; i < selected.Count; i++)
                {
                    int bId = selected[i];
                    res = WarState.CommandBrigade(bId, WarBrigadeMission.Frontline, hitId, StanceOf(in snap, bId));
                    if (res.Accepted) accepted = true;
                }
                if (accepted)
                {
                    CommandOverlayState.SetSelectedFrontId(hitId);
                    CommandOverlayState.EmitOrderPing(ground.x, ground.z, 1);
                }
                EchoResult(res, "BRIGADE ASSIGNED TO FRONT");
                return;
            }

            // 3. Shift+RMB on a friendly zone -> Garrison!
            if (hitKind == StrMapHitKind.Zone && MfdMapInteractions.ShiftHeld() &&
                TryFindZone(in snap, hitId, out WarZoneView z) && z.Owner == localSide)
            {
                WarOrderResult res = default;
                bool accepted = false;
                for (int i = 0; i < selected.Count; i++)
                {
                    int bId = selected[i];
                    res = WarState.CommandBrigade(bId, WarBrigadeMission.Garrison, z.Id, StanceOf(in snap, bId), z.X, z.Z);
                    if (res.Accepted) accepted = true;
                }
                if (accepted) CommandOverlayState.EmitOrderPing(z.X, z.Z, 1);
                EchoResult(res, "GARRISON ORDERED");
                return;
            }
        }

        // 4. Right-click open ground -> Immediate Micro Override Move!
        WarOrderResult moveRes = default;
        bool anyMove = false;
        for (int i = 0; i < selected.Count; i++)
        {
            int bId = selected[i];
            moveRes = WarState.CommandBrigade(bId, WarBrigadeMission.MicroOverride, 0, StanceOf(in snap, bId), ground.x, ground.z, 0);
            if (moveRes.Accepted) anyMove = true;
        }
        if (anyMove) CommandOverlayState.EmitOrderPing(ground.x, ground.z, 0);
        EchoResult(moveRes, "BRIGADE MOVE ORDERED");
    }

    private void ContributeContextActions(
        float worldX,
        float worldZ,
        int frontId,
        int brigadeId,
        List<MapContextActionSpec> output)
    {
        if (output == null || !WarState.Available || localSide == 0) return;

        WarSnapshotView snap = WarState.Snapshot;

        // Resolve nearest front / zone if hit-layer did not hand one directly.
        int resolvedFrontId = frontId > 0 ? frontId : FindNearestFriendlyFrontId(in snap, worldX, worldZ, ContextFrontPickMeters);
        WarFrontView front = default;
        bool hasFront = resolvedFrontId > 0 && TryFindFront(in snap, resolvedFrontId, out front);

        int resolvedZoneId = FindNearestZoneWithinRadius(in snap, worldX, worldZ, ContextZonePickPaddingMeters);
        WarZoneView zone = default;
        bool hasZone = resolvedZoneId > 0 && TryFindZone(in snap, resolvedZoneId, out zone);

        int activeBrigadeId = brigadeId > 0 ? brigadeId : CommandOverlayState.PrimarySelectedBrigadeId;
        WarBrigadeView brigade = default;
        bool hasBrigade = activeBrigadeId > 0 && TryFindBrigade(in snap, activeBrigadeId, out brigade);

        if (!localSeated)
        {
            WarSeatView seat = WarState.GetSeat(localSide);
            if (!seat.HasPlayerSeat && seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat))
            {
                output.Add(new MapContextActionSpec(
                    "Take Command Seat",
                    "STR",
                    () => EchoResult(WarState.TakeSeat(), "COMMAND SEAT TAKEN"),
                    enabled: true,
                    accent: true));
            }
            return;
        }

        // Hostile zone -> Set Offensive Objective!
        if (hasZone && zone.Owner != localSide)
        {
            int attackFrontId = ResolveActiveFrontId(in snap, worldX, worldZ, usePositionFallback: true);
            if (attackFrontId > 0 && TryFindFront(in snap, attackFrontId, out WarFrontView attackFront))
            {
                WarZoneView capturedZone = zone;
                WarFrontView capturedFront = attackFront;
                output.Add(new MapContextActionSpec(
                    "Set Objective: " + capturedZone.Name,
                    "Front #" + capturedFront.Id,
                    () => IssueOffensiveOrder(capturedFront, capturedZone),
                    enabled: true,
                    accent: true));
            }
        }

        // Friendly zone -> Fortify / Dig Trenches, Assign General, Deploy Brigade!
        if (hasZone && zone.Owner == localSide)
        {
            WarZoneView capturedZone = zone;
            output.Add(new MapContextActionSpec(
                "Fortify / Dig Trenches",
                capturedZone.Name,
                () =>
                {
                    WarOrderResult r = WarState.FortifyZone(capturedZone.Id);
                    if (r.Accepted) CommandOverlayState.EmitOrderPing(capturedZone.X, capturedZone.Z, 1);
                    EchoResult(r, "FORTIFYING " + capturedZone.Name.ToUpperInvariant());
                },
                enabled: true));

            int genId = ResolveGeneralForAssignment(in snap);
            if (genId > 0)
            {
                WarGeneralAttachmentKind kind = capturedZone.Kind == WarZoneKind.Factory
                    ? WarGeneralAttachmentKind.Factory
                    : WarGeneralAttachmentKind.City;
                output.Add(new MapContextActionSpec(
                    "Assign General Here",
                    capturedZone.Name,
                    () =>
                    {
                        WarOrderResult r = WarState.AssignGeneral(genId, kind, capturedZone.Id);
                        if (r.Accepted) CommandOverlayState.EmitOrderPing(capturedZone.X, capturedZone.Z, 1);
                        EchoResult(r, "GENERAL ASSIGNED");
                    },
                    enabled: true));
            }

            if (hasBrigade)
            {
                int bId = activeBrigadeId;
                WarBrigadeStance stance = brigade.Stance;
                output.Add(new MapContextActionSpec(
                    "Garrison " + capturedZone.Name,
                    brigade.Name,
                    () =>
                    {
                        WarOrderResult r = WarState.CommandBrigade(bId, WarBrigadeMission.Garrison, capturedZone.Id, stance, capturedZone.X, capturedZone.Z);
                        if (r.Accepted) CommandOverlayState.EmitOrderPing(capturedZone.X, capturedZone.Z, 1);
                        EchoResult(r, "GARRISON ORDERED");
                    },
                    enabled: true));
            }

            output.Add(new MapContextActionSpec(
                "Deploy Brigade Here",
                "Open Production",
                () => MfdColumnFold.OpenStrTab(1),
                enabled: true));
        }

        // Front actions -> Execute/Halt, Assign General, Delete Drawn Line!
        if (hasFront)
        {
            WarFrontView capturedFront = front;
            bool nextExec = !capturedFront.ExecutePlan;
            output.Add(new MapContextActionSpec(
                nextExec ? "Execute Front #" + capturedFront.Id : "Halt Front #" + capturedFront.Id,
                "Plan",
                () =>
                {
                    WarOrderResult r = WarState.SetFrontExecute(capturedFront.Id, nextExec);
                    EchoResult(r, nextExec ? "FRONT EXECUTING" : "FRONT HALTED");
                },
                enabled: true,
                accent: nextExec));

            if (capturedFront.IsPlayerDrawn)
            {
                output.Add(new MapContextActionSpec(
                    "Delete Drawn Line",
                    "Front #" + capturedFront.Id,
                    () => EchoResult(WarState.DeleteFrontLine(capturedFront.Id), "DRAWN LINE DELETED"),
                    enabled: true));
            }
        }

        // Brigade actions -> Rejoin Front, Hold Fire / Balanced!
        if (hasBrigade)
        {
            int bId = activeBrigadeId;
            WarBrigadeView capturedBrigade = brigade;
            if (capturedBrigade.HasMicroOrder || capturedBrigade.Mission == WarBrigadeMission.MicroOverride)
            {
                output.Add(new MapContextActionSpec(
                    "Rejoin Front",
                    capturedBrigade.Name,
                    () => EchoResult(WarState.RejoinFront(bId), "BRIGADE REJOINING FRONT"),
                    enabled: true,
                    accent: true));
            }

            bool isHoldFire = capturedBrigade.Stance == WarBrigadeStance.HoldFire;
            WarBrigadeStance nextStance = isHoldFire ? WarBrigadeStance.Balanced : WarBrigadeStance.HoldFire;
            output.Add(new MapContextActionSpec(
                isHoldFire ? "Weapons Free (Balanced)" : "Hold Fire",
                capturedBrigade.Name,
                () =>
                {
                    int targetId = capturedBrigade.FrontId > 0 ? capturedBrigade.FrontId : capturedBrigade.TargetZoneId;
                    WarOrderResult r = WarState.CommandBrigade(
                        bId,
                        capturedBrigade.Mission,
                        targetId,
                        nextStance,
                        capturedBrigade.MicroTargetX,
                        capturedBrigade.MicroTargetZ,
                        capturedBrigade.FocusUnitId);
                    EchoResult(r, isHoldFire ? "WEAPONS FREE" : "HOLD FIRE ORDERED");
                },
                enabled: true));
        }
    }

    private void IssueOffensiveOrder(WarFrontView front, WarZoneView targetZone)
    {
        var order = new WarOrder
        {
            Side = localSide,
            Verb = WarVerbKind.Directive,
            FrontId = front.Id,
            Aggressiveness = front.Aggressiveness,
            Directive = new WarDirective
            {
                Intent = WarIntent.Secure,
                Priority = front.Directive.Priority,
                Support = front.Directive.Support,
                ObjectiveId = targetZone.Id,
                AirAssault = front.Directive.AirAssault,
            },
        };
        WarOrderResult res = WarState.SubmitOrder(order);
        if (res.Accepted)
        {
            WarState.SetFrontExecute(front.Id, true);
            CommandOverlayState.SetSelectedFrontId(front.Id);
            CommandOverlayState.EmitOrderPing(targetZone.X, targetZone.Z, 2);
        }
        EchoResult(res, "OFFENSIVE OBJECTIVE: " + targetZone.Name.ToUpperInvariant());
    }

    private void PruneStaleSelection()
    {
        IReadOnlyList<int> selected = CommandOverlayState.SelectedBrigadeIds;
        if (selected.Count == 0) return;
        WarSnapshotView snap = WarState.Snapshot;
        WarBrigadeView[] brigades = snap.Brigades;
        bool anyDead = false;
        for (int i = 0; i < selected.Count; i++)
        {
            if (!HasLiveFriendlyBrigade(brigades, localSide, selected[i]))
            {
                anyDead = true;
                break;
            }
        }
        if (!anyDead) return;

        brigadeScratch.Clear();
        for (int i = 0; i < selected.Count; i++)
        {
            int id = selected[i];
            if (HasLiveFriendlyBrigade(brigades, localSide, id))
                brigadeScratch.Add(id);
        }
        CommandOverlayState.SetSelectedBrigades(brigadeScratch);
    }

    private void CollectTargetBrigades(in WarSnapshotView snap, List<int> dest)
    {
        dest.Clear();
        IReadOnlyList<int> selected = CommandOverlayState.SelectedBrigadeIds;
        for (int i = 0; i < selected.Count; i++)
        {
            int id = selected[i];
            if (HasLiveFriendlyBrigade(snap.Brigades, localSide, id))
                dest.Add(id);
        }
    }

    private int ResolveActiveFrontId(in WarSnapshotView snap, float wx, float wz, bool usePositionFallback)
    {
        int sel = CommandOverlayState.SelectedFrontId;
        if (sel > 0 && TryFindFront(in snap, sel, out WarFrontView selFront) && selFront.Side == localSide)
            return sel;
        if (usePositionFallback)
        {
            int near = FindNearestFriendlyFrontId(in snap, wx, wz, 120000f);
            if (near > 0) return near;
        }
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
            if (fronts[i].Side == localSide) return fronts[i].Id;
        return 0;
    }

    private int ResolveGeneralForAssignment(in WarSnapshotView snap)
    {
        WarGeneralView[] generals = WarState.ReadGenerals(localSide);
        if (generals == null || generals.Length == 0) generals = snap.Generals;
        if (generals == null || generals.Length == 0) return 0;

        int pending = CommandOverlayState.PendingGeneralId;
        if (pending > 0)
        {
            for (int i = 0; i < generals.Length; i++)
                if (generals[i].Id == pending && generals[i].Side == localSide && generals[i].IsAlive)
                    return pending;
        }
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == localSide && generals[i].IsAlive &&
                generals[i].AttachmentKind == WarGeneralAttachmentKind.Unassigned)
                return generals[i].Id;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == localSide && generals[i].IsAlive)
                return generals[i].Id;
        return 0;
    }

    private WarBrigadeStance StanceOf(in WarSnapshotView snap, int brigadeId) =>
        TryFindBrigade(in snap, brigadeId, out WarBrigadeView b) ? b.Stance : WarBrigadeStance.Balanced;

    private int FindNearestFriendlyFrontId(in WarSnapshotView snap, float wx, float wz, float maxMeters)
    {
        float bestSq = maxMeters * maxMeters;
        int bestId = 0;
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != localSide) continue;
            if (!TryFrontAnchor(in snap, in f, out float fx, out float fz)) continue;
            float dx = fx - wx;
            float dz = fz - wz;
            float dSq = dx * dx + dz * dz;
            if (f.IsPlayerDrawn && f.ControlPoints != null && f.ControlPoints.Length >= 2)
            {
                for (int p = 0; p < f.ControlPoints.Length - 1; p++)
                {
                    float segSq = DistPointToSegmentSq(
                        wx, wz,
                        f.ControlPoints[p].X, f.ControlPoints[p].Z,
                        f.ControlPoints[p + 1].X, f.ControlPoints[p + 1].Z);
                    if (segSq < dSq) dSq = segSq;
                }
            }
            if (dSq < bestSq)
            {
                bestSq = dSq;
                bestId = f.Id;
            }
        }
        return bestId;
    }

    private int FindNearestFriendlyZoneId(in WarSnapshotView snap, float wx, float wz, float maxMeters) =>
        FindNearestZoneFiltered(in snap, wx, wz, maxMeters, requireFriendly: true, requireHostile: false);

    private int FindNearestHostileZoneId(in WarSnapshotView snap, float wx, float wz, float maxMeters) =>
        FindNearestZoneFiltered(in snap, wx, wz, maxMeters, requireFriendly: false, requireHostile: true);

    private int FindNearestAnyZoneId(in WarSnapshotView snap, float wx, float wz, float maxMeters) =>
        FindNearestZoneFiltered(in snap, wx, wz, maxMeters, requireFriendly: false, requireHostile: false);

    private int FindNearestZoneFiltered(
        in WarSnapshotView snap,
        float wx,
        float wz,
        float maxMeters,
        bool requireFriendly,
        bool requireHostile)
    {
        float bestSq = maxMeters * maxMeters;
        int bestId = 0;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (requireFriendly && z.Owner != localSide) continue;
            if (requireHostile && z.Owner == localSide) continue;
            float dx = z.X - wx;
            float dz = z.Z - wz;
            float dSq = dx * dx + dz * dz;
            if (dSq < bestSq)
            {
                bestSq = dSq;
                bestId = z.Id;
            }
        }
        return bestId;
    }

    private static int FindNearestZoneWithinRadius(in WarSnapshotView snap, float wx, float wz, float minRadiusMeters)
    {
        float bestSq = float.MaxValue;
        int bestId = 0;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            float reach = Mathf.Max(z.RadiusM * 1.4f, minRadiusMeters);
            float dx = z.X - wx;
            float dz = z.Z - wz;
            float dSq = dx * dx + dz * dz;
            if (dSq <= reach * reach && dSq < bestSq)
            {
                bestSq = dSq;
                bestId = z.Id;
            }
        }
        return bestId;
    }

    internal static bool TryFrontAnchor(in WarSnapshotView snap, in WarFrontView front, out float x, out float z)
    {
        if (front.IsPlayerDrawn && front.ControlPoints != null && front.ControlPoints.Length > 0)
        {
            WarPoint mid = front.ControlPoints[front.ControlPoints.Length / 2];
            x = mid.X;
            z = mid.Z;
            return true;
        }
        IReadOnlyList<WarFrontLineView> lines = snap.FrontLines;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].ComponentId == front.ComponentId && lines[i].Points != null && lines[i].Points.Length > 0)
            {
                WarPoint mid = lines[i].Points[lines[i].Points.Length / 2];
                x = mid.X;
                z = mid.Z;
                return true;
            }
        }
        if (front.HqZoneId > 0 && TryFindZone(in snap, front.HqZoneId, out WarZoneView hq))
        {
            x = hq.X;
            z = hq.Z;
            return true;
        }
        x = z = 0f;
        return false;
    }

    private static bool TryFindFront(in WarSnapshotView snap, int frontId, out WarFrontView front)
    {
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            if (fronts[i].Id == frontId)
            {
                front = fronts[i];
                return true;
            }
        }
        front = default;
        return false;
    }

    private static bool TryFindZone(in WarSnapshotView snap, int zoneId, out WarZoneView zone)
    {
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            if (zones[i].Id == zoneId)
            {
                zone = zones[i];
                return true;
            }
        }
        zone = default;
        return false;
    }

    private static bool TryFindBrigade(in WarSnapshotView snap, int brigadeId, out WarBrigadeView brigade)
    {
        WarBrigadeView[] list = snap.Brigades;
        if (list != null)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Id == brigadeId)
                {
                    brigade = list[i];
                    return true;
                }
            }
        }
        brigade = default;
        return false;
    }

    private static bool TryFindGeneral(in WarSnapshotView snap, int generalId, out WarGeneralView general)
    {
        WarGeneralView[] list = snap.Generals;
        if (list != null)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Id == generalId)
                {
                    general = list[i];
                    return true;
                }
            }
        }
        general = default;
        return false;
    }

    private static bool HasLiveFriendlyBrigade(WarBrigadeView[] brigades, byte side, int id)
    {
        if (brigades == null || id <= 0) return false;
        for (int i = 0; i < brigades.Length; i++)
            if (brigades[i].Id == id && brigades[i].Side == side && brigades[i].AliveCount > 0)
                return true;
        return false;
    }

    private static float TotalSpanMeters(List<WarPoint> pts)
    {
        float sum = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            float dx = pts[i + 1].X - pts[i].X;
            float dz = pts[i + 1].Z - pts[i].Z;
            sum += Mathf.Sqrt(dx * dx + dz * dz);
        }
        return sum;
    }

    private static float DistPointToSegmentSq(float px, float pz, float ax, float az, float bx, float bz)
    {
        float vx = bx - ax;
        float vz = bz - az;
        float lenSq = vx * vx + vz * vz;
        if (lenSq < 1e-3f)
        {
            float dx0 = px - ax;
            float dz0 = pz - az;
            return dx0 * dx0 + dz0 * dz0;
        }
        float t = Mathf.Clamp01(((px - ax) * vx + (pz - az) * vz) / lenSq);
        float cx = ax + vx * t;
        float cz = az + vz * t;
        float dx = px - cx;
        float dz = pz - cz;
        return dx * dx + dz * dz;
    }

    private void CancelDrag()
    {
        dragging = false;
        dragTool = StrMapTool.None;
        hoverSnapZoneId = 0;
        dragPoints.Clear();
    }

    private static void EchoResult(WarOrderResult res, string fallback)
    {
        string msg = !string.IsNullOrEmpty(res.CausalSentence) ? res.CausalSentence : fallback;
        if (!string.IsNullOrEmpty(msg)) MfdMapInteractions.Echo(msg.ToUpperInvariant());
    }
}
