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
    Group = 1,
    AirPackage = 2,
    General = 3,
    Front = 4,
    Zone = 5,
}

// Fold-safe theater commander controller running strictly after MapUiManager (order 100)
// so 3D Relief projection is always fresh in the same frame.
// Enforces unified input priority:
//   UnitControl FireControl > MapPicker > STR Armed Tool > Wingman Map Tool > STR Hit Pick > Vanilla.
[DefaultExecutionOrder(150)]
internal sealed class StrCommanderController : MonoBehaviour, ISceneService
{
    private const string PauseOwner = "command.str";
    private const string ContextKey = "boscali.str.context";
    private const int DragProbePriority = 100;
    private const int MaxDragPoints = 20;
    private const float MinDragScreenPx = 18f;
    private const float MinDragSpanMeters = 150f;
    private const float MinDragSampleMeters = 350f;
    private const float DragSampleScreenStepPx = 22f;
    private const float ContextZonePickPaddingMeters = 2200f;
    private const float ContextFrontPickMeters = 6000f;

    private static readonly WarPoint[] EmptyPoints = Array.Empty<WarPoint>();
    private static readonly List<int> groupScratch = new List<int>(16);

    internal static StrCommanderController Active { get; private set; }
    internal static bool SamplingCursor { get; private set; }

    private readonly List<WarPoint> dragPoints = new List<WarPoint>(MaxDragPoints);
    private bool registered;
    private bool pauseHeld;
    private bool commanderUiActive;
    private bool localSeated;
    private bool localCanCommand;
    private byte localSide;

    private bool dragging;
    private StrMapTool dragTool;
    private WarPoint dragStartWorld;
    private WarPoint dragCurrentWorld;
    private Vector2 dragStartScreen;
    private Vector2 dragCurrentScreen;
    private int hoverSnapZoneId;
    private int dragReleaseFrame = -1;

    internal static bool IsDragging => Active != null && Active.dragging;
    internal static StrMapTool DragTool => Active != null ? Active.dragTool : StrMapTool.None;
    internal static IReadOnlyList<WarPoint> DragPoints => Active != null ? Active.dragPoints : EmptyPoints;
    internal static WarPoint DragStartWorld => Active != null ? Active.dragStartWorld : default;
    internal static WarPoint DragCurrentWorld => Active != null ? Active.dragCurrentWorld : default;
    internal static Vector2 DragStartScreen => Active != null ? Active.dragStartScreen : default;
    internal static int HoverSnapZoneId => Active != null ? Active.hoverSnapZoneId : 0;
    internal static bool LocalSeated => Active != null && Active.localSeated;
    internal static bool LocalCanCommand => Active != null && Active.localCanCommand;
    internal static byte LocalSide => Active != null ? Active.localSide : (byte)0;
    internal static bool CommanderUiActive => Active != null && Active.commanderUiActive;

    internal static bool IsDefendDragLine =>
        Active != null &&
        Active.dragging &&
        Active.dragTool == StrMapTool.Defend &&
        Active.HasDraggedEnoughScreen() &&
        Active.dragPoints.Count >= 2 &&
        TotalSpanMeters(Active.dragPoints) >= MinDragSpanMeters;

    private bool HasDraggedEnoughScreen() =>
        (dragCurrentScreen - dragStartScreen).sqrMagnitude >= MinDragScreenPx * MinDragScreenPx;

    internal static bool HoldsPause =>
        !Application.isBatchMode &&
        Active != null &&
        Active.commanderUiActive &&
        !UnitControlState.IsFireControlMapActive &&
        !MapPicker.IsBusy &&
        (Active.dragging ||
         CommandOverlayState.ActiveStrTool != StrMapTool.None ||
         CommandOverlayState.SelectedGroupIds.Count > 0);

    internal static bool IsDragTool(StrMapTool tool) =>
        tool == StrMapTool.Attack ||
        tool == StrMapTool.Defend;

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
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        if (Active.dragging || Active.dragReleaseFrame == Time.frameCount)
            return true;
        if (Active.localCanCommand &&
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
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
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
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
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
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        if (Active.dragging || CommandOverlayState.ActiveStrTool != StrMapTool.None)
            return true;
        if (!Active.localCanCommand)
            return false;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
            return false;
        if (WingRosterState.MapMenu.TakesRightClick)
            return false;
        if (CommandOverlayState.SelectedGroupIds.Count == 0)
            return false;

        // Macro-only RMB: claim right-click strictly over a friendly Front or friendly Zone.
        // Open ground / hostile clicks open the clean MapContextCard instead of micro-moving units.
        return Active.IsPointerOverFriendlyFrontOrZone(Input.mousePosition);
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
        if (!Active.localCanCommand)
        {
            MfdMapInteractions.Echo("TAKE COMMAND SEAT FIRST");
            return;
        }
        Active.CancelDrag();
        CommandOverlayState.SetCommanderMode(true);
        CommandOverlayState.SetActiveStrTool(tool);
    }

