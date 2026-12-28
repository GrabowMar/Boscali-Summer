using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

internal enum StrMapHitKind : byte
{
    None = 0,
    Group = 1,
    AirPackage = 2,
    General = 3,
    Zone = 4,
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
    private const float ContextZonePickPaddingMeters = 2200f;
    private const float DoublePressSeconds = 0.4f;

    private static readonly List<int> groupScratch = new List<int>(16);
    private static readonly List<int> pickScratch = new List<int>(16);

    internal static StrCommanderController Active { get; private set; }

    private bool registered;
    private bool pauseHeld;
    private bool commanderUiActive;
    private bool localSeated;
    private bool localCanCommand;
    private byte localSide;

    private readonly int[][] savedGroups = new int[9][];
    private int recalledKey = -1;
    private float recalledAt;
    private (int Town, int Topology) hintFor, previewFor;
    private string hint;

    internal static bool LocalSeated => Active != null && Active.localSeated;
    internal static bool LocalCanCommand => Active != null && Active.localCanCommand;
    internal static byte LocalSide => Active != null ? Active.localSide : (byte)0;
    internal static bool CommanderUiActive => Active != null && Active.commanderUiActive;

    internal static bool HoldsPause =>
        !Application.isBatchMode &&
        Active != null &&
        Active.commanderUiActive &&
        !UnitControlState.IsFireControlMapActive &&
        !MapPicker.IsBusy &&
        (CommandOverlayState.ActiveStrTool != StrMapTool.None ||
         CommandOverlayState.SelectedGroupIds.Count > 0);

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

    internal static bool BlocksUnitClick()
    {
        if (!DynamicMap.mapMaximized || Active == null || !Active.commanderUiActive)
            return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        return CommandOverlayState.ActiveStrTool != StrMapTool.None || StrMapHitLayer.ConsumedClickThisFrame;
    }

    internal static bool ShouldBlockAirbaseClick() => BlocksUnitClick();

    internal static bool ShouldBlockJumpCamera()
    {
        if (!DynamicMap.mapMaximized || Active == null || !Active.commanderUiActive)
            return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        return CommandOverlayState.ActiveStrTool != StrMapTool.None ||
               StrMapHitLayer.OverCounter ||
               StrMapHitLayer.ConsumedClickThisFrame;
    }

    internal static bool TakesRightClick(DynamicMap map)
    {
        if (!DynamicMap.mapMaximized || map == null || Active == null || !Active.commanderUiActive)
            return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy)
            return false;
        if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
            return true;

