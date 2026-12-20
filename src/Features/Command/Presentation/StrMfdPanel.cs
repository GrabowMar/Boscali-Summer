using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// STR MFD (3-Tab Macro Theater Command Console):
//   0: THEATER    — Canonical Momentum strip, Front Sectors (4 postures + priority + ATTACK/DEFEND), Battle Groups (frontline-first)
//   1: AIR & OPS  — Standing Air Doctrine, Target Bar + 6 single LAUNCH buttons, Live Air Packages, OPS Quick Link
//   2: HQ & INTEL — Theater Doctrine (above fold), 4 Economy Presets + Resources, 6 Macro Battle Group Deploy Cards, FOW Theater Digest
internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabTheater = 0;
    private const int TabAirOps = 1;
    private const int TabHqIntel = 2;
    private const int TabCount = 3;
    private const float OrderFeedbackSeconds = 6f;

    private readonly CommandSettings settings;
    private readonly StrGeneralSeatScratch scratch = new StrGeneralSeatScratch();
    private readonly List<int> selectedGroupScratch = new List<int>(16);
    private readonly List<AvPart>[] liveParts =
    {
        new List<AvPart>(16),
        new List<AvPart>(16),
        new List<AvPart>(20),
    };
    private readonly AvNote[] offlineNotes = new AvNote[TabCount];

    private RectTransform registeredRoot;
    private StrSeatHeaderBand seatBand;
    private AvControl seatButton;
    private AvControl foldButton;
    private StrHostSeatBand hostBand;

    private int selectedFrontId;
    private int selectedGroupId;
    private bool liveShown = true;
    private string lastOfflineNote = string.Empty;
    private bool lastOrderAccepted = true;
    private string localOrderMessage = string.Empty;
    private float localOrderUntil;
    private bool overlayDirty;
    private int lastWarRev = -1;
    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastPage = -1;
    private byte lastSide;
    private float nextClockTick;
    private float nextAppointCheck;
    private byte appointCheckSide;
    private bool appointExpanded;
    private bool lastHostBandShown;
    private float lastHostBandHeight;

    internal StrMfdPanel(CommandSettings config)
        : base(MfdSlots.Str, MfdStrings.Theater.Title, "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Swords, "THEATER"),
            (AvIcon.Plane, "AIR & OPS"),
            (AvIcon.BuildingFactory, "HQ & INTEL"))
    {
        Rail = new MfdRailInfo(MfdStrings.Theater.TitleUpper, AvIcon.Territory, MfdRailGroup.War, 0);
        settings = config;
    }

    public override bool Enabled =>
        settings.Enabled.Value &&
        MissionProfile.AllowsModule("command") &&
        MissionProfile.AllowsModule("strategic-command");

    protected override float RefreshInterval => 0f;

    private static bool IsSingleplayerDirect() =>
        GameManager.gameState == GameState.SinglePlayer && MissionProfile.AllowsModule("living-war");

    private static bool CanCommandNow(WarSeatView seat, bool seated) =>
        seated || (IsSingleplayerDirect() && !seat.HasPlayerSeat && seat.LocalCanTake);

    protected override void Clear()
    {
        CommandOverlayState.StrFrontPicked -= PickFrontPin;
        CommandOverlayState.CommanderModeChanged -= OnOverlayStateChanged;
        CommandOverlayState.StrSelectionChanged -= OnOverlayStateChanged;
        CommandOverlayState.WarLayersChanged -= OnOverlayStateChanged;
        CommandOverlayState.SetCommanderMode(false);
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
        StrGeneralSeatModel.ResetMomentumTrend();

        for (int i = 0; i < TabCount; i++)
        {
            liveParts[i].Clear();
            offlineNotes[i] = null;
        }
        seatBand = null;
        seatButton = null;
        foldButton = null;
        hostBand = null;

        ClearTheaterParts();
        ClearAirOpsParts();
        ClearHqIntelParts();

        selectedFrontId = 0;
        selectedGroupId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        CommandOverlayState.ClearSelectedGroups();
        CommandOverlayState.SetSelectedAirPackage(0);
        liveShown = true;
        lastOfflineNote = string.Empty;
        localOrderMessage = string.Empty;
        localOrderUntil = 0f;
        overlayDirty = false;
        lastWarRev = lastTopoRev = lastCountersRev = lastPage = -1;
        lastSide = 0;
        nextClockTick = 0f;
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
        CommandOverlayState.WarLayersChanged += OnOverlayStateChanged;

        console.SetEyebrow(MfdStrings.Theater.War);
        console.SetTabTip(TabTheater, "Frontline sectors, 1-click postures, and Battle Group assignments.");
        console.SetTabTip(TabAirOps, "Standing air doctrine, 1-click formation launches, live air packages, and OPS link.");
        console.SetTabTip(TabHqIntel, "Theater doctrine, economy presets, Battle Group deployment, and FOW digest.");

        seatButton = AvControl.Make(console.Root, new AvControl.Spec(MfdStrings.Theater.TakeSeat, OnSeatToggleClicked, AvButtonStyle.Quiet));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;

        foldButton = AvControl.Make(console.Root, new AvControl.Spec(string.Empty, OnFoldDrawerClicked, AvButtonStyle.Quiet, AvIcon.Minimize));
        foldButton.Bracket = 0f;
        AvTip.Set(foldButton.Rect, "Fold the STR drawer to view the full map. Commander Mode and the map toolbar stay active.");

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

        ComposeTheaterTab(console);
        ComposeAirOpsTab(console);
        ComposeHqIntelTab(console);
    }

    private T Live<T>(int tab, T part) where T : AvPart
    {
        liveParts[tab].Add(part);
        return part;
    }

    private void ShowLive(bool live, string offlineText)
    {
        bool changed = live != liveShown;
        string note = live ? string.Empty : offlineText ?? string.Empty;
        bool noteChanged = !string.Equals(note, lastOfflineNote, StringComparison.Ordinal);
        if (!changed && !noteChanged) return;
        lastOfflineNote = note;
        for (int t = 0; t < TabCount; t++)
        {
            if (offlineNotes[t] != null)
                offlineNotes[t].Set(note, AvState.Inert);
            if (!changed) continue;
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
        int currentPage = Console != null ? Console.CurrentPage : TabTheater;

        if (!visible)
        {
            CommandOverlayState.ProductionVisible = false;
            bool foldedCommanderAlive = MfdColumnFold.KeepsCommander && warUp && side != 0;
            if (!foldedCommanderAlive)
            {
                if (CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(false);
                if (CommandOverlayState.ResourceFilter.HasValue)
                    CommandOverlayState.ShowResources(true);
            }
            else if (!CommandOverlayState.CommanderMode)
            {
                CommandOverlayState.SetCommanderMode(true);
            }
            return;
        }

        if (warUp && side != 0)
        {
            if (!CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(true);
        }
        else if (CommandOverlayState.CommanderMode)
        {
            CommandOverlayState.SetCommanderMode(false);
        }
        CommandOverlayState.ProductionVisible = warUp && side != 0 && currentPage == TabHqIntel;

        int warRev = warUp ? WarState.Revision : -1;
        int topoRev = warUp ? WarState.TopologyRevision : -1;
        int countersRev = warUp ? WarState.CountersRevision : -1;
        float now = Time.unscaledTime;

        bool feedbackExpired = !string.IsNullOrEmpty(localOrderMessage) && now >= localOrderUntil;
        if (feedbackExpired) localOrderMessage = string.Empty;

        bool dirty = overlayDirty ||
                     feedbackExpired ||
                     warRev != lastWarRev ||
                     topoRev != lastTopoRev ||
                     countersRev != lastCountersRev ||
                     currentPage != lastPage ||
                     side != lastSide;

        if (dirty)
        {
            overlayDirty = false;
            nextClockTick = now + 1f;
            Refresh();
            return;
        }

        if (warUp && side != 0 && now >= nextClockTick)
        {
            nextClockTick = now + 1f;
            TickClocks(currentPage, side);
        }
    }

    private void TickClocks(int currentPage, byte side)
    {
        if (currentPage == TabAirOps)
        {
            TickAirOpsClock(side);
        }
        else if (currentPage == TabHqIntel)
        {
            WarSnapshotView snap = WarState.ViewerSnapshot;
            TickHqIntelClocks(in snap, side);
        }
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
            selectedGroupId = 0;
            appointExpanded = false;
            localOrderMessage = string.Empty;
            StrGeneralSeatModel.ResetMomentumTrend();
        }
        if (lastPage == TabHqIntel && currentPage != TabHqIntel && CommandOverlayState.ResourceFilter.HasValue)
            CommandOverlayState.ShowResources(true);

        lastSide = side;
        lastWarRev = warUp ? WarState.Revision : -1;
        lastTopoRev = warUp ? WarState.TopologyRevision : -1;
        lastCountersRev = warUp ? WarState.CountersRevision : -1;
        lastPage = currentPage;

        if (!warUp || side == 0)
        {
            RenderInactive(warUp);
            return;
        }

        ShowLive(true, null);

        WarSnapshotView snap = WarState.ViewerSnapshot;
        WarSeatView seat = WarState.GetSeat(side);
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;
        bool canCommand = CanCommandNow(seat, seated);

        BindSeatBand(seat, seated);
        BindHostBand(seat);

        StrGeneralSeatModel.CollectSideFronts(in snap, side, scratch.Fronts);

        int mapFrontId = CommandOverlayState.SelectedFrontId;
        if (mapFrontId > 0 && FindFront(mapFrontId).Id != 0)
            selectedFrontId = mapFrontId;
        if (FindFront(selectedFrontId).Id == 0)
            selectedFrontId = StrGeneralSeatModel.PickDefaultFrontId(in snap, side, selectedFrontId);
        CommandOverlayState.SetSelectedFrontId(selectedFrontId);

        StrGeneralSeatModel.CollectSideGroups(in snap, side, selectedFrontId, scratch.Groups);
        StrGeneralSeatModel.CollectSideAirPackages(in snap, side, scratch.AirPackages);
        StrGeneralSeatModel.CollectSideGenerals(WarState.ReadGenerals(side), in snap, side, scratch.Generals);

        int mapGroupId = CommandOverlayState.PrimarySelectedGroupId;
        if (mapGroupId > 0 && FindGroup(mapGroupId).Id != 0)
            selectedGroupId = mapGroupId;
        else if (selectedGroupId != 0 && FindGroup(selectedGroupId).Id == 0)
            selectedGroupId = 0;

        if (!canCommand && CommandOverlayState.ActiveStrTool != StrMapTool.None)
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);

        switch (currentPage)
        {
            case TabTheater:
                RenderTheaterPage(in snap, seat, side, canCommand);
                break;
            case TabAirOps:
                RenderAirOpsPage(in snap, seat, side, canCommand);
                break;
            case TabHqIntel:
                RenderHqIntelPage(in snap, seat, side, canCommand);
                break;
        }

        if (!MissionProfile.AllowsModule("living-war"))
            Console.Footer.Set(MfdStrings.Theater.ReadOnlyLivingWarOff, AvState.Inert);
    }

    private void RenderInactive(bool warUp)
    {
        selectedFrontId = 0;
        selectedGroupId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        CommandOverlayState.ClearSelectedGroups();
        CommandOverlayState.SetSelectedAirPackage(0);
        CommandOverlayState.ProductionVisible = false;
        if (CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(false);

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

        // Singleplayer zero-friction flow: player can issue orders directly at any time;
        // once seated, show an AI AUTO toggle to hand theater command back to the AI General.
        if (IsSingleplayerDirect())
        {
            if (seated)
            {
                seatBand.Set("You command", AvState.Ready);
                seatButton.Label = "AI AUTO";
                seatButton.SetStyle(AvButtonStyle.Quiet);
                seatButton.Cue = AvUiCue.Release;
                seatButton.Interactable = true;
                AvTip.Set(seatButton.Rect, "Hand theater command back to the AI General.");
            }
            else
            {
                seatBand.Set("AI Auto", AvState.Info);
                seatButton.Label = "COMMAND";
                seatButton.SetStyle(AvButtonStyle.Quiet);
                seatButton.Cue = AvUiCue.Engage;
                seatButton.Interactable = seat.LocalCanTake;
                AvTip.Set(seatButton.Rect, "AI General is active. Issuing any order automatically takes command.");
            }
            return;
        }

        if (seat.SeatLocked && !seat.HasPlayerSeat)
        {
            seatBand.Set("Seat locked", AvState.Caution);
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
            AvTip.Set(seatButton.Rect, "Take theater command. The AI General runs the war when the seat is released.");
            seatButton.SetStyle(AvButtonStyle.Primary);
            seatButton.Cue = AvUiCue.Engage;
            seatButton.Interactable = seat.LocalCanTake;
        }
        else if (seated)
        {
            seatButton.Label = MfdStrings.Theater.Release;
            seatBand.Set(seat.SeatLocked ? "You cmd (Locked)" : "You command", AvState.Ready);
            AvTip.Set(seatButton.Rect, "Release theater command to the AI General.");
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
        bool showHost = seat.CanAppointSeat && !IsSingleplayerDirect();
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

    private static ulong ResolveLocalPlayerId()
    {
        if (GameManager.GetLocalPlayer(out Player p) && p != null)
            return PlayerIdentity.Of(p);
        return GameAccess.IsServer() ? 1UL : 0UL;
    }

    // Transient order feedback goes strictly to Console.Footer so card headers never get hijacked.
    private void SetFooterWithFeedback(string fallback, AvState fallbackState)
    {
        if (Console == null) return;
        if (!string.IsNullOrEmpty(localOrderMessage) && Time.unscaledTime < localOrderUntil)
        {
            Console.Footer.Set(localOrderMessage, lastOrderAccepted ? AvState.Ready : AvState.Caution);
            return;
        }
        Console.Footer.Set(fallback ?? string.Empty, fallbackState);
    }

    private void Feedback(WarOrderResult result, AvUiCue success)
    {
        lastOrderAccepted = result.Accepted;
        if (!string.IsNullOrEmpty(result.CausalSentence))
        {
            localOrderMessage = result.CausalSentence;
            localOrderUntil = Time.unscaledTime + OrderFeedbackSeconds;
        }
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
        if (!result.Accepted || (!WarState.GetSeat(side).HasPlayerSeat && !IsSingleplayerDirect()))
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        Refresh();
    }

    private void OnFoldDrawerClicked()
    {
        if (WarState.Available && WarState.LocalSide != 0)
            CommandOverlayState.SetCommanderMode(true);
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
        if (index != TabHqIntel && CommandOverlayState.ResourceFilter.HasValue)
            CommandOverlayState.ShowResources(true);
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
            WarSnapshotView snap = WarState.ViewerSnapshot;
            WarFrontView f = FindFront(frontId);
            if (f.Id != 0 && StrGeneralSeatModel.TryGetFrontCentroid(in snap, in f, out float x, out float z))
                CommandOverlayState.MapProjection.Focus(x, z);
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void SelectGroup(int groupId, bool toggleMulti, bool focusMap = true)
    {
        if (groupId <= 0) return;
        selectedGroupId = groupId;
        CommandOverlayState.SetSelectedAirPackage(0);
        if (toggleMulti) CommandOverlayState.ToggleSelectedGroup(groupId);
        else CommandOverlayState.SetSelectedGroup(groupId);
        if (focusMap)
        {
            WarGroupView g = FindGroup(groupId);
            if (g.Id != 0 && (Mathf.Abs(g.X) > 0.1f || Mathf.Abs(g.Z) > 0.1f))
                CommandOverlayState.MapProjection.Focus(g.X, g.Z);
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void CollectActiveSelectedGroups(List<int> dest)
    {
        dest.Clear();
        IReadOnlyList<int> sel = CommandOverlayState.SelectedGroupIds;
        for (int i = 0; i < sel.Count; i++)
        {
            int id = sel[i];
            if (FindGroup(id).Id != 0) dest.Add(id);
        }
        if (dest.Count == 0 && selectedGroupId > 0 && FindGroup(selectedGroupId).Id != 0)
            dest.Add(selectedGroupId);
    }

    private void ToggleMapTool(StrMapTool tool)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        WarSeatView seat = WarState.GetSeat(side);
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;
        if (!CanCommandNow(seat, seated))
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

    private WarFrontView FindFront(int frontId)
    {
        if (frontId == 0) return default;
        for (int i = 0; i < scratch.Fronts.Count; i++)
            if (scratch.Fronts[i].Id == frontId) return scratch.Fronts[i];
        return default;
    }

    private WarGroupView FindGroup(int groupId)
    {
        if (groupId == 0) return default;
        for (int i = 0; i < scratch.Groups.Count; i++)
            if (scratch.Groups[i].Id == groupId) return scratch.Groups[i];
        return default;
    }

    private static void SetGaugeValue(AvGaugeGraphic gauge, float value)
    {
        if (gauge == null) return;
        float clamped = Mathf.Clamp01(value);
        if (Mathf.Abs(gauge.Value - clamped) > 0.002f)
            gauge.Value = clamped;
    }

    // Shared Header Right: Seat status pill + Take/Release/AI Auto button + Fold Drawer icon button.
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