    internal static void ExitCommanderMode()
    {
        if (Active != null) Active.CancelDrag();
        CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        CommandOverlayState.ClearSelectedGroups();
        CommandOverlayState.SetSelectedAirPackage(0);
        MfdColumnFold.ExitCommander();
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
        localCanCommand = false;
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
        if (!DynamicMap.mapMaximized || !commanderUiActive || !localCanCommand)
            return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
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
        bool spDirect = warUp && localSide != 0 &&
            GameManager.gameState == GameState.SinglePlayer &&
            MissionProfile.AllowsModule("living-war") &&
            !seat.HasPlayerSeat && seat.LocalCanTake;
        localCanCommand = localSeated || spDirect;

        bool strOpen = MfdPanelDock.IsStrOpen();
        if (strOpen && warUp && localSide != 0 && !CommandOverlayState.CommanderMode)
            CommandOverlayState.SetCommanderMode(true);

        bool nonStrOpen = !strOpen && !MfdColumnFold.Folded && HasOtherOpenPanel();
        commanderUiActive = warUp && localSide != 0 &&
            (strOpen ||
             (!nonStrOpen && CommandOverlayState.IsCommanderActive) ||
             CommandOverlayState.ActiveStrTool != StrMapTool.None);

        bool higherPriorityModal = UnitControlState.IsFireControlMapActive || MapPicker.IsBusy;
        if (!commanderUiActive || !localCanCommand || higherPriorityModal)
        {
            if (!localCanCommand && CommandOverlayState.ActiveStrTool != StrMapTool.None)
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            if (nonStrOpen && CommandOverlayState.ActiveStrTool != StrMapTool.None)
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            CancelDrag();
        }

        if (commanderUiActive)
        {
            PruneStaleSelection();
            if (!higherPriorityModal)
            {
                HandleEscapeAndKeys();
                TickDragGesture(map);
            }
        }

        SyncPause(HoldsPause);
        StrMapHitLayer.Sync(map, commanderUiActive);
        StrMapToolbar.Sync(map, commanderUiActive);
    }