        // Macro-only RMB: claim it over a town the selected groups can be sent to.
        // Open ground opens the clean MapContextCard instead of micro-moving units.
        return CanOrderGroups && StrMapHitLayer.TryPickOrderTown(Input.mousePosition, out int townId) &&
               Active.OrderHint(townId) != null;
    }

    internal static bool CanOrderGroups =>
        CommanderUiActive && LocalCanCommand &&
        CommandOverlayState.ActiveStrTool == StrMapTool.None &&
        CommandOverlayState.SelectedGroupIds.Count > 0 &&
        !UnitControlState.IsFireControlMapActive && !MapPicker.IsBusy &&
        !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
        !WingRosterState.MapMenu.TakesRightClick;

    /// <summary>What a right click on this town tells the selected groups to do; null when it opens the card.</summary>
    internal string OrderHint(int townId)
    {
        var target = (townId, WarState.TopologyRevision);
        if (hintFor == target) return hint;
        hintFor = target;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        CollectTargetGroups(in snap, groupScratch);
        hint = CanSend(in snap, townId, groupScratch.ToArray(), out WarZoneView town)
            ? (town.Owner == localSide ? "RMB: HOLD " : town.Owner == 0 ? "RMB: TAKE " : "RMB: ATTACK ") + town.Name.ToUpperInvariant()
            : null;
        return hint;
    }

    internal static void HandleRightClick(Vector2 screen)
    {
        if (Active != null) Active.ExecuteRightClick(screen);
    }

    internal static void HandleMapClick(StrMapHitKind hitKind, int hitId, bool shiftHeld, bool doubleClick)
    {
        if (Active != null) Active.ExecuteMapClick(hitKind, hitId, shiftHeld, doubleClick);
    }

    // Where a plain drag draws the box it starts a new selection; where the box needs Shift it adds to the old one.
    internal static bool BoxAdds => CommandSettings.Current?.MapLeftDragBox?.Value != true;

    /// <summary>Takes the own groups inside a box or circle; false when there are none and the vehicles are meant.</summary>
    internal static bool SelectGroups(MapBoxMode mode, Rect region, SelectionGesture? area)
    {
        if (!PickGroups(mode, region, area)) return false;
        Active.TakeGroups(add: area.HasValue || BoxAdds, drop: mode == MapBoxMode.Drop);
        return true;
    }

    internal static int GroupsInBox(MapBoxMode mode, Rect region) => PickGroups(mode, region, null) ? pickScratch.Count : 0;

    private static bool PickGroups(MapBoxMode mode, Rect region, SelectionGesture? area)
    {
        if (!CommanderUiActive) return false;
        StrMapHitLayer.CollectGroups(pickScratch, area.HasValue ? null : region, area);
        if (mode == MapBoxMode.Drop) pickScratch.RemoveAll(id => !CommandOverlayState.IsGroupSelected(id));
        return pickScratch.Count > 0;
    }

    internal static void ClearSelection()
    {
        if (CommandOverlayState.SelectedGroupIds.Count == 0 && CommandOverlayState.SelectedAirPackageId == 0) return;
        CommandOverlayState.ClearSelectedGroups();
        CommandOverlayState.SetSelectedAirPackage(0);
        MfdMapInteractions.Echo(MfdStrings.Map.SelectionCleared);
    }

    internal static void ToggleTool(StrMapTool tool)
    {
        if (Active == null) return;
        if (tool == StrMapTool.None || CommandOverlayState.ActiveStrTool == tool)
        {
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }
        if (!Active.localCanCommand)
        {
            MfdMapInteractions.Echo("TAKE COMMAND FIRST");
            return;
        }
        CommandOverlayState.SetCommanderMode(true);
        CommandOverlayState.SetActiveStrTool(tool);
    }

    internal static void ExitCommanderMode()
    {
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
        ReleasePause();
        UnregisterHooks();
        StrMapToolbar.Hide();
        StrMapHitLayer.Hide();
        SyncAttackPreview();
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
        ReleasePause();
        commanderUiActive = false;
        localSeated = false;
        localCanCommand = false;
        localSide = 0;
        Array.Clear(savedGroups, 0, savedGroups.Length);
        recalledKey = -1;
        hintFor = previewFor = default;
        StrMapToolbar.Reset();
        StrMapHitLayer.Reset();
    }

    private void RegisterHooks()
    {
        if (registered) return;
        registered = true;
        CommandOverlayState.RegisterContextContributor(ContextKey, ContributeContextActions);
    }

    private void UnregisterHooks()
    {
        if (!registered) return;
        registered = false;
        CommandOverlayState.UnregisterContextContributor(ContextKey);
    }

    private void LateUpdate()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null)
        {
            commanderUiActive = false;
            SyncPause(false);
            StrMapHitLayer.Hide();
            StrMapToolbar.Hide();
            SyncAttackPreview();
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
        }

        if (commanderUiActive)
        {
            PruneStaleSelection();
            if (!higherPriorityModal) HandleEscapeAndKeys();
        }

        SyncPause(HoldsPause);
        StrMapHitLayer.Sync(map, commanderUiActive);
        SyncAttackPreview();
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
            if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
            {
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
                MfdMapInteractions.Echo("STR TOOL CLEARED");
                return;
            }
            if (CommandOverlayState.SelectedGroupIds.Count > 0 && !MapContextCard.Visible && !MapPicker.IsBusy)
                ClearSelection();
        }
        if (Input.anyKeyDown) HandleNumberKeys();
    }

    // Number row only: the game reads the keypad for its cameras.
    private void HandleNumberKeys()
    {
        for (int key = 0; key < savedGroups.Length; key++)
        {
            if (!Input.GetKeyDown(KeyCode.Alpha1 + key)) continue;
            WarSnapshotView snap = WarState.ViewerSnapshot;
            if (MfdMapInteractions.ControlHeld())
            {
                CollectTargetGroups(in snap, groupScratch);
                savedGroups[key] = groupScratch.ToArray();
                MfdMapInteractions.Echo("KEY " + (key + 1) + ": " + (groupScratch.Count == 0 ? "EMPTY" : Who(in snap, savedGroups[key]).ToUpperInvariant()));
                return;
            }

            pickScratch.Clear();
            foreach (int id in savedGroups[key] ?? Array.Empty<int>())
                if (HasLiveFriendlyGroup(snap.Groups, localSide, id)) pickScratch.Add(id);
            if (pickScratch.Count == 0) return;
            TakeGroups(add: MfdMapInteractions.ShiftHeld(), drop: false);

            float now = Time.unscaledTime;
            if (recalledKey == key && now - recalledAt < DoublePressSeconds) CentreOnPicked(in snap);
            recalledKey = key;
            recalledAt = now;
            return;
        }
    }

    private static void CentreOnPicked(in WarSnapshotView snap)
    {
        float x = 0f, z = 0f;
        for (int i = 0; i < pickScratch.Count; i++)
        {
            if (!TryFindGroup(in snap, pickScratch[i], out WarGroupView g)) continue;
            x += g.X;
            z += g.Z;
        }
        MapFocus.To(x / pickScratch.Count, z / pickScratch.Count, zoomIn: false);
    }

    // Takes the picked groups; the ones already held stay in front.
    private void TakeGroups(bool add, bool drop)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        groupScratch.Clear();
        if (add || drop) CollectTargetGroups(in snap, groupScratch);
        if (drop) groupScratch.RemoveAll(pickScratch.Contains);
        else groupScratch.AddRange(pickScratch);

        CommandOverlayState.SetSelectedAirPackage(0);
        CommandOverlayState.SetSelectedGroups(groupScratch);
        IReadOnlyList<int> held = CommandOverlayState.SelectedGroupIds;
        MfdMapInteractions.Echo(held.Count > 1 ? held.Count + " BATTLE GROUPS SELECTED"
            : held.Count == 1 && TryFindGroup(in snap, held[0], out WarGroupView only) ? only.Name.ToUpperInvariant()
            : MfdStrings.Map.SelectionCleared);
    }

    // With ATTACK armed the town under the pointer shows what the attack would be: its road, the odds and the time.
    private void SyncAttackPreview()
    {
        int townId = CommandOverlayState.ActiveStrTool == StrMapTool.Attack && StrMapHitLayer.HoveredKind == StrMapHitKind.Zone
            ? StrMapHitLayer.HoveredId : 0;
        var wanted = (townId, townId == 0 ? 0 : WarState.TopologyRevision);
        if (previewFor == wanted) return;
        previewFor = wanted;
        if (townId == 0)
        {
            WarState.ClearActivePreview();
            return;
        }
        WarSnapshotView snap = WarState.ViewerSnapshot;
        WarState.SetActivePreview(WarState.PreviewOrder(StrOrders.For(in snap, localSide, townId, WarIntent.Secure, SelectedGroups(in snap))));
    }

    private void ExecuteMapClick(StrMapHitKind hitKind, int hitId, bool shiftHeld, bool doubleClick)
    {
        if (!commanderUiActive || UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return;

        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        if (armed == StrMapTool.None)
        {
            switch (hitKind)
            {
                case StrMapHitKind.Group:
                    // The picked town stays, whatever unit is clicked: SEND TO TOWN and the air tasks go there.
                    if (!TryFindGroup(in snap, hitId, out WarGroupView group) || group.Side != localSide) break;
                    if (doubleClick) StrMapHitLayer.CollectGroups(pickScratch, kind: group.Template);
                    else StrMapHitLayer.CollectGroups(pickScratch, stack: hitId);
                    TakeGroups(add: shiftHeld, drop: shiftHeld && !doubleClick && pickScratch.TrueForAll(CommandOverlayState.IsGroupSelected));
                    break;

                case StrMapHitKind.AirPackage:
                    CommandOverlayState.SetSelectedAirPackage(hitId);
                    if (TryFindAirPackage(in snap, hitId, out WarAirPackageView pkg))
                        MfdMapInteractions.Echo(pkg.Callsign.ToUpperInvariant() + " · " + AirPhaseLabel(pkg.Phase));
                    break;

                case StrMapHitKind.Zone:
                    PickTown(hitId);
                    CommandOverlayState.PickStrZone(hitId);
                    MfdMapInteractions.Echo(StrGeneralSeatModel.ZoneName(in snap, hitId).ToUpperInvariant());
                    break;

                case StrMapHitKind.General:
                    CommandOverlayState.SetPendingGeneralId(hitId);
                    if (TryFindGeneral(in snap, hitId, out WarGeneralView general)) MfdMapInteractions.Echo(general.Name.ToUpperInvariant());
                    break;
            }
            return;
        }

        if (!localCanCommand)
        {
            MfdMapInteractions.Echo("TAKE COMMAND FIRST");
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            return;
        }

        // The hit layer only offers towns the tool can use.
        if (hitKind != StrMapHitKind.Zone || !WarMapRoute.TryZone(in snap, hitId, out WarZoneView town))
            MfdMapInteractions.Echo(armed == StrMapTool.Attack ? "CLICK A HOSTILE TOWN"
                : armed is StrMapTool.Defend or StrMapTool.DeployGroup ? "CLICK A FRIENDLY TOWN" : "CLICK A TOWN");
        else if (UseTool(armed, in snap, in town))
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
    }

    /// <summary>True when the tool has done its work and goes away.</summary>
    private bool UseTool(StrMapTool tool, in WarSnapshotView snap, in WarZoneView town)
    {
        string name = town.Name.ToUpperInvariant();
        int[] groups = SelectedGroups(in snap);
        switch (tool)
        {
            case StrMapTool.Attack:
                return Report(WarState.SubmitOrder(StrOrders.For(in snap, localSide, town.Id, WarIntent.Secure, groups)), in town, "ATTACKING " + name, attack: true);
            case StrMapTool.Defend:
                return Report(groups != null
                    ? WarState.CommandGroups(groups, WarGroupMission.Garrison, town.Id)
                    : WarState.SubmitOrder(StrOrders.For(in snap, localSide, town.Id, WarIntent.Hold)), in town, "HOLDING " + name);
            case StrMapTool.AirPackage:
                return Report(WarState.LaunchAirPackage(CommandOverlayState.PendingAirPackageKind, town.Id), in town, "AIR PACKAGE DISPATCHED", attack: true);
            case StrMapTool.DeployGroup:
                return Report(WarState.DeployGroup(CommandOverlayState.PendingGroupTemplate, town.Id, town.Id, CommandOverlayState.PendingGroupEmergencyBuy),
                    in town, "BATTLE GROUP DEPLOYED AT " + name);
            case StrMapTool.AssignGeneral:
                int generalId = ResolveGeneralForAssignment(in snap);
                if (generalId == 0) MfdMapInteractions.Echo("NO AVAILABLE OFFICER");
                else if (!Report(PostOfficer(in snap, generalId, in town), in town, "OFFICER DISPATCHED")) return false;
                CommandOverlayState.SetPendingGeneralId(0);
                return true;
            default:
                return true;
        }
    }

    // An officer commands at a town of the objective list, else runs its factory or governs it.
    private WarOrderResult PostOfficer(in WarSnapshotView snap, int generalId, in WarZoneView town) => WarState.AssignGeneral(generalId,
        snap.TryGetObjective(localSide, town.Id, out _) ? WarGeneralAttachmentKind.Objective
        : town.Kind == WarZoneKind.Factory ? WarGeneralAttachmentKind.Factory : WarGeneralAttachmentKind.City, town.Id);

    private void ExecuteRightClick(Vector2 screen)
    {
        if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
        {
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            MfdMapInteractions.Echo("STR TOOL CANCELLED");
            return;
        }

        if (!localCanCommand || !StrMapHitLayer.TryPickOrderTown(screen, out int townId)) return;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        int[] groups = SelectedGroups(in snap);
        if (groups != null && CanSend(in snap, townId, groups, out WarZoneView town)) Send(groups, town);
    }

    // Groups hold a town of ours and attack any other that an attack can reach by road.
    private bool CanSend(in WarSnapshotView snap, int townId, int[] groupIds, out WarZoneView town) =>
        WarMapRoute.TryZone(in snap, townId, out town) &&
        (town.Owner == localSide || WarState.PreviewOrder(StrOrders.For(in snap, localSide, town.Id, WarIntent.Secure, groupIds)).Valid);

    private void Send(int[] groupIds, WarZoneView town)
    {
        bool attack = town.Owner != localSide;
        Report(StrOrders.Send(WarState.ViewerSnapshot, localSide, groupIds, in town), in town,
            (attack ? "ATTACKING " : "HOLDING ") + town.Name.ToUpperInvariant(), attack);
    }

    // An order at a town pings it and picks it in the panel.
    private bool Report(WarOrderResult res, in WarZoneView town, string fallback, bool attack = false)
    {
        if (res.Accepted)
        {
            CommandOverlayState.EmitOrderPing(town.X, town.Z, attack ? (byte)2 : (byte)1);
            PickTown(town.Id);
        }
        EchoResult(res, fallback);
        return res.Accepted;
    }

    // The panel lists objectives only, so any other town leaves the pick as it is.
    private void PickTown(int zoneId)
    {
        if (WarState.ViewerSnapshot.TryGetObjective(localSide, zoneId, out _)) CommandOverlayState.SetSelectedZone(zoneId);
    }

    private void ContributeContextActions(float worldX, float worldZ, int groupId, List<MapContextActionSpec> output)
    {
        if (output == null || !WarState.Available || localSide == 0) return;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        if (!localCanCommand)
        {
            WarSeatView seat = WarState.GetSeat(localSide);
            if (!seat.HasPlayerSeat && seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat))
            {
                output.Add(new MapContextActionSpec(
                    "Take command",
                    "STR",
                    () => EchoResult(WarState.TakeSeat(), "YOU ARE IN COMMAND"),
                    enabled: true,
                    accent: true));
            }
            return;
        }

        // Orders about a place go to the selected groups, orders about a group to the counter under the card.
        CollectTargetGroups(in snap, groupScratch);
        int[] sent = groupScratch.ToArray(), told = sent;
        if (groupId > 0 && !CommandOverlayState.IsGroupSelected(groupId))
        {
            StrMapHitLayer.CollectGroups(pickScratch, stack: groupId);
            told = pickScratch.ToArray();
            if (sent.Length == 0) sent = told;
        }

        int townId = FindNearestZoneWithinRadius(in snap, worldX, worldZ, ContextZonePickPaddingMeters);
        if (WarMapRoute.TryZone(in snap, townId, out WarZoneView town)) AddTownActions(in snap, town, sent, output);

        // Battle Group macro actions (applied to ALL multi-selected groups).
        if (told.Length > 0 && TryFindGroup(in snap, told[0], out WarGroupView first))
        {
            string who = Who(in snap, told).ToUpperInvariant();
            bool sameStance = true, sameMission = true;
            for (int i = 1; i < told.Length; i++)
            {
                if (!TryFindGroup(in snap, told[i], out WarGroupView other)) continue;
                sameStance &= other.Stance == first.Stance;
                sameMission &= other.Mission == first.Mission;
            }
            bool heldFire = sameStance && first.Stance == WarGroupStance.HoldFire;
            AddStance(WarGroupStance.Aggressive, "Aggressive");
            AddStance(WarGroupStance.Defensive, "Defensive");
            AddStance(WarGroupStance.Balanced, heldFire ? "Weapons Free" : "Balanced");
            AddStance(WarGroupStance.HoldFire, "Hold Fire");
            if (!sameMission || first.Mission != WarGroupMission.Reserve)
                output.Add(new MapContextActionSpec(
                    "To Reserve",
                    string.Empty,
                    () => EchoResult(WarState.CommandGroups(told, WarGroupMission.Reserve), "GROUPS MOVED TO RESERVE"),
                    section: who));

            void AddStance(WarGroupStance stance, string label)
            {
                if (sameStance && first.Stance == stance) return;
                output.Add(new MapContextActionSpec(
                    label,
                    string.Empty,
                    () => EchoResult(WarState.CommandGroups(told, null, 0, stance), who + ": " + label),
                    section: who));
            }
        }
    }

    // The same orders the panel gives, for any town under the card.
    private void AddTownActions(in WarSnapshotView snap, WarZoneView town, int[] sent, List<MapContextActionSpec> output)
    {
        string name = town.Name.ToUpperInvariant(), orders = "ORDERS · " + name, air = "AIR · " + name;
        bool ours = town.Owner == localSide, listed = snap.TryGetObjective(localSide, town.Id, out WarObjectiveView now);
        WarIntent intent = now.Directive.Intent;

        if (!ours && sent.Length > 0 && CanSend(in snap, town.Id, sent, out _))
            Add(orders, "Attack · " + Who(in snap, sent), () => Send(sent, town));
        else if (!ours && intent != WarIntent.Secure && WarState.PreviewOrder(StrOrders.For(in snap, localSide, town.Id, WarIntent.Secure)).Valid)
            AddIntent("Attack", WarIntent.Secure);
        if (ours && intent != WarIntent.Hold) AddIntent("Defend", WarIntent.Hold);
        if (ours && listed && intent != WarIntent.Withdraw) AddIntent("Withdraw", WarIntent.Withdraw);
        if (!ours && listed && intent != WarIntent.Hold) AddIntent("Leave Alone", WarIntent.Hold);
        if (intent != WarIntent.Auto) AddIntent("Let Staff Decide", WarIntent.Auto);
        if (listed)
        {
            bool main = now.Directive.Priority == WarPriority.Main;
            Add(orders, main ? "Clear Main Effort" : "Set Main Effort", () => Report(WarState.SubmitOrder(
                StrOrders.Priority(WarState.ViewerSnapshot, localSide, town.Id, main ? WarPriority.Normal : WarPriority.Main)), in town, "MAIN EFFORT: " + name));
        }

        if (ours)
        {
            Add(orders, "Fortify", () => Report(WarState.FortifyZone(town.Id), in town, "FORTIFYING " + name));
            if (sent.Length > 0)
                Add(orders, "Garrison · " + Who(in snap, sent), () => Report(WarState.CommandGroups(sent, WarGroupMission.Garrison, town.Id), in town, "GARRISON ORDERED: " + name));
            int generalId = ResolveGeneralForAssignment(in snap);
            if (generalId > 0)
                Add(orders, "Assign Officer", () => Report(PostOfficer(WarState.ViewerSnapshot, generalId, in town), in town, "OFFICER ASSIGNED"));
            // The deploy page is about the picked town, and only a town on the list can be picked.
            if (listed)
                Add(orders, "Deploy Group", () =>
                {
                    PickTown(town.Id);
                    MfdColumnFold.OpenStrTab(2);
                });
        }
        else
        {
            IReadOnlyList<WarOpsActionChoice> ops = WarState.GetOpsActionsAt(localSide, town.Id, 0, 0, town.X, town.Z);
            for (int i = 0; i < ops.Count; i++)
            {
                WarOpsActionChoice call = ops[i];
                if (!call.Available) continue;
                output.Add(new MapContextActionSpec(
                    "Call " + call.Label,
                    Mathf.CeilToInt(call.Cost) + " OP",
                    () =>
                    {
                        WarOpsResult res = WarState.CallOpsAction(localSide, call.ActionId, town.Id, 0, 0, town.X, town.Z);
                        if (res.Accepted) CommandOverlayState.EmitOrderPing(town.X, town.Z, 2);
                        MfdMapInteractions.Echo(res.CausalSentence.ToUpperInvariant());
                    }));
            }
            AddAir("Air Strike", WarAirPackageKind.CasStrike);
            AddAir("SEAD", WarAirPackageKind.Sead);
            AddAir("Air Assault", WarAirPackageKind.HeloAirAssault);
        }
        AddAir("CAP", WarAirPackageKind.CapSweep);

        void Add(string section, string label, Action act) =>
            output.Add(new MapContextActionSpec(label, string.Empty, act, section: section));

        void AddIntent(string label, WarIntent to) => Add(orders, label, () => Report(WarState.SubmitOrder(
            StrOrders.For(WarState.ViewerSnapshot, localSide, town.Id, to)), in town, label.ToUpperInvariant() + ": " + name, attack: to == WarIntent.Secure));

        void AddAir(string label, WarAirPackageKind kind) => Add(air, label, () => Report(
            WarState.LaunchAirPackage(kind, town.Id), in town, label.ToUpperInvariant() + " DISPATCHED", attack: true));
    }

    private static string Who(in WarSnapshotView snap, int[] groupIds) =>
        groupIds.Length == 1 && TryFindGroup(in snap, groupIds[0], out WarGroupView only) ? only.Name : groupIds.Length + " groups";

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

    /// <summary>The selected groups, or null when there are none.</summary>
    private int[] SelectedGroups(in WarSnapshotView snap)
    {
        CollectTargetGroups(in snap, groupScratch);
        return groupScratch.Count > 0 ? groupScratch.ToArray() : null;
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

    private static void EchoResult(WarOrderResult res, string fallback)
    {
        string msg = !string.IsNullOrEmpty(res.CausalSentence) ? res.CausalSentence : fallback;
        if (!string.IsNullOrEmpty(msg)) MfdMapInteractions.Echo(msg.ToUpperInvariant());
    }
}
