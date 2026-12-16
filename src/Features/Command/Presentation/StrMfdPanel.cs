using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// STR MFD (4-Tab HoI4 Theater Drawer):
//   0: ARMY       — Theater strip, Frontlines + direct map tools + EXECUTE, persistent Brigades & Standing Missions
//   1: PRODUCTION — Unified Factory Pool, Strategic Resources, 6-category allocator, Live Stockpile Ledger, Brigade Deployment
//   2: COMMAND    — Theater Doctrine selector & Fixed Officer Chain of Command (HQ / Front / Factory / City / Map Pick)
//   3: INTEL      — 100% pure read-only scrollable dashboard (Balance, Fronts/Trenches/Sieges, FOW Recon, Modifiers/Assets/Events)
internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabArmy = 0;
    private const int TabProduction = 1;
    private const int TabCommand = 2;
    private const int TabIntel = 3;
    private const int TabCount = 4;
    private const float CausalDisplaySeconds = 9f;

    private readonly CommandSettings settings;
    private readonly StrGeneralSeatScratch scratch = new StrGeneralSeatScratch();
    private readonly List<AvPart>[] liveParts =
    {
        new List<AvPart>(16),
        new List<AvPart>(16),
        new List<AvPart>(16),
        new List<AvPart>(24),
    };
    private readonly AvNote[] offlineNotes = new AvNote[TabCount];

    private RectTransform registeredRoot;
    private StrSeatHeaderBand seatBand;
    private AvControl seatButton;
    private AvControl foldButton;
    private StrHostSeatBand hostBand;

    private int selectedFrontId;
    private int selectedBrigadeId;
    private bool liveShown = true;
    private bool lastOrderAccepted = true;
    private bool overlayDirty;
    private int lastWarRev = -1;
    private int lastPage = -1;
    private byte lastSide;
    private string lastCausal = string.Empty;
    private float nextPeriodicRefresh;
    private float nextAppointCheck;
    private byte appointCheckSide;
    private bool appointExpanded;
    private bool lastHostBandShown;
    private float lastHostBandHeight;

    internal StrMfdPanel(CommandSettings config, IStrHub strHub)
        : base(MfdSlots.Str, MfdStrings.Theater.Title, "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Swords, "ARMY"),
            (AvIcon.BuildingFactory, "PRODUCTION"),
            (AvIcon.Star, "COMMAND"),
            (AvIcon.Radar2, "INTEL"))
    {
        Rail = new MfdRailInfo(MfdStrings.Theater.TitleUpper, AvIcon.Territory, MfdRailGroup.War, 0);
        settings = config;
        _ = strHub;
    }

    public override bool Enabled =>
        settings.Enabled.Value &&
        MissionProfile.AllowsModule("command") &&
        MissionProfile.AllowsModule("strategic-command");

    protected override float RefreshInterval => 0f;

    protected override void Clear()
    {
        CommandOverlayState.StrFrontPicked -= PickFrontPin;
        CommandOverlayState.CommanderModeChanged -= OnOverlayStateChanged;
        CommandOverlayState.StrSelectionChanged -= OnOverlayStateChanged;
        CommandOverlayState.SetCommanderMode(false);
        CommandOverlayState.StrPlanning = false;
        CommandOverlayState.ProductionVisible = false;
        if (CommandOverlayState.ResourceFilter.HasValue)
            CommandOverlayState.ShowResources(true);

        if (registeredRoot != null)
        {
            MapControlRects.Unregister(registeredRoot);
            registeredRoot = null;
        }
        if (Console != null)
            Console.PageChanged -= OnPageChanged;

        WarState.ClearActivePreview();

        for (int i = 0; i < TabCount; i++)
        {
            liveParts[i].Clear();
            offlineNotes[i] = null;
        }
        seatBand = null;
        seatButton = null;
        foldButton = null;
        hostBand = null;

        ClearArmyParts();
        ClearProductionParts();
        ClearCommandParts();
        ClearIntelParts();

        selectedFrontId = 0;
        selectedBrigadeId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        CommandOverlayState.ClearSelectedBrigades();
        liveShown = true;
        overlayDirty = false;
        lastWarRev = lastPage = -1;
        lastSide = 0;
        lastCausal = string.Empty;
        nextPeriodicRefresh = 0f;
        nextAppointCheck = 0f;
        appointCheckSide = 0;
        appointExpanded = false;
        lastHostBandShown = false;
        lastHostBandHeight = 0f;
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        base.Build(host, height);
        return Console.Root;
    }

    protected override void OnInstalled()
    {
        if (Console != null && Console.Root != null && registeredRoot != Console.Root)
        {
            if (registeredRoot != null) MapControlRects.Unregister(registeredRoot);
            registeredRoot = Console.Root;
            MapControlRects.Register(registeredRoot);
        }
        Refresh();
    }

    protected override void Compose(AvConsole console)
    {
        Clear();
        registeredRoot = console.Root;
        MapControlRects.Register(registeredRoot);
        console.PageChanged += OnPageChanged;
        CommandOverlayState.StrFrontPicked += PickFrontPin;
        CommandOverlayState.CommanderModeChanged += OnOverlayStateChanged;
        CommandOverlayState.StrSelectionChanged += OnOverlayStateChanged;

        console.SetEyebrow(MfdStrings.Theater.War);
        console.SetTabTip(TabArmy, "Manage frontlines, direct map drawing tools, execution plans, and standing brigade missions.");
        console.SetTabTip(TabProduction, "Allocate factory points, inspect strategic resources and stockpiles, and deploy brigades.");
        console.SetTabTip(TabCommand, "Enact theater doctrine and assign faction generals to Theater HQ, fronts, factories, or cities.");
        console.SetTabTip(TabIntel, "Read-only theater intelligence dashboard: force balance, trenches, urban sieges, and FOW recon.");

        seatButton = AvControl.Make(console.Root, new AvControl.Spec(MfdStrings.Theater.TakeSeat, OnSeatToggleClicked, AvButtonStyle.Quiet));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;

        foldButton = AvControl.Make(console.Root, new AvControl.Spec(string.Empty, OnFoldDrawerClicked, AvButtonStyle.Quiet, AvIcon.Minimize));
        foldButton.Bracket = 0f;
        AvTip.Set(foldButton.Rect, "Fold STR drawer to view the full map — Commander Mode and map toolbar stay active.");

        seatBand = new StrSeatHeaderBand(console.Root, seatButton, foldButton);
        console.HeaderRight(seatBand, 244f);

        hostBand = new StrHostSeatBand(
            console.Root,
            OnHostLockToggled,
            OnHostKickToAiClicked,
            OnHostAppointToggled,
            ExecuteAppoint);
        hostBand.SetShown(false);
        console.HeaderBand(hostBand);

        for (int i = 0; i < TabCount; i++)
        {
            AvFlow page = console.Page(i);
            offlineNotes[i] = page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true)
            {
                CollapseEmpty = true,
                MinHeight = 20f,
            });
        }

        ComposeArmyTab(console);
        ComposeProductionTab(console);
        ComposeCommandTab(console);
        ComposeIntelTab(console);
    }

    private T Live<T>(int tab, T part) where T : AvPart
    {
        liveParts[tab].Add(part);
        return part;
    }

    private void ShowLive(bool live, string offlineText)
    {
        for (int t = 0; t < TabCount; t++)
        {
            if (offlineNotes[t] != null)
                offlineNotes[t].Set(live ? string.Empty : offlineText, AvState.Inert);
            if (live == liveShown) continue;
            List<AvPart> parts = liveParts[t];
            for (int i = 0; i < parts.Count; i++) parts[i].SetShown(live);
        }
        liveShown = live;
    }

    protected override void Tick()
    {
        bool visible = Visible;
        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int currentPage = Console != null ? Console.CurrentPage : TabArmy;

        if (!visible)
        {
            CommandOverlayState.ProductionVisible = false;
            bool foldedCommanderAlive = MfdColumnFold.KeepsCommander && warUp && side != 0;
            if (!foldedCommanderAlive)
            {
                if (CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(false);
                CommandOverlayState.StrPlanning = false;
                if (CommandOverlayState.ResourceFilter.HasValue)
                    CommandOverlayState.ShowResources(true);
            }
            else
            {
                if (!CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(true);
                CommandOverlayState.StrPlanning = true;
            }
            return;
        }

        if (warUp && side != 0)
        {
            if (!CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(true);
            CommandOverlayState.StrPlanning = true;
        }
        else
        {
            if (CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(false);
            CommandOverlayState.StrPlanning = false;
        }
        CommandOverlayState.ProductionVisible = warUp && side != 0 && currentPage == TabProduction;

        int warRev = warUp ? WarState.Revision : -1;
        float now = Time.unscaledTime;

        bool dirty = overlayDirty ||
                     warRev != lastWarRev ||
                     currentPage != lastPage ||
                     side != lastSide ||
                     !string.Equals(WarState.LastCausalSentence, lastCausal, StringComparison.Ordinal) ||
                     now >= nextPeriodicRefresh;
        if (!dirty) return;

        overlayDirty = false;
        nextPeriodicRefresh = now + 0.35f;
        Refresh();
    }

    public override void Refresh()
    {
        if (Console == null || seatBand == null) return;

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int currentPage = Console.CurrentPage;

        if (lastSide != side)
        {
            selectedFrontId = 0;
            selectedBrigadeId = 0;
            selectedGeneralId = 0;
            deploySpawnZoneId = 0;
            deployTargetFrontId = -1;
            appointExpanded = false;
        }
        if (lastPage == TabProduction && currentPage != TabProduction && CommandOverlayState.ResourceFilter.HasValue)
            CommandOverlayState.ShowResources(true);
        if (currentPage == TabIntel)
            appointExpanded = false;

        lastSide = side;
        lastWarRev = warUp ? WarState.Revision : -1;
        lastPage = currentPage;
        lastCausal = WarState.LastCausalSentence;

        if (!warUp || side == 0)
        {
            RenderInactive(warUp);
            return;
        }

        ShowLive(true, null);

        WarSnapshotView snap = WarState.Snapshot;
        WarSeatView seat = WarState.GetSeat(side);
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;

        BindSeatBand(seat, seated);
        BindHostBand(seat);

        StrGeneralSeatModel.CollectSideFronts(in snap, side, scratch.Fronts);
        StrGeneralSeatModel.CollectSideRegiments(in snap, side, scratch.Regiments);
        StrGeneralSeatModel.CollectSideBrigades(in snap, side, scratch.Brigades);
        StrGeneralSeatModel.CollectSideGenerals(WarState.ReadGenerals(side), in snap, side, scratch.Generals);

        // Sync map selections into drawer state cleanly.
        int mapFrontId = CommandOverlayState.SelectedFrontId;
        if (mapFrontId > 0 && FindFront(mapFrontId).Id != 0)
            selectedFrontId = mapFrontId;
        if (FindFront(selectedFrontId).Id == 0)
            selectedFrontId = StrGeneralSeatModel.PickDefaultFrontId(in snap, side, selectedFrontId);
        CommandOverlayState.SetSelectedFrontId(selectedFrontId);

        int mapBrigadeId = CommandOverlayState.PrimarySelectedBrigadeId;
        if (mapBrigadeId > 0 && FindBrigade(mapBrigadeId).Id != 0)
            selectedBrigadeId = mapBrigadeId;
        else if (selectedBrigadeId != 0 && FindBrigade(selectedBrigadeId).Id == 0)
            selectedBrigadeId = 0;

        if (!seated && CommandOverlayState.ActiveStrTool != StrMapTool.None)
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);

        switch (currentPage)
        {
            case TabArmy:
                RenderArmyPage(in snap, seat, side, seated);
                break;
            case TabProduction:
                RenderProductionPage(in snap, seat, side, seated);
                break;
            case TabCommand:
                RenderCommandPage(in snap, seat, side, seated);
                break;
            case TabIntel:
                RenderIntelPage(in snap, side);
                break;
        }
        // The pages' own footers point at the seat, which a read-only war never offers.
        if (currentPage != TabIntel && !MissionProfile.AllowsModule("living-war"))
            Console.Footer.Set(MfdStrings.Theater.ReadOnlyLivingWarOff, AvState.Inert);
    }

    private void RenderInactive(bool warUp)
    {
        selectedFrontId = 0;
        selectedBrigadeId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        CommandOverlayState.ClearSelectedBrigades();
        CommandOverlayState.ProductionVisible = false;
        if (CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(false);
        CommandOverlayState.StrPlanning = false;

        seatBand.Set(warUp ? MfdStrings.Theater.NoFaction : MfdStrings.Theater.TheaterOffline, AvState.Inert);
        seatButton.Label = MfdStrings.Theater.TakeSeat;
        seatButton.Interactable = false;
        seatButton.SetStyle(AvButtonStyle.Quiet);
        AvTip.Set(seatButton.Rect, warUp ? MfdStrings.Theater.JoinAFactionToCommand : MfdStrings.Theater.TheaterInactive);

        SetHostBandShown(false);
        ShowLive(false, warUp ? MfdStrings.Theater.JoinAFactionToCommandItsWar : MfdStrings.Theater.TheaterWarNotActive);
        Console.Footer.Set(warUp ? MfdStrings.Theater.JoinAFactionToCommand : MfdStrings.Theater.TheaterInactive, AvState.Inert);
    }

    private void BindSeatBand(WarSeatView seat, bool seated)
    {
        if (!MissionProfile.AllowsModule("living-war"))
        {
            seatBand.Set(MfdStrings.Theater.ReadOnly, AvState.Inert);
            seatButton.Label = MfdStrings.Theater.TakeSeat;
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Interactable = false;
            AvTip.Set(seatButton.Rect, MfdStrings.Theater.LivingWarOffStrWatches);
            return;
        }

        if (seat.SeatLocked && !seat.HasPlayerSeat)
        {
            seatBand.Set("Seat Locked", AvState.Caution);
            seatButton.Label = seat.CanAppointSeat ? MfdStrings.Theater.TakeSeat : "LOCKED";
            seatButton.Interactable = seat.CanAppointSeat && seat.LocalCanTake;
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Cue = AvUiCue.Engage;
            AvTip.Set(seatButton.Rect, seat.CanAppointSeat
                ? "Seat is locked to host appointment. Click to take command or unlock below."
                : "Command seat is locked by the host.");
            return;
        }

        if (!seat.HasPlayerSeat)
        {
            seatButton.Label = MfdStrings.Theater.TakeSeat;
            seatBand.Set(MfdStrings.Theater.AiGeneral, AvState.Inert);
            AvTip.Set(seatButton.Rect, "Take theater command. AI manages the war automatically when released.");
            seatButton.SetStyle(AvButtonStyle.Primary);
            seatButton.Cue = AvUiCue.Engage;
            seatButton.Interactable = seat.LocalCanTake;
        }
        else if (seated)
        {
            seatButton.Label = MfdStrings.Theater.Release;
            seatBand.Set(seat.SeatLocked ? "You cmd (Locked)" : "You command", AvState.Ready);
            AvTip.Set(seatButton.Rect, "Release theater command back to AI staff.");
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Cue = AvUiCue.Release;
            seatButton.Interactable = true;
        }
        else
        {
            string holder = string.IsNullOrWhiteSpace(seat.HolderName)
                ? MfdStrings.Theater.Commander
                : StrUiKit.MixedTitle(seat.HolderName);
            seatButton.Label = MfdStrings.Theater.Held;
            seatBand.Set(holder, AvState.Caution);
            AvTip.Set(seatButton.Rect, MfdStrings.Theater.SeatHeldByOrdersLocked(holder));
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Interactable = false;
        }
    }

    private void BindHostBand(WarSeatView seat)
    {
        bool showHost = seat.CanAppointSeat;
        if (!showHost)
        {
            appointExpanded = false;
            SetHostBandShown(false);
            return;
        }

        if (appointExpanded) RefreshFactionPlayers();
        hostBand.Bind(seat, appointExpanded, scratch.PlayerIds, scratch.PlayerNames);
        SetHostBandShown(true);
    }

    private void SetHostBandShown(bool shown)
    {
        if (hostBand == null) return;
        float h = shown ? hostBand.Measure(AvTokens.PanelWidth - 2f * AvGridTokens.Pad) : 0f;
        bool changed = shown != lastHostBandShown || Mathf.Abs(h - lastHostBandHeight) > 0.5f;
        hostBand.SetShown(shown);
        lastHostBandShown = shown;
        lastHostBandHeight = h;
        if (changed && Console != null)
            Console.Relayout();
    }

    private void RefreshFactionPlayers()
    {
        float now = Time.unscaledTime;
        byte side = WarState.LocalSide;
        if (side == appointCheckSide && now < nextAppointCheck) return;
        appointCheckSide = side;
        nextAppointCheck = now + 1.5f;
        CollectFactionPlayers();
    }

    private void CollectFactionPlayers()
    {
        scratch.PlayerIds.Clear();
        scratch.PlayerNames.Clear();
        if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq == null) return;
        foreach (Player p in hq.GetPlayers(sortByScore: true))
        {
            if (p == null) continue;
            ulong id = PlayerIdentity.Of(p);
            if (id == PlayerIdentity.None) continue;
            string name = p.GetDisplayName(PlayerNameContext.Other);
            scratch.PlayerIds.Add(id);
            scratch.PlayerNames.Add(string.IsNullOrWhiteSpace(name) ? "PLAYER" : name.Trim());
        }
    }

    private void BindCausalOrFallback(AvNote note, string fallback, AvState fallbackState = AvState.Info)
    {
        if (note == null) return;
        float gameTime = WarState.GameTime;
        bool showCausal = !string.IsNullOrEmpty(WarState.LastCausalSentence) &&
                          WarState.LastCausalTime >= 0f &&
                          gameTime - WarState.LastCausalTime <= CausalDisplaySeconds;
        if (showCausal)
        {
            note.Set(WarState.LastCausalSentence, lastOrderAccepted ? AvState.Ready : AvState.Caution);
            return;
        }
        note.Set(fallback ?? string.Empty, fallbackState);
    }

    private void Feedback(WarOrderResult result, AvUiCue success)
    {
        lastOrderAccepted = result.Accepted;
        if (!string.IsNullOrEmpty(result.CausalSentence))
            WarState.RecordCausalFeedback(result.CausalSentence, WarState.GameTime);
        AvUiSound.Play(result.Accepted ? success : AvUiCue.Caution);
    }

    private void OnSeatToggleClicked()
    {
        if (!WarState.Available) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;

        WarSeatView seat = WarState.GetSeat(side);
        WarOrderResult result;
        if (!seat.HasPlayerSeat) result = WarState.TakeSeat();
        else if (seat.LocalCanTake) result = WarState.ReleaseSeat();
        else return;

        Feedback(result, AvUiCue.Engage);
        if (!result.Accepted || !WarState.GetSeat(side).HasPlayerSeat)
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        Refresh();
    }

    private void OnFoldDrawerClicked()
    {
        if (WarState.Available && WarState.LocalSide != 0)
        {
            CommandOverlayState.SetCommanderMode(true);
            CommandOverlayState.StrPlanning = true;
        }
        AvUiSound.Play(AvUiCue.Press);
        MfdColumnFold.Fold(Screen);
    }

    private void OnHostLockToggled()
    {
        byte side = WarState.LocalSide;
        if (side == 0) return;
        WarSeatView seat = WarState.GetSeat(side);
        Feedback(WarState.SetSeatLocked(!seat.SeatLocked), AvUiCue.Confirm);
        Refresh();
    }

    private void OnHostKickToAiClicked()
    {
        Feedback(WarState.AppointSeat(0UL), AvUiCue.Release);
        appointExpanded = false;
        Refresh();
    }

    private void OnHostAppointToggled()
    {
        appointExpanded = !appointExpanded;
        if (appointExpanded)
        {
            nextAppointCheck = 0f;
            RefreshFactionPlayers();
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void ExecuteAppoint(ulong playerId)
    {
        Feedback(WarState.AppointSeat(playerId), AvUiCue.Confirm);
        appointExpanded = false;
        Refresh();
    }

    private void OnPageChanged(int index)
    {
        if (index != TabProduction && CommandOverlayState.ResourceFilter.HasValue)
            CommandOverlayState.ShowResources(true);
        if (index == TabIntel)
        {
            appointExpanded = false;
            if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
                CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        }
        Refresh();
    }

    private void OnOverlayStateChanged()
    {
        overlayDirty = true;
    }

    private void PickFrontPin(int frontId)
    {
        if (!Visible || FindFront(frontId).Id == 0) return;
        SelectFront(frontId, focusMap: false);
    }

    private void SelectFront(int frontId, bool focusMap = true)
    {
        if (frontId <= 0) return;
        selectedFrontId = frontId;
        CommandOverlayState.SetSelectedFrontId(frontId);
        if (focusMap)
        {
            WarSnapshotView snap = WarState.Snapshot;
            WarFrontView f = FindFront(frontId);
            if (f.Id != 0 && StrGeneralSeatModel.TryGetFrontCentroid(in snap, in f, out float x, out float z))
                CommandOverlayState.MapProjection.Focus(x, z);
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void SelectBrigade(int brigadeId, bool focusMap = true)
    {
        if (brigadeId <= 0) return;
        selectedBrigadeId = brigadeId;
        CommandOverlayState.SetSelectedBrigade(brigadeId);
        if (focusMap)
        {
            WarBrigadeView b = FindBrigade(brigadeId);
            if (b.Id != 0 && (Mathf.Abs(b.X) > 0.1f || Mathf.Abs(b.Z) > 0.1f))
                CommandOverlayState.MapProjection.Focus(b.X, b.Z);
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void ToggleMapTool(StrMapTool tool)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        WarSeatView seat = WarState.GetSeat(side);
        if (!(seat.HasPlayerSeat && seat.LocalCanTake))
        {
            Feedback(new WarOrderResult(false, "Take Commander Seat to use map tools."), AvUiCue.Caution);
            Refresh();
            return;
        }
        StrMapTool next = CommandOverlayState.ActiveStrTool == tool ? StrMapTool.None : tool;
        CommandOverlayState.SetCommanderMode(true);
        CommandOverlayState.SetActiveStrTool(next);
        AvUiSound.Play(next != StrMapTool.None ? AvUiCue.Engage : AvUiCue.Release);
        Refresh();
    }

    private void FocusZone(int zoneId)
    {
        if (zoneId == 0 || !WarState.TryGetZone(zoneId, out WarZoneView zone)) return;
        CommandOverlayState.MapProjection.Focus(zone.X, zone.Z);
        AvUiSound.Play(AvUiCue.Press);
    }

    private WarFrontView FindFront(int frontId)
    {
        if (frontId == 0) return default;
        for (int i = 0; i < scratch.Fronts.Count; i++)
            if (scratch.Fronts[i].Id == frontId) return scratch.Fronts[i];
        return default;
    }

    private WarBrigadeView FindBrigade(int brigadeId)
    {
        if (brigadeId == 0) return default;
        for (int i = 0; i < scratch.Brigades.Count; i++)
            if (scratch.Brigades[i].Id == brigadeId) return scratch.Brigades[i];
        return default;
    }

    private static string HqStatus(in WarFrontView front, float gameTime, out AvState state)
    {
        float frozen = Mathf.Max(0f, front.FrozenUntilGameTime - gameTime);
        if (!front.HqAlive || frozen > 0.5f)
        {
            state = AvState.Danger;
            return frozen > 0.5f ? "HQ LOST " + AvNum.Clock(Mathf.Ceil(frozen)) : MfdStrings.Theater.HqLost;
        }
        state = AvState.Ready;
        return MfdStrings.Theater.HqOk;
    }

    // Shared Header Right: Seat status pill + Take/Release button + Fold Drawer icon button.
    private sealed class StrSeatHeaderBand : AvPart
    {
        private const float FoldW = 26f, Gap = 5f;
        private readonly StrPill pill;
        private readonly AvControl button;
        private readonly AvControl foldBtn;
        private float placedW = -1f;

        public StrSeatHeaderBand(RectTransform parent, AvControl seatBtn, AvControl fold)
        {
            Rect = AvLay.Child(parent, "SeatHeader");
            pill = new StrPill(Rect, "SeatPill");
            button = seatBtn;
            foldBtn = fold;
            button.Rect.SetParent(Rect, false);
            foldBtn.Rect.SetParent(Rect, false);
        }

        public void Set(string status, AvState state)
        {
            pill.Set(status, state);
            if (placedW > 0f) Layout(placedW, 28f);
        }

        public override float Measure(float width) => 28f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            Layout(s.W, s.H);
        }

        private void Layout(float w, float h)
        {
            float foldX = Mathf.Max(0f, w - FoldW);
            float btnW = Mathf.Clamp(button.PreferredWidth + 8f, 60f, 88f);
            float btnX = Mathf.Max(0f, foldX - Gap - btnW);
            float maxPillW = Mathf.Max(62f, btnX - Gap);
            float pillW = Mathf.Min(Mathf.Max(68f, pill.PreferredWidth), maxPillW);
            float pillX = Mathf.Max(0f, btnX - Gap - pillW);

            pill.Place(pillX, (h - 22f) * 0.5f, pillW, 22f);
            AvLay.Place(button.Rect, btnX, (h - 26f) * 0.5f, btnW, 26f);
            AvLay.Place(foldBtn.Rect, foldX, (h - 26f) * 0.5f, FoldW, 26f);
        }

        public override void Restyle()
        {
            pill.Restyle();
            button.Restyle();
            foldBtn.Restyle();
        }
    }

    // Shared MP Host Seat Controls band: Lock/Unlock + Kick to AI + expandable Appoint player list.
    private sealed class StrHostSeatBand : AvPart
    {
        private const int MaxCandidates = 4;
        private const float BarH = 28f, CandidateH = 26f, Pad = 6f, Gap = 5f;

        private readonly AvFrame frame;
        private readonly TMP_Text label;
        private readonly AvControl lockBtn, kickBtn, appointBtn;
        private readonly RectTransform[] candRows = new RectTransform[MaxCandidates];
        private readonly TMP_Text[] candNames = new TMP_Text[MaxCandidates];
        private readonly AvControl[] candBtns = new AvControl[MaxCandidates];
        private readonly ulong[] candIds = new ulong[MaxCandidates];
        private int visibleCandidates;
        private bool expanded;

        public StrHostSeatBand(
            RectTransform parent,
            Action onToggleLock,
            Action onKickToAi,
            Action onToggleAppoint,
            Action<ulong> onAppointPlayer)
        {
            Rect = AvLay.Child(parent, "HostSeatBand");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            label = AvText.Make(Rect, "HostLabel", AvTextRole.Label, "HOST CONTROLS", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);

            lockBtn = AvControl.Make(Rect, new AvControl.Spec("LOCK", onToggleLock, AvButtonStyle.Toggle, AvIcon.Lock));
            kickBtn = AvControl.Make(Rect, new AvControl.Spec("KICK TO AI", onKickToAi, AvButtonStyle.Quiet, AvIcon.X));
            appointBtn = AvControl.Make(Rect, new AvControl.Spec("APPOINT", onToggleAppoint, AvButtonStyle.Default, AvIcon.UsersGroup));
            lockBtn.SingleLine();
            kickBtn.SingleLine();
            appointBtn.SingleLine();
            AvTip.Set(lockBtn.Rect, "Lock or unlock the Commander Seat so only the host can appoint commanders.");
            AvTip.Set(kickBtn.Rect, "Remove the current player commander and return control to the AI General.");
            AvTip.Set(appointBtn.Rect, "Choose a faction player to appoint to the Commander Seat.");

            for (int i = 0; i < MaxCandidates; i++)
            {
                int idx = i;
                RectTransform row = AvLay.Child(Rect, "CandRow" + i);
                TMP_Text name = AvText.Make(row, "Name", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(name, false);
                AvControl btn = AvControl.Make(row, new AvControl.Spec(MfdStrings.Theater.Appoint, () => onAppointPlayer?.Invoke(candIds[idx]), AvButtonStyle.Default));
                btn.SingleLine();
                row.gameObject.SetActive(false);
                candRows[i] = row;
                candNames[i] = name;
                candBtns[i] = btn;
            }
            Restyle();
        }

        public void Bind(WarSeatView seat, bool showCandidates, List<ulong> playerIds, List<string> playerNames)
        {
            expanded = showCandidates;
            lockBtn.Label = seat.SeatLocked ? "UNLOCK" : "LOCK";
            lockBtn.SetIcon(seat.SeatLocked ? AvIcon.LockOpen : AvIcon.Lock);
            lockBtn.Latched = seat.SeatLocked;

            kickBtn.Interactable = seat.HasPlayerSeat;
            appointBtn.Latched = showCandidates;

            visibleCandidates = showCandidates && playerIds != null ? Mathf.Min(playerIds.Count, MaxCandidates) : 0;
            for (int i = 0; i < MaxCandidates; i++)
            {
                bool active = i < visibleCandidates;
                AvBind.Active(candRows[i], active);
                if (!active)
                {
                    candIds[i] = 0UL;
                    continue;
                }
                ulong pid = playerIds[i];
                candIds[i] = pid;
                bool isHolder = seat.HasPlayerSeat && seat.HolderPlayerId == pid;
                string display = i < playerNames.Count ? StrUiKit.MixedTitle(playerNames[i]) : "Player";
                AvText.Set(candNames[i], isHolder ? display + " (Current)" : display);
                candBtns[i].Label = isHolder ? "SEATED" : MfdStrings.Theater.Appoint;
                candBtns[i].Interactable = !isHolder;
                candBtns[i].SetStyle(isHolder ? AvButtonStyle.Quiet : AvButtonStyle.Default);
            }
        }

        public override float Measure(float width)
        {
            if (!expanded || visibleCandidates == 0) return BarH + 4f;
            return BarH + 6f + visibleCandidates * (CandidateH + 2f) + 4f;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float btnH = 22f;
            float yBtn = (BarH - btnH) * 0.5f + 2f;
            float wLock = 84f, wKick = 96f, wApp = 90f;
            float rightX = s.W - Pad;

            AvLay.Place(appointBtn.Rect, rightX - wApp, yBtn, wApp, btnH);
            rightX -= wApp + Gap;
            AvLay.Place(kickBtn.Rect, rightX - wKick, yBtn, wKick, btnH);
            rightX -= wKick + Gap;
            AvLay.Place(lockBtn.Rect, rightX - wLock, yBtn, wLock, btnH);
            rightX -= wLock + Gap;
            AvLay.Place(label.rectTransform, Pad, 2f, Mathf.Max(40f, rightX - Pad), BarH);

            float cy = BarH + 4f;
            for (int i = 0; i < visibleCandidates; i++)
            {
                AvLay.Place(candRows[i], Pad, cy, s.W - 2f * Pad, CandidateH);
                float cw = s.W - 2f * Pad;
                float bw = 82f;
                AvLay.Place(candNames[i].rectTransform, 4f, 0f, Mathf.Max(40f, cw - bw - 10f), CandidateH);
                AvLay.Place(candBtns[i].Rect, cw - bw, 2f, bw, CandidateH - 4f);
                cy += CandidateH + 2f;
            }
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.55f));
            frame.SetLeftBar(2f, AvInk.Select);
            label.color = AvInk.Dim;
            lockBtn.Restyle();
            kickBtn.Restyle();
            appointBtn.Restyle();
            for (int i = 0; i < MaxCandidates; i++)
            {
                candNames[i].color = AvInk.Ink;
                candBtns[i].Restyle();
            }
        }
    }
}