    private bool IsPointerOverFriendlyFrontOrZone(Vector2 screen)
    {
        if (!StrMapHitLayer.TryPickAt(screen, out StrMapHitKind hitKind, out int hitId))
            return false;
        if (hitKind == StrMapHitKind.Front && hitId > 0)
            return true;
        if (hitKind == StrMapHitKind.Zone && hitId > 0)
        {
            WarSnapshotView snap = WarState.ViewerSnapshot;
            return TryFindZone(in snap, hitId, out WarZoneView z) && z.Owner == localSide;
        }
        return false;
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
            if (CommandOverlayState.SelectedGroupIds.Count > 0 && !MapContextCard.Visible && !MapPicker.IsBusy)
            {
                CommandOverlayState.ClearSelectedGroups();
                MfdMapInteractions.Echo("GROUP SELECTION CLEARED");
            }
        }
    }

    private void TickDragGesture(DynamicMap map)
    {
        if (!localCanCommand)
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
            dragStartScreen = mouse;
            dragCurrentScreen = mouse;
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

        dragCurrentScreen = Input.mousePosition;
        bool hasWorld = TryGetWorldAtCursor(map, out GlobalPosition curWorld);
        if (hasWorld && float.IsFinite(curWorld.x) && float.IsFinite(curWorld.z))
            dragCurrentWorld = new WarPoint(curWorld.x, curWorld.z);

        if (Input.GetMouseButton(0))
        {
            WarSnapshotView snap = WarState.ViewerSnapshot;
            if (dragTool == StrMapTool.Defend)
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
                hoverSnapZoneId = !IsDefendDragLine
                    ? FindNearestFriendlyZoneId(in snap, dragCurrentWorld.X, dragCurrentWorld.Z, 16000f)
                    : 0;
            }
            else if (dragTool == StrMapTool.Attack)
            {
                hoverSnapZoneId = FindNearestHostileZoneId(in snap, dragCurrentWorld.X, dragCurrentWorld.Z, 16000f);
            }
            return;
        }

        // Mouse released: commit immediately.
        CommitDrag(map);
        dragReleaseFrame = Time.frameCount;
        CancelDrag();
    }

    private void CommitDrag(DynamicMap map)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;

        if (dragTool == StrMapTool.Defend)
        {
            bool draggedEnough = HasDraggedEnoughScreen();
            if (draggedEnough && dragPoints.Count > 0 && dragPoints.Count < MaxDragPoints)
            {
                WarPoint last = dragPoints[dragPoints.Count - 1];
                float dx = dragCurrentWorld.X - last.X;
                float dz = dragCurrentWorld.Z - last.Z;
                if (dx * dx + dz * dz >= 2500f)
                    dragPoints.Add(dragCurrentWorld);
            }

            if (draggedEnough && dragPoints.Count >= 2 && TotalSpanMeters(dragPoints) >= MinDragSpanMeters)
            {
                WarPoint[] pts = new WarPoint[dragPoints.Count];
                for (int i = 0; i < dragPoints.Count; i++) pts[i] = dragPoints[i];

                WarOrderResult res = WarState.DrawFrontLine(0, true, pts);
                WarPoint mid = pts[pts.Length / 2];
                if (res.Accepted)
                {
                    CommandOverlayState.EmitOrderPing(mid.X, mid.Z, 1);
                    CommandOverlayState.SetActiveStrTool(StrMapTool.None);
                }
                EchoResult(res, "FALLBACK LINE DRAWN");
                return;
            }

            // Short click (<18px screen drag) with DEFEND tool: garrison selected groups on friendly zone, or fortify it.
            CommitDefendZoneClick(in snap, dragCurrentWorld.X, dragCurrentWorld.Z, Input.mousePosition);
            return;
        }

        if (dragTool == StrMapTool.Attack)
        {
            // Bug #5b fix: resolve origin front from drag start position FIRST so dragging from an unselected front
            // issues the offensive from THAT front instead of silently overriding the selected front.
            int frontId = FindNearestFriendlyFrontId(in snap, dragStartWorld.X, dragStartWorld.Z, 14000f);
            if (frontId <= 0)
                frontId = ResolveActiveFrontId(in snap, dragStartWorld.X, dragStartWorld.Z, usePositionFallback: true);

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

    private void CommitDefendZoneClick(in WarSnapshotView snap, float wx, float wz, Vector2 screen)
    {
        int zoneId = 0;
        if (StrMapHitLayer.TryPickAt(screen, out StrMapHitKind hitKind, out int hitId) &&
            hitKind == StrMapHitKind.Zone &&
            TryFindZone(in snap, hitId, out WarZoneView picked) &&
            picked.Owner == localSide)
        {
            zoneId = picked.Id;
        }
        if (zoneId <= 0)
            zoneId = FindNearestFriendlyZoneId(in snap, wx, wz, 22000f);

        if (zoneId <= 0 || !TryFindZone(in snap, zoneId, out WarZoneView zone))
        {
            MfdMapInteractions.Echo("CLICK A FRIENDLY ZONE OR DRAG A FALLBACK LINE");
            return;
        }

        CollectTargetGroups(in snap, groupScratch);
        if (groupScratch.Count > 0)
        {
            WarOrderResult last = default;
            bool anyAccepted = false;
            for (int i = 0; i < groupScratch.Count; i++)
            {
                int gId = groupScratch[i];
                last = WarState.CommandGroup(gId, WarGroupMission.Garrison, zone.Id, StanceOf(in snap, gId));
                if (last.Accepted) anyAccepted = true;
            }
            if (anyAccepted)
            {
                CommandOverlayState.EmitOrderPing(zone.X, zone.Z, 1);
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            }
            EchoResult(last, "GARRISON ORDERED: " + zone.Name.ToUpperInvariant());
            return;
        }

        WarOrderResult fort = WarState.FortifyZone(zone.Id);
        if (fort.Accepted)
        {
            CommandOverlayState.EmitOrderPing(zone.X, zone.Z, 1);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(fort, "FORTIFYING " + zone.Name.ToUpperInvariant());
    }

    private void ExecuteMapClick(StrMapHitKind hitKind, int hitId, float worldX, float worldZ, bool shiftHeld)
    {
        if (!commanderUiActive || UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;

        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        if (armed == StrMapTool.None)
        {
            switch (hitKind)
            {
                case StrMapHitKind.Group:
                    CommandOverlayState.SetSelectedAirPackage(0);
                    if (shiftHeld) CommandOverlayState.ToggleSelectedGroup(hitId);
                    else CommandOverlayState.SetSelectedGroup(hitId);
                    if (TryFindGroup(in snap, hitId, out WarGroupView group))
                    {
                        if (group.FrontId > 0) CommandOverlayState.SetSelectedFrontId(group.FrontId);
                        int count = CommandOverlayState.SelectedGroupIds.Count;
                        MfdMapInteractions.Echo(count > 1 ? count + " BATTLE GROUPS SELECTED" : group.Name.ToUpperInvariant());
                    }
                    break;

                case StrMapHitKind.AirPackage:
                    CommandOverlayState.SetSelectedAirPackage(hitId);
                    if (TryFindAirPackage(in snap, hitId, out WarAirPackageView pkg))
                    {
                        if (pkg.TargetFrontId > 0) CommandOverlayState.SetSelectedFrontId(pkg.TargetFrontId);
                        MfdMapInteractions.Echo(pkg.Callsign.ToUpperInvariant() + " · " + AirPhaseLabel(pkg.Phase));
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

        if (!localCanCommand)
        {
            MfdMapInteractions.Echo("TAKE COMMAND SEAT FIRST");
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }

        switch (armed)
        {
            case StrMapTool.AirPackage:
                CommitAirPackageClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
            case StrMapTool.DeployGroup:
                CommitDeployGroupClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
            case StrMapTool.AssignGeneral:
                CommitAssignGeneralClick(in snap, hitKind, hitId, worldX, worldZ);
                break;
        }
    }

    private void CommitAirPackageClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        int frontId = 0;
        int zoneId = 0;
        float pingX = wx;
        float pingZ = wz;

        if (hitKind == StrMapHitKind.Front && hitId > 0 && TryFindFront(in snap, hitId, out WarFrontView clickedFront))
        {
            frontId = clickedFront.Id;
            if (TryFrontAnchor(in snap, in clickedFront, out float fx, out float fz)) { pingX = fx; pingZ = fz; }
        }
        else if (hitKind == StrMapHitKind.Zone && hitId > 0 && TryFindZone(in snap, hitId, out WarZoneView clickedZone))
        {
            zoneId = clickedZone.Id;
            pingX = clickedZone.X;
            pingZ = clickedZone.Z;
        }
        else
        {
            int nearZone = FindNearestAnyZoneId(in snap, wx, wz, 14000f);
            if (nearZone > 0 && TryFindZone(in snap, nearZone, out WarZoneView nz))
            {
                zoneId = nz.Id;
                pingX = nz.X;
                pingZ = nz.Z;
            }
            else
            {
                int nearFront = FindNearestFriendlyFrontId(in snap, wx, wz, 22000f);
                if (nearFront > 0 && TryFindFront(in snap, nearFront, out WarFrontView nf))
                {
                    frontId = nf.Id;
                    if (TryFrontAnchor(in snap, in nf, out float fx, out float fz)) { pingX = fx; pingZ = fz; }
                }
            }
        }

        if (frontId <= 0 && zoneId <= 0)
        {
            MfdMapInteractions.Echo("CLICK A FRONT OR ZONE FOR AIR PACKAGE");
            return;
        }

        WarAirPackageKind kind = CommandOverlayState.PendingAirPackageKind;
        WarOrderResult res = WarState.LaunchAirPackage(kind, frontId, zoneId);
        if (res.Accepted)
        {
            CommandOverlayState.EmitOrderPing(pingX, pingZ, 2);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(res, "AIR PACKAGE DISPATCHED");
    }

    private void CommitDeployGroupClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        int zoneId = 0;
        if (hitKind == StrMapHitKind.Zone && hitId > 0 && TryFindZone(in snap, hitId, out WarZoneView picked) && picked.Owner == localSide)
            zoneId = picked.Id;
        if (zoneId <= 0)
            zoneId = FindNearestFriendlyZoneId(in snap, wx, wz, 24000f);
        if (zoneId <= 0 || !TryFindZone(in snap, zoneId, out WarZoneView zone))
        {
            MfdMapInteractions.Echo("CLICK A FRIENDLY BASE OR FACTORY TO DEPLOY");
            return;
        }

        int assignFront = ResolveActiveFrontId(in snap, zone.X, zone.Z, usePositionFallback: true);
        WarOrderResult res = WarState.DeployGroup(
            CommandOverlayState.PendingGroupTemplate,
            zone.Id,
            assignFront,
            CommandOverlayState.PendingGroupEmergencyBuy);
        if (res.Accepted)
        {
            CommandOverlayState.EmitOrderPing(zone.X, zone.Z, 1);
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        EchoResult(res, "BATTLE GROUP DEPLOYED AT " + zone.Name.ToUpperInvariant());
    }

    private void CommitAssignGeneralClick(in WarSnapshotView snap, StrMapHitKind hitKind, int hitId, float wx, float wz)
    {
        int generalId = ResolveGeneralForAssignment(in snap);
        if (generalId <= 0)
        {
            MfdMapInteractions.Echo("NO AVAILABLE OFFICER");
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
        EchoResult(res, "OFFICER DISPATCHED");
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

        if (!localCanCommand) return;
        IReadOnlyList<int> selected = CommandOverlayState.SelectedGroupIds;
        if (selected.Count == 0) return;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        if (!StrMapHitLayer.TryPickAt(screen, out StrMapHitKind hitKind, out int hitId))
            return;

        // 1. RMB friendly front -> assign ALL selected groups to Frontline or Fallback (Bug #5c fix).
        if (hitKind == StrMapHitKind.Front && hitId > 0 && TryFindFront(in snap, hitId, out WarFrontView front))
        {
            WarGroupMission mission = front.IsFallbackLine ? WarGroupMission.Fallback : WarGroupMission.Frontline;
            WarOrderResult res = default;
            bool accepted = false;
            for (int i = 0; i < selected.Count; i++)
            {
                int gId = selected[i];
                res = WarState.CommandGroup(gId, mission, hitId, StanceOf(in snap, gId));
                if (res.Accepted) accepted = true;
            }
            if (accepted)
            {
                CommandOverlayState.SetSelectedFrontId(hitId);
                CommandOverlayState.EmitOrderPing(ground.x, ground.z, 1);
            }
            EchoResult(res, front.IsFallbackLine ? "GROUPS ASSIGNED TO FALLBACK LINE" : "GROUPS ASSIGNED TO FRONT");
            return;
        }

        // 2. RMB friendly zone -> garrison ALL selected groups at that zone.
        if (hitKind == StrMapHitKind.Zone && hitId > 0 &&
            TryFindZone(in snap, hitId, out WarZoneView z) && z.Owner == localSide)
        {
            WarOrderResult res = default;
            bool accepted = false;
            for (int i = 0; i < selected.Count; i++)
            {
                int gId = selected[i];
                res = WarState.CommandGroup(gId, WarGroupMission.Garrison, z.Id, StanceOf(in snap, gId));
                if (res.Accepted) accepted = true;
            }
            if (accepted) CommandOverlayState.EmitOrderPing(z.X, z.Z, 1);
            EchoResult(res, "GARRISON ORDERED: " + z.Name.ToUpperInvariant());
        }
        _ = map;
    }

    private void ContributeContextActions(
        float worldX,
        float worldZ,
        int frontId,
        int groupId,
        List<MapContextActionSpec> output)
    {
        if (output == null || !WarState.Available || localSide == 0) return;

        WarSnapshotView snap = WarState.ViewerSnapshot;

        int resolvedFrontId = frontId > 0 ? frontId : FindNearestFriendlyFrontId(in snap, worldX, worldZ, ContextFrontPickMeters);
        WarFrontView front = default;
        bool hasFront = resolvedFrontId > 0 && TryFindFront(in snap, resolvedFrontId, out front);

        int resolvedZoneId = FindNearestZoneWithinRadius(in snap, worldX, worldZ, ContextZonePickPaddingMeters);
        WarZoneView zone = default;
        bool hasZone = resolvedZoneId > 0 && TryFindZone(in snap, resolvedZoneId, out zone);

        int activeGroupId = groupId > 0 ? groupId : CommandOverlayState.PrimarySelectedGroupId;
        WarGroupView group = default;
        bool hasGroup = activeGroupId > 0 && TryFindGroup(in snap, activeGroupId, out group);

        if (!localCanCommand)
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

        bool hostileZoneHit = hasZone && zone.Owner != localSide;

        // Hostile zone -> 1-click Objective + CAS Air Strike + SEAD + Air Assault.
        if (hostileZoneHit)
        {
            WarZoneView capturedZone = zone;
            int attackFrontId = ResolveActiveFrontId(in snap, worldX, worldZ, usePositionFallback: true);
            if (attackFrontId > 0 && TryFindFront(in snap, attackFrontId, out WarFrontView attackFront))
            {
                WarFrontView capturedFront = attackFront;
                output.Add(new MapContextActionSpec(
                    "Set Objective: " + capturedZone.Name,
                    "Front #" + capturedFront.Id,
                    () => IssueOffensiveOrder(capturedFront, capturedZone),
                    enabled: true,
                    accent: true));
            }

            output.Add(new MapContextActionSpec(
                "Launch Air Strike: " + capturedZone.Name,
                "CAS",
                () => DispatchAirContext(WarAirPackageKind.CasStrike, 0, capturedZone.Id, capturedZone.X, capturedZone.Z, "CAS STRIKE DISPATCHED"),
                enabled: true));

            output.Add(new MapContextActionSpec(
                "Launch SEAD: " + capturedZone.Name,
                "SEAD",
                () => DispatchAirContext(WarAirPackageKind.Sead, 0, capturedZone.Id, capturedZone.X, capturedZone.Z, "SEAD FLIGHT DISPATCHED"),
                enabled: true));

            output.Add(new MapContextActionSpec(
                "Launch Air Assault: " + capturedZone.Name,
                "Helo",
                () => DispatchAirContext(WarAirPackageKind.HeloAirAssault, 0, capturedZone.Id, capturedZone.X, capturedZone.Z, "AIR ASSAULT DISPATCHED"),
                enabled: true));
        }

        // Friendly zone -> Fortify, Garrison selected groups, Assign Officer, Deploy Group.
        if (hasZone && zone.Owner == localSide)
        {
            WarZoneView capturedZone = zone;
            output.Add(new MapContextActionSpec(
                "Fortify Zone",
                capturedZone.Name,
                () =>
                {
                    WarOrderResult r = WarState.FortifyZone(capturedZone.Id);
                    if (r.Accepted) CommandOverlayState.EmitOrderPing(capturedZone.X, capturedZone.Z, 1);
                    EchoResult(r, "FORTIFYING " + capturedZone.Name.ToUpperInvariant());
                },
                enabled: true));

            if (hasGroup)
            {
                int fallbackId = activeGroupId;
                int selCount = CommandOverlayState.SelectedGroupIds.Count;
                string sub = selCount > 1 ? selCount + " Groups" : group.Name;
                output.Add(new MapContextActionSpec(
                    "Garrison " + capturedZone.Name,
                    sub,
                    () => CommandSelectedOrSingleGroup(fallbackId, WarGroupMission.Garrison, capturedZone.Id, capturedZone.X, capturedZone.Z, "GARRISON ORDERED"),
                    enabled: true));
            }

            int genId = ResolveGeneralForAssignment(in snap);
            if (genId > 0)
            {
                WarGeneralAttachmentKind kind = capturedZone.Kind == WarZoneKind.Factory
                    ? WarGeneralAttachmentKind.Factory
                    : WarGeneralAttachmentKind.City;
                output.Add(new MapContextActionSpec(
                    "Assign Officer Here",
                    capturedZone.Name,
                    () =>
                    {
                        WarOrderResult r = WarState.AssignGeneral(genId, kind, capturedZone.Id);
                        if (r.Accepted) CommandOverlayState.EmitOrderPing(capturedZone.X, capturedZone.Z, 1);
                        EchoResult(r, "OFFICER ASSIGNED");
                    },
                    enabled: true));
            }

            output.Add(new MapContextActionSpec(
                "Deploy Battle Group",
                "Open HQ",
                () => MfdColumnFold.OpenStrTab(2),
                enabled: true));
        }

        // Front actions -> 1-click Posture switches, Main Effort toggle, CAP/SEAD/Air Assault, Delete Drawn Line.
        if (hasFront)
        {
            WarFrontView capturedFront = front;
            string frontTag = "Front #" + capturedFront.Id;
            float pingX = worldX;
            float pingZ = worldZ;
            if (TryFrontAnchor(in snap, in capturedFront, out float fx, out float fz)) { pingX = fx; pingZ = fz; }

            if (capturedFront.Posture != WarPosture.Hold)
            {
                output.Add(new MapContextActionSpec(
                    "Posture: Hold",
                    frontTag,
                    () => IssueFrontPostureOrder(capturedFront.Id, WarPosture.Hold, pingX, pingZ, "FRONT #" + capturedFront.Id + " HOLDING"),
                    enabled: true));
            }
            if (capturedFront.Posture != WarPosture.Advance)
            {
                output.Add(new MapContextActionSpec(
                    "Posture: Advance",
                    frontTag,
                    () => IssueFrontPostureOrder(capturedFront.Id, WarPosture.Advance, pingX, pingZ, "FRONT #" + capturedFront.Id + " ADVANCING"),
                    enabled: true,
                    accent: true));
            }
            if (capturedFront.Posture != WarPosture.Breakthrough)
            {
                output.Add(new MapContextActionSpec(
                    "Posture: Breakthrough",
                    frontTag,
                    () => IssueFrontPostureOrder(capturedFront.Id, WarPosture.Breakthrough, pingX, pingZ, "FRONT #" + capturedFront.Id + " BREAKTHROUGH"),
                    enabled: true,
                    accent: true));
            }
            if (capturedFront.Posture != WarPosture.FallBack)
            {
                output.Add(new MapContextActionSpec(
                    "Posture: Fall Back",
                    frontTag,
                    () => IssueFrontPostureOrder(capturedFront.Id, WarPosture.FallBack, pingX, pingZ, "FRONT #" + capturedFront.Id + " FALLING BACK"),
                    enabled: true));
            }

            bool isMain = capturedFront.Directive.Priority == WarPriority.Main;
            output.Add(new MapContextActionSpec(
                isMain ? "Clear Main Effort" : "Set Main Effort",
                frontTag,
                () => IssueFrontMainEffortToggle(capturedFront),
                enabled: true));

            output.Add(new MapContextActionSpec(
                "Launch CAP Sweep",
                frontTag,
                () => DispatchAirContext(WarAirPackageKind.CapSweep, capturedFront.Id, 0, pingX, pingZ, "CAP SWEEP DISPATCHED"),
                enabled: true));

            if (!hostileZoneHit)
            {
                output.Add(new MapContextActionSpec(
                    "Launch SEAD",
                    frontTag,
                    () => DispatchAirContext(WarAirPackageKind.Sead, capturedFront.Id, 0, pingX, pingZ, "SEAD FLIGHT DISPATCHED"),
                    enabled: true));

                output.Add(new MapContextActionSpec(
                    "Launch Air Assault",
                    frontTag,
                    () => DispatchAirContext(WarAirPackageKind.HeloAirAssault, capturedFront.Id, 0, pingX, pingZ, "AIR ASSAULT DISPATCHED"),
                    enabled: true));
            }

            if (capturedFront.IsPlayerDrawn)
            {
                output.Add(new MapContextActionSpec(
                    "Delete Drawn Line",
                    frontTag,
                    () => EchoResult(WarState.DeleteFrontLine(capturedFront.Id), "DRAWN LINE DELETED"),
                    enabled: true));
            }
        }

        // Battle Group macro actions (applied to ALL multi-selected groups).
        if (hasGroup)
        {
            int fallbackId = activeGroupId;
            int selCount = CommandOverlayState.SelectedGroupIds.Count;
            string sub = selCount > 1 ? selCount + " Groups" : group.Name;
            bool isHoldFire = group.Stance == WarGroupStance.HoldFire;
            WarGroupStance nextStance = isHoldFire ? WarGroupStance.Balanced : WarGroupStance.HoldFire;

            output.Add(new MapContextActionSpec(
                isHoldFire ? "Weapons Free (Balanced)" : "Hold Fire",
                sub,
                () => ApplyStanceToSelectedOrSingle(fallbackId, nextStance, isHoldFire ? "WEAPONS FREE" : "HOLD FIRE ORDERED"),
                enabled: true));

            if (group.Mission != WarGroupMission.Reserve)
            {
                output.Add(new MapContextActionSpec(
                    "Pull to Reserve",
                    sub,
                    () => CommandSelectedOrSingleGroup(fallbackId, WarGroupMission.Reserve, 0, group.X, group.Z, "GROUPS MOVED TO RESERVE"),
                    enabled: true));
            }
        }
    }

    private void CommandSelectedOrSingleGroup(int fallbackId, WarGroupMission mission, int targetId, float pingX, float pingZ, string echo)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        CollectTargetGroups(in snap, groupScratch);
        if (groupScratch.Count == 0 && fallbackId > 0) groupScratch.Add(fallbackId);

        WarOrderResult last = default;
        bool accepted = false;
        for (int i = 0; i < groupScratch.Count; i++)
        {
            int id = groupScratch[i];
            last = WarState.CommandGroup(id, mission, targetId, StanceOf(in snap, id));
            if (last.Accepted) accepted = true;
        }
        if (accepted && (pingX != 0f || pingZ != 0f))
            CommandOverlayState.EmitOrderPing(pingX, pingZ, 1);
        EchoResult(last, echo);
    }

    private void ApplyStanceToSelectedOrSingle(int fallbackId, WarGroupStance stance, string echo)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        CollectTargetGroups(in snap, groupScratch);
        if (groupScratch.Count == 0 && fallbackId > 0) groupScratch.Add(fallbackId);

        WarOrderResult last = default;
        for (int i = 0; i < groupScratch.Count; i++)
        {
            int id = groupScratch[i];
            if (!TryFindGroup(in snap, id, out WarGroupView g)) continue;
            int targetId = g.FrontId > 0 ? g.FrontId : g.TargetZoneId;
            last = WarState.CommandGroup(id, g.Mission, targetId, stance);
        }
        EchoResult(last, echo);
    }

    private void IssueFrontPostureOrder(int frontId, WarPosture posture, float pingX, float pingZ, string echo)
    {
        var order = new WarOrder
        {
            Side = localSide,
            Verb = WarVerbKind.Posture,
            FrontId = frontId,
            Posture = posture,
        };
        WarOrderResult res = WarState.SubmitOrder(order);
        if (res.Accepted)
        {
            bool exec = posture == WarPosture.Advance || posture == WarPosture.Breakthrough;
            WarState.SetFrontExecute(frontId, exec);
            CommandOverlayState.SetSelectedFrontId(frontId);
            CommandOverlayState.EmitOrderPing(pingX, pingZ, exec ? (byte)2 : (byte)1);
        }
        EchoResult(res, echo);
    }

    private void IssueFrontMainEffortToggle(WarFrontView front)
    {
        WarDirective dir = front.Directive;
        bool nextMain = dir.Priority != WarPriority.Main;
        dir.Priority = nextMain ? WarPriority.Main : WarPriority.Normal;
        var order = new WarOrder
        {
            Side = localSide,
            Verb = WarVerbKind.Directive,
            FrontId = front.Id,
            Posture = front.Posture,
            Directive = dir,
        };
        WarOrderResult res = WarState.SubmitOrder(order);
        if (res.Accepted) CommandOverlayState.SetSelectedFrontId(front.Id);
        EchoResult(res, nextMain ? "MAIN EFFORT SET: FRONT #" + front.Id : "MAIN EFFORT CLEARED");
    }

    private static void DispatchAirContext(WarAirPackageKind kind, int frontId, int zoneId, float pingX, float pingZ, string echo)
    {
        WarOrderResult res = WarState.LaunchAirPackage(kind, frontId, zoneId);
        if (res.Accepted) CommandOverlayState.EmitOrderPing(pingX, pingZ, 2);
        EchoResult(res, echo);
    }

    private void IssueOffensiveOrder(WarFrontView front, WarZoneView targetZone)
    {
        var order = new WarOrder
        {
            Side = localSide,
            Verb = WarVerbKind.Directive,
            FrontId = front.Id,
            Posture = front.Posture == WarPosture.Breakthrough ? WarPosture.Breakthrough : WarPosture.Advance,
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
        WarSnapshotView snap = WarState.ViewerSnapshot;
        IReadOnlyList<int> selected = CommandOverlayState.SelectedGroupIds;
        if (selected.Count > 0)
        {
            WarGroupView[] groups = snap.Groups;
            bool anyDead = false;
            for (int i = 0; i < selected.Count; i++)
            {
                if (!HasLiveFriendlyGroup(groups, localSide, selected[i]))
                {
                    anyDead = true;
                    break;
                }
            }
            if (anyDead)
            {
                groupScratch.Clear();
                for (int i = 0; i < selected.Count; i++)
                {
                    int id = selected[i];
                    if (HasLiveFriendlyGroup(groups, localSide, id))
                        groupScratch.Add(id);
                }
                CommandOverlayState.SetSelectedGroups(groupScratch);
            }
        }

        int selAir = CommandOverlayState.SelectedAirPackageId;
        if (selAir > 0 && !HasLiveFriendlyAirPackage(snap.AirPackages, localSide, selAir))
            CommandOverlayState.SetSelectedAirPackage(0);
    }

    private void CollectTargetGroups(in WarSnapshotView snap, List<int> dest)
    {
        dest.Clear();
        IReadOnlyList<int> selected = CommandOverlayState.SelectedGroupIds;
        for (int i = 0; i < selected.Count; i++)
        {
            int id = selected[i];
            if (HasLiveFriendlyGroup(snap.Groups, localSide, id))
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

    private WarGroupStance StanceOf(in WarSnapshotView snap, int groupId) =>
        TryFindGroup(in snap, groupId, out WarGroupView g) ? g.Stance : WarGroupStance.Balanced;

    private int FindNearestFriendlyFrontId(in WarSnapshotView snap, float wx, float wz, float maxMeters)
    {
        float bestSq = maxMeters * maxMeters;
        int bestId = 0;
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        IReadOnlyList<WarFrontLineView> lines = snap.FrontLines;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != localSide) continue;
            float dSq = float.MaxValue;
            if (TryFrontAnchor(in snap, in f, out float fx, out float fz))
            {
                float dx = fx - wx;
                float dz = fz - wz;
                dSq = dx * dx + dz * dz;
            }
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
            else if (lines != null)
            {
                for (int l = 0; l < lines.Count; l++)
                {
                    WarFrontLineView fl = lines[l];
                    if (fl.ComponentId != f.ComponentId || fl.Points == null || fl.Points.Length < 2) continue;
                    for (int p = 0; p < fl.Points.Length - 1; p++)
                    {
                        float segSq = DistPointToSegmentSq(
                            wx, wz,
                            fl.Points[p].X, fl.Points[p].Z,
                            fl.Points[p + 1].X, fl.Points[p + 1].Z);
                        if (segSq < dSq) dSq = segSq;
                    }
                    break;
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

    private static bool TryFindGroup(in WarSnapshotView snap, int groupId, out WarGroupView group)
    {
        WarGroupView[] list = snap.Groups;
        if (list != null)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Id == groupId)
                {
                    group = list[i];
                    return true;
                }
            }
        }
        group = default;
        return false;
    }

    private static bool TryFindAirPackage(in WarSnapshotView snap, int packageId, out WarAirPackageView package)
    {
        WarAirPackageView[] list = snap.AirPackages;
        if (list != null)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Id == packageId)
                {
                    package = list[i];
                    return true;
                }
            }
        }
        package = default;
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

    private static bool HasLiveFriendlyGroup(WarGroupView[] groups, byte side, int id)
    {
        if (groups == null || id <= 0) return false;
        for (int i = 0; i < groups.Length; i++)
            if (groups[i].Id == id && groups[i].Side == side && groups[i].AliveCount > 0)
                return true;
        return false;
    }

    private static bool HasLiveFriendlyAirPackage(WarAirPackageView[] packages, byte side, int id)
    {
        if (packages == null || id <= 0) return false;
        for (int i = 0; i < packages.Length; i++)
            if (packages[i].Id == id && packages[i].Side == side && packages[i].AliveCount > 0)
                return true;
        return false;
    }

    private static string AirPhaseLabel(WarAirPhase phase) => phase switch
    {
        WarAirPhase.Launching => "LAUNCHING",
        WarAirPhase.Ingress => "INGRESS",
        WarAirPhase.OnStation => "ON STATION",
        WarAirPhase.Engaging => "ENGAGING",
        WarAirPhase.Rejoining => "REJOINING",
        WarAirPhase.Rtb => "RTB",
        _ => "ACTIVE",
    };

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
