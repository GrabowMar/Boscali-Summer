using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

// THEATER MFD: COMMAND (fronts, posture, offensives), CHAIN OF COMMAND (seat, doctrine, commanders, regiments), INTEL (state of the war).
internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabCommand = 0;
    private const int TabChain = 1;
    private const int TabIntel = 2;
    private const int TabCount = 3;
    private const float CausalDisplaySeconds = 9f;
    private const string PickOwner = "boscali.str.target";

    private readonly CommandSettings settings;
    private readonly StrGeneralSeatScratch scratch = new StrGeneralSeatScratch();
    private readonly List<AvPart>[] liveParts = { new List<AvPart>(), new List<AvPart>(), new List<AvPart>() };
    private readonly AvNote[] offlineNotes = new AvNote[TabCount];

    private RectTransform registeredRoot;
    private AvChip[] headerChips;
    private AvRow seatRow;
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
        : base(MfdSlots.Str, "THEATER", "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Crosshair, "COMMAND"),
            (AvIcon.Crown, "CHAIN OF COMMAND"),
            (AvIcon.Radar2, "INTEL"))
    {
        Rail = new MfdRailInfo("THEATER", AvIcon.Territory, MfdRailGroup.War, 0);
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
        if (registeredRoot != null)
        {
            MapUiPointer.Unregister(registeredRoot);
            registeredRoot = null;
        }
        if (Console != null)
            Console.PageChanged -= OnPageChanged;

        DisarmTargetPicker();
        WarState.ClearActivePreview();

        for (int i = 0; i < TabCount; i++) { liveParts[i].Clear(); offlineNotes[i] = null; }
        headerChips = null;
        seatRow = null;
        seatButton = null;
        ClearCommandParts();
        ClearChainParts();
        ClearIntelParts();

        ClearDraft();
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
            if (registeredRoot != null) MapUiPointer.Unregister(registeredRoot);
            registeredRoot = Console.Root;
            MapUiPointer.Register(registeredRoot);
        }
        Refresh();
    }

    protected override void Compose(AvConsole console)
    {
        Clear();
        registeredRoot = console.Root;
        MapUiPointer.Register(registeredRoot);
        console.PageChanged += OnPageChanged;

        seatRow = new AvRow(console.Root);
        seatRow.Help = "Theater command seat. The AI general commands until a player takes the seat.";
        seatButton = seatRow.AddTrailing(new AvControl.Spec("TAKE SEAT", OnSeatToggleClicked, AvButtonStyle.Primary));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;
        console.HeaderBand(seatRow);
        headerChips = console.Chips(3);

        for (int i = 0; i < TabCount; i++)
        {
            AvFlow page = console.Page(i);
            offlineNotes[i] = page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 20f });
        }
        ComposeCommandTab(console);
        ComposeChainTab(console);
        ComposeIntelTab(console);
    }

    // Parts that only make sense while the war runs; hidden with the offline note shown instead.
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
        if (Console == null || seatRow == null) return;

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int currentPage = Console.CurrentPage;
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
        BindSeatRow(seat, seated);
        BindHeaderChips(in snap, side);

        StrGeneralSeatModel.CollectSideFronts(in snap, side, scratch.Fronts);
        StrGeneralSeatModel.CollectSideRegiments(in snap, side, scratch.Regiments);
        if (FindFront(selectedFrontId).Id == 0)
            selectedFrontId = StrGeneralSeatModel.PickDefaultFrontId(in snap, side, selectedFrontId);

        if (currentPage != TabCommand) DisarmTargetPicker();
        if (currentPage == TabChain) RenderChainPage(in snap, seat, side);
        else if (currentPage == TabIntel) RenderIntelPage(in snap, side);
        else RenderCommandPage(in snap, seat, side, seated);
    }

    private void RenderInactive(bool warUp)
    {
        DisarmTargetPicker();
        ClearDraft();
        seatRow.Set(warUp ? "NO FACTION" : "THEATER OFFLINE", warUp ? "Join a faction to see its war" : "The strategic war is not running", string.Empty, AvState.Inert);
        seatButton.Label = "TAKE SEAT";
        seatButton.Interactable = false;
        seatButton.SetStyle(AvButtonStyle.Quiet);
        headerChips[0].Set("MOMENTUM --", AvState.Inert);
        headerChips[1].Set("POOL --", AvState.Inert);
        headerChips[2].Set("THEATER OFF", AvState.Inert);
        ShowLive(false, warUp ? "JOIN A FACTION TO COMMAND ITS WAR" : "THEATER WAR NOT ACTIVE");
        Console.Footer.Set(warUp ? "JOIN A FACTION TO COMMAND" : "THEATER INACTIVE", AvState.Inert);
    }

    private void BindHeaderChips(in WarSnapshotView snap, byte side)
    {
        int pct = Mathf.RoundToInt(StrGeneralSeatModel.ComputeMomentumShare(in snap, side) * 100f);
        headerChips[0].Set("MOMENTUM " + pct.ToString(CultureInfo.InvariantCulture) + "%",
            pct >= 55 ? AvState.Ready : pct <= 45 ? AvState.Caution : AvState.Info);

        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            int bal = Mathf.RoundToInt(pool.Balance);
            headerChips[1].Set("POOL " + bal.ToString(CultureInfo.InvariantCulture) + " +" +
                               Mathf.RoundToInt(pool.IncomePerMin).ToString(CultureInfo.InvariantCulture) + "/M",
                bal >= 40 ? AvState.Ready : bal > 0 ? AvState.Info : AvState.Caution);
        }
        else headerChips[1].Set("POOL --", AvState.Inert);

        WarDoctrine doc = WarState.GetDoctrine(side);
        WarCabinetCardView card = WarState.GetCabinetCard(side);
        if (card.Valid && card.ChosenIndex < 0) headerChips[2].Set("CABINET WAITING", AvState.Caution);
        else if (snap.ActiveWorldEvent.Active) headerChips[2].Set("EVENT LIVE", AvState.Info);
        else if (doc != WarDoctrine.None) headerChips[2].Set(StrGeneralSeatModel.DoctrineLabel(doc), AvState.Ready);
        else headerChips[2].Set("NO DOCTRINE", AvState.Inert);
    }

    private void BindSeatRow(WarSeatView seat, bool seated)
    {
        if (!seat.HasPlayerSeat)
        {
            seatRow.Set("AI GENERAL", "Commands the theater until you take the seat", string.Empty, AvState.Inert);
            seatButton.Label = "TAKE SEAT";
            seatButton.SetStyle(AvButtonStyle.Primary);
            seatButton.Cue = AvUiCue.Engage;
            seatButton.Interactable = true;
            seatButton.Help = "Take command from the AI general.";
        }
        else if (seated)
        {
            seatRow.Set("YOU HAVE COMMAND", "Your orders go to every front", string.Empty, AvState.Ready);
            seatButton.Label = "RELEASE";
            seatButton.SetStyle(AvButtonStyle.Default);
            seatButton.Cue = AvUiCue.Release;
            seatButton.Interactable = true;
            seatButton.Help = "Release the seat; the AI general takes over again.";
        }
        else
        {
            string holder = string.IsNullOrWhiteSpace(seat.HolderName) ? "COMMANDER" : seat.HolderName.ToUpperInvariant();
            seatRow.Set(holder, "An ally holds the command seat", string.Empty, AvState.Caution);
            seatButton.Label = "HELD";
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Interactable = false;
            seatButton.Help = "Another player holds the command seat.";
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

    private void SelectFront(int frontId)
    {
        if (frontId == 0) return;
        if (frontId != selectedFrontId)
        {
            selectedFrontId = frontId;
            ClearStaged();
            selectedRegimentId = 0;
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
            return frozen > 0.5f ? "HQ LOST " + AvNum.Clock(Mathf.Ceil(frozen)) : "HQ LOST";
        }
        state = AvState.Ready;
        return "HQ OK";
    }

    private void TickMapInteractions()
    {
        if (!WarState.Available || Console == null || Console.CurrentPage != TabCommand) { rightPickDown = leftPickDown = false; return; }
        byte side = WarState.LocalSide;
        if (side == 0) return;

        bool picking = mode == OrderMode.Offensive;
        if (picking && MapTool.CancelPressed()) { CancelOrder(); return; }

        if (MapPicker.IsBusy && !MapPicker.IsOwner(PickOwner))
        {
            rightPickDown = leftPickDown = false;
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return;

        if (picking && MapPicker.IsOwner(PickOwner))
        {
            if (Input.GetMouseButtonDown(MapTool.Button))
            {
                rightPickPos = Input.mousePosition;
                rightPickDown = !MapTool.Typing() && !MapUiPointer.OverControls() && MapUiPointer.Contains(map.mapBackground.rectTransform, rightPickPos);
            }
            if (rightPickDown && Input.GetMouseButtonUp(MapTool.Button))
            {
                rightPickDown = false;
                if (MapTool.IsClick(rightPickPos, Input.mousePosition) && !MapUiPointer.OverControls() && map.TryGetCursorCoordinates(out GlobalPosition rightWorld))
                {
                    HandleMapTargetClick(side, rightWorld.x, rightWorld.z);
                    return;
                }
            }
        }
        else rightPickDown = false;

        if (Input.GetMouseButtonDown(0))
        {
            leftPickPos = Input.mousePosition;
            leftPickDown = !MapTool.Typing() && !MapUiPointer.OverControls() && MapUiPointer.Contains(map.mapBackground.rectTransform, leftPickPos);
        }
        if (leftPickDown && Input.GetMouseButtonUp(0))
        {
            leftPickDown = false;
            if (!MfdMapInteractions.BlockIconClick() && !MapUiPointer.OverControls() && MapTool.IsClick(leftPickPos, Input.mousePosition) && map.TryGetCursorCoordinates(out GlobalPosition leftWorld))
            {
                if (picking) HandleMapTargetClick(side, leftWorld.x, leftWorld.z);
                else HandleMapFrontSelect(side, leftWorld.x, leftWorld.z);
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
            MapPicker.TryArm(PickOwner, MapPicker.GestureRight, "OFFENSIVE TARGET · CLICK A ZONE ON THE MAP");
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
}
