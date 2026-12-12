using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// THEATER MFD: COMMAND (KPIs, fronts, selected front card, offensives), CHAIN OF COMMAND (seat, doctrine, commanders, regiments), INTEL (balance of forces, enemy fronts, modifiers).
internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabCommand = 0;
    private const int TabChain = 1;
    private const int TabIntel = 2;
    private const int TabCount = 3;
    private const float CausalDisplaySeconds = 9f;
    private const string PickOwner = "boscali.str.target";

    private readonly CommandSettings settings;
    private readonly IStrHub hub;
    private readonly StrGeneralSeatScratch scratch = new StrGeneralSeatScratch();
    private readonly List<AvPart>[] liveParts = { new List<AvPart>(), new List<AvPart>(), new List<AvPart>() };
    private readonly AvNote[] offlineNotes = new AvNote[TabCount];

    private RectTransform registeredRoot;
    private StrSeatHeaderBand seatBand;
    private AvControl seatButton;

    private int selectedFrontId;
    private bool liveShown = true;
    private bool lastOrderAccepted = true;
    private bool wasVisible;
    private int lastWarRev = -1;
    private int lastPreviewRev = -1;
    private int lastPage = -1;
    private byte lastSide;
    private string lastCausal = string.Empty;
    private float nextPeriodicRefresh;
    private bool wasPickerBusy;

    private bool rightPickDown;
    private Vector2 rightPickPos;
    private bool leftPickDown;
    private Vector2 leftPickPos;

    internal StrMfdPanel(CommandSettings config, IStrHub strHub)
        : base(MfdSlots.Str, MfdStrings.Theater.Title, "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Crosshair, "COMMAND"),
            (AvIcon.Crown, "CHAIN OF COMMAND"),
            (AvIcon.Radar2, "INTEL"))
    {
        Rail = new MfdRailInfo(MfdStrings.Theater.TitleUpper, AvIcon.Territory, MfdRailGroup.War, 0);
        settings = config;
        hub = strHub;
    }

    public override bool Enabled =>
        settings.Enabled.Value &&
        MissionProfile.AllowsModule("command") &&
        MissionProfile.AllowsModule("strategic-command");

    protected override float RefreshInterval => 0f;

    protected override void Clear()
    {
        CommandOverlayState.StrFrontPicked -= PickFrontPin;
        CommandOverlayState.StrPlanning = false;
        if (registeredRoot != null)
        {
            MapControlRects.Unregister(registeredRoot);
            registeredRoot = null;
        }
        if (Console != null)
            Console.PageChanged -= OnPageChanged;

        DisarmTargetPicker();
        WarState.ClearActivePreview();

        for (int i = 0; i < TabCount; i++) { liveParts[i].Clear(); offlineNotes[i] = null; }
        seatBand = null;
        seatButton = null;
        ClearCommandParts();
        ClearChainParts();
        ClearIntelParts();

        ClearDraft();
        selectedFrontId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        liveShown = true;
        wasVisible = false;
        lastWarRev = lastPreviewRev = lastPage = -1;
        lastSide = 0;
        lastCausal = string.Empty;
        nextPeriodicRefresh = 0f;
        wasPickerBusy = false;
        rightPickDown = leftPickDown = false;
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
        console.SetEyebrow(MfdStrings.Theater.War);
        console.SetTabTip(TabCommand, "Review fronts, orders and available pilot tasks.");
        console.SetTabTip(TabChain, "See who commands each front and review the current doctrine.");
        console.SetTabTip(TabIntel, "Compare both sides and check the effects of current events.");

        seatButton = AvControl.Make(console.Root, new AvControl.Spec(MfdStrings.Theater.TakeSeat, OnSeatToggleClicked, AvButtonStyle.Quiet));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;
        seatBand = new StrSeatHeaderBand(console.Root, seatButton);
        console.HeaderRight(seatBand, 244f);

        for (int i = 0; i < TabCount; i++)
        {
            AvFlow page = console.Page(i);
            offlineNotes[i] = page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 20f });
        }
        ComposeCommandTab(console);
        ComposeChainTab(console);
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
        CommandOverlayState.StrPlanning = visible && Console != null && Console.CurrentPage == TabCommand &&
            WarState.Available && WarState.LocalSide != 0;
        if (!visible)
        {
            if (!wasVisible) return;
            wasVisible = false;
            DisarmTargetPicker();
            ClearDraft();
            return;
        }
        wasVisible = true;

        TickMapInteractions();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int warRev = warUp ? WarState.Revision : -1;
        int currentPage = Console != null ? Console.CurrentPage : TabCommand;
        float now = Time.unscaledTime;

        bool dirty = warRev != lastWarRev ||
                     WarState.PreviewRevision != lastPreviewRev ||
                     currentPage != lastPage ||
                     side != lastSide ||
                     !string.Equals(WarState.LastCausalSentence, lastCausal, StringComparison.Ordinal) ||
                     MapPicker.IsBusy != wasPickerBusy ||
                     now >= nextPeriodicRefresh;
        if (!dirty) return;

        nextPeriodicRefresh = now + 0.35f;
        if (warRev != lastWarRev && hasStaged) RecomputeStagedPreview();
        Refresh();
    }

    public override void Refresh()
    {
        if (Console == null || seatBand == null) return;

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int currentPage = Console.CurrentPage;
        CommandOverlayState.StrPlanning = Visible && currentPage == TabCommand && warUp && side != 0;
        if (lastSide != side || currentPage != TabCommand)
        {
            DisarmTargetPicker();
            ClearDraft();
            if (lastSide != side) selectedFrontId = 0;
        }
        lastSide = side;
        lastWarRev = warUp ? WarState.Revision : -1;
        lastPreviewRev = WarState.PreviewRevision;
        lastPage = currentPage;
        lastCausal = WarState.LastCausalSentence;
        wasPickerBusy = MapPicker.IsBusy;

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

        StrGeneralSeatModel.CollectSideFronts(in snap, side, scratch.Fronts);
        StrGeneralSeatModel.CollectSideRegiments(in snap, side, scratch.Regiments);
        if (FindFront(selectedFrontId).Id == 0)
        {
            ClearDraft();
            selectedFrontId = StrGeneralSeatModel.PickDefaultFrontId(in snap, side, selectedFrontId);
        }
        if (!seated && (hasStaged || mode != OrderMode.None)) ClearDraft();
        CommandOverlayState.SetSelectedFrontId(selectedFrontId);

        if (currentPage == TabChain) RenderChainPage(in snap, seat, side);
        else if (currentPage == TabIntel) RenderIntelPage(in snap, side);
        else RenderCommandPage(in snap, seat, side, seated);
    }

    private void RenderInactive(bool warUp)
    {
        DisarmTargetPicker();
        ClearDraft();
        selectedFrontId = 0;
        CommandOverlayState.SetSelectedFrontId(0);
        seatBand.Set(warUp ? MfdStrings.Theater.NoFaction : MfdStrings.Theater.TheaterOffline, AvState.Inert);
        seatButton.Label = MfdStrings.Theater.TakeSeat;
        seatButton.Interactable = false;
        seatButton.SetStyle(AvButtonStyle.Quiet);
        AvTip.Set(seatButton.Rect, warUp ? MfdStrings.Theater.JoinAFactionToCommand : MfdStrings.Theater.TheaterInactive);
        ShowLive(false, warUp ? MfdStrings.Theater.JoinAFactionToCommandItsWar : MfdStrings.Theater.TheaterWarNotActive);
        Console.Footer.Set(warUp ? MfdStrings.Theater.JoinAFactionToCommand : MfdStrings.Theater.TheaterInactive, AvState.Inert);
    }

    private void BindSeatBand(WarSeatView seat, bool seated)
    {
        if (!seat.HasPlayerSeat)
        {
            seatButton.Label = MfdStrings.Theater.TakeSeat;
            seatBand.Set(MfdStrings.Theater.AiGeneral, AvState.Inert);
            AvTip.Set(seatButton.Rect, "Take command to set standing orders. Staff manages delegated fronts while you fly.");
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Cue = AvUiCue.Engage;
            seatButton.Interactable = true;
        }
        else if (seated)
        {
            seatButton.Label = MfdStrings.Theater.Release;
            seatBand.Set(MfdStrings.Theater.YouHaveCommand, AvState.Ready);
            AvTip.Set(seatButton.Rect, "Return command to the staff.");
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Cue = AvUiCue.Release;
            seatButton.Interactable = true;
        }
        else
        {
            string holder = string.IsNullOrWhiteSpace(seat.HolderName) ? MfdStrings.Theater.Commander : StrUiKit.MixedTitle(seat.HolderName);
            seatButton.Label = MfdStrings.Theater.Held;
            seatBand.Set(MfdStrings.Theater.CommandsFormat(holder), AvState.Caution);
            AvTip.Set(seatButton.Rect, MfdStrings.Theater.SeatHeldByOrdersLocked(holder));
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Interactable = false;
        }
    }

    private void BindPlanStrip(AvNote note, in WarSnapshotView snap, byte side, string fallback)
    {
        float gameTime = WarState.GameTime;
        bool showCausal = !string.IsNullOrEmpty(WarState.LastCausalSentence) &&
                          WarState.LastCausalTime >= 0f &&
                          gameTime - WarState.LastCausalTime <= CausalDisplaySeconds;
        if (showCausal)
        {
            note.Set(WarState.LastCausalSentence, lastOrderAccepted ? AvState.Ready : AvState.Caution);
            return;
        }
        string plan = StrGeneralSeatModel.FindActivePlanSentence(in snap, side);
        note.Set(string.IsNullOrEmpty(plan) ? fallback : plan, AvState.Info);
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
        {
            DisarmTargetPicker();
            ClearDraft();
        }
        Refresh();
    }

    private void OnPageChanged(int index)
    {
        if (index != TabCommand) DisarmTargetPicker();
        Refresh();
    }

    private void PickFrontPin(int frontId)
    {
        if (!Visible || MapPicker.IsBusy || FindFront(frontId).Id == 0) return;
        SelectFront(frontId);
    }

    private void SelectFront(int frontId)
    {
        if (frontId == 0) return;
        if (frontId != selectedFrontId)
        {
            selectedFrontId = frontId;
            CommandOverlayState.SetSelectedFrontId(selectedFrontId);
            DisarmTargetPicker();
            ClearDraft();
        }
        AvUiSound.Play(AvUiCue.Press);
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

    private void TickMapInteractions()
    {
        if (!WarState.Available || Console == null || Console.CurrentPage != TabCommand) { rightPickDown = leftPickDown = false; return; }
        byte side = WarState.LocalSide;
        if (side == 0) return;

        bool picking = mode == OrderMode.Offensive && MapPicker.IsOwner(PickOwner);
        if (picking && MapTool.CancelPressed()) { CancelOrder(); return; }

        if (MapPicker.IsBusy && !MapPicker.IsOwner(PickOwner))
        {
            rightPickDown = leftPickDown = false;
            return;
        }

        if (picking)
        {
            if (Input.GetMouseButtonDown(MapTool.Button))
            {
                rightPickPos = Input.mousePosition;
                rightPickDown = !MapTool.Typing() && hub.CanStartMapPick();
            }
            if (rightPickDown && Input.GetMouseButtonUp(MapTool.Button))
            {
                rightPickDown = false;
                if (MapTool.IsClick(rightPickPos, Input.mousePosition) && hub.TryFinishMapPick(false, out float x, out float z))
                {
                    HandleMapTargetClick(side, x, z);
                    return;
                }
            }
        }
        else rightPickDown = false;

        if (Input.GetMouseButtonDown(0))
        {
            leftPickPos = Input.mousePosition;
            leftPickDown = !MapTool.Typing() && hub.CanStartMapPick();
        }
        if (leftPickDown && Input.GetMouseButtonUp(0))
        {
            leftPickDown = false;
            if (MapTool.IsClick(leftPickPos, Input.mousePosition) && hub.TryFinishMapPick(true, out float x, out float z))
            {
                if (picking) HandleMapTargetClick(side, x, z);
                else HandleMapFrontSelect(side, x, z);
            }
        }
    }

    private void HandleMapFrontSelect(byte side, float worldX, float worldZ)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (StrGeneralSeatModel.TryFindFrontAtWorldPoint(in snap, side, worldX, worldZ, out WarFrontView front))
            SelectFront(front.Id);
    }

    private void HandleMapTargetClick(byte side, float worldX, float worldZ)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindZoneAtWorldPoint(in snap, side, worldX, worldZ, hostileOnly: true, out WarZoneView zone)) return;
        AvUiSound.Play(AvUiCue.Press);
        StageOffensive(zone.Id);
    }

    private void EnsureTargetPicker()
    {
        if (!MapPicker.IsOwner(PickOwner))
            MapPicker.TryArm(PickOwner, MapPicker.GestureRight, "SECURE AND HOLD · SELECT AN OBJECTIVE ON THE MAP");
    }

    private void DisarmTargetPicker()
    {
        rightPickDown = false;
        MapPicker.Disarm(PickOwner);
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

    // Header command seat pill + quiet Release/Take seat button aligned right per A · Glass.
    private sealed class StrSeatHeaderBand : AvPart
    {
        private readonly StrPill pill;
        private readonly AvControl button;
        private float placedW = -1f;

        public StrSeatHeaderBand(RectTransform parent, AvControl seatBtn)
        {
            Rect = AvLay.Child(parent, "SeatHeader");
            pill = new StrPill(Rect, "SeatPill");
            button = seatBtn;
            button.Rect.SetParent(Rect, false);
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
            float btnW = Mathf.Clamp(button.PreferredWidth + 8f, 60f, 96f);
            float pillW = Mathf.Min(Mathf.Max(80f, pill.PreferredWidth), Mathf.Max(80f, w - btnW - 6f));
            pill.Place(Mathf.Max(0f, w - btnW - 6f - pillW), (h - 22f) * 0.5f, pillW, 22f);
            AvLay.Place(button.Rect, Mathf.Max(0f, w - btnW), (h - 26f) * 0.5f, btnW, 26f);
        }

        public override void Restyle()
        {
            pill.Restyle();
            button.Restyle();
        }
    }
}
