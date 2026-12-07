using System;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabOrders = 0;
    private const int TabOps = 1;
    private const int TabCommand = 2;
    private const int TabCard = 3;
    private const int ChoiceCapacity = 4;
    private const int DoctrineCount = 3;
    private const int CardChoiceCapacity = 3;
    private const float CausalDisplaySeconds = 9f;
    private const string PickOwner = "boscali.str.target";
    private const string OpsPickOwner = "boscali.str.ops";

    private static readonly WarDoctrine[] DoctrineOrder =
    {
        WarDoctrine.TotalWar,
        WarDoctrine.Fortress,
        WarDoctrine.ShadowWar,
    };

    private static readonly string[] DoctrineEffects =
    {
        "2 concurrent offensives · High-tempo push",
        "2x trench speed · +35% front defense",
        "-30% OPS pool cost · Covert posture",
    };

    private readonly CommandSettings settings;
    private readonly StrGeneralSeatScratch scratch = new StrGeneralSeatScratch();
    private readonly StrOpsMapHighlight opsHighlight = new StrOpsMapHighlight();
    private readonly Action[] slotActions = new Action[ChoiceCapacity];
    private readonly Action[] opsSlotActions = new Action[ChoiceCapacity];
    private readonly Action[] cardChoiceActions = new Action[CardChoiceCapacity];

    private RectTransform registeredRoot;
    private AvChip[] headerChips;
    private AvRow seatRow;
    private AvControl seatButton;
    private AvControl appointButton;

    // ORDERS tab
    private AvStatRow ordersStats;
    private AvNote planNote;
    private AvCard ordersCard;
    private AvKeyHeader actionHeader;
    private readonly AvButtons[] choiceBars = new AvButtons[ChoiceCapacity];
    private AvButtons airAssaultBar;
    private AvNote previewNote;
    private AvButtons confirmBar;
    private AvButtons contextualOpsBar;
    private AvCard ordersSitrepCard;
    private AvTable<StrFrontSitrepRow> frontTable;

    // OPS tab
    private AvStatRow opsStats;
    private AvNote opsPlanNote;
    private AvCard opsCard;
    private AvKeyHeader opsHeader;
    private readonly AvButtons[] opsChoiceBars = new AvButtons[ChoiceCapacity];
    private AvNote opsPreviewNote;
    private AvButtons opsConfirmBar;
    private AvCard opsAssetsCard;
    private AvTable<StrOpsSiteRow> opsSiteTable;
    private AvCard opsTargetCard;
    private AvKeyValueRow opsTargetControlRow;
    private AvKeyValueRow opsTargetSupplyRow;

    // COMMAND tab
    private AvStatRow cmdStats;
    private AvCard cmdCard;
    private AvKeyHeader cmdHeader;
    private AvRow cmdCardRow;
    private AvButtons cmdActionBar;
    private AvCard docCard;
    private AvSection docSection;
    private readonly AvRow[] docRows = new AvRow[DoctrineCount];
    private readonly AvControl[] docButtons = new AvControl[DoctrineCount];
    private AvNote cmdNote;

    // CARD tab
    private AvStatRow cardStats;
    private StrCardBanner cardBanner;
    private readonly AvButtons[] cardChoiceBars = new AvButtons[CardChoiceCapacity];
    private AvNote cardNote;
    private AvCard cardBriefCard;
    private AvKeyValueRow cardBriefControlRow;
    private AvKeyValueRow cardBriefDoctrineRow;
    private AvKeyValueRow cardBriefContractsRow;
    private AvTable<WarEffectView> cardEffectsTable;

    private SeatStep step = SeatStep.Verbs;
    private WarVerbKind activeVerb;
    private int selectedFrontId;
    private int selectedRegimentId;
    private int selectedDestFrontId;
    private int selectedZoneId;
    private bool airAssault;
    private WarPosture? stagedPosture;
    private WarAggressiveness? stagedAggressiveness;
    private WarOrder stagedOrder;
    private WarOrderPreview stagedPreview;
    private int pageOffset;

    private OpsStep opsStep = OpsStep.PickZone;
    private int selectedOpsZoneId;
    private bool opsEnteredFromOrders;
    private bool hasStagedOps;
    private WarOpsActionId stagedOpsActionId;
    private WarOpsActionChoice stagedOpsChoice;
    private int opsPageOffset;

    private bool lastOrderAccepted = true;
    private bool wasVisible;
    private int lastWarRev = -1;
    private int lastPreviewRev = -1;
    private int lastOpsRev = -1;
    private int lastPage = -1;
    private byte lastSide;
    private string lastCausal = string.Empty;
    private float nextPeriodicRefresh;
    private float nextAppointCheck;
    private byte appointCheckSide;
    private bool cachedManyPlayers;
    private bool wasPickerBusy;

    private bool rightPickDown;
    private Vector2 rightPickPos;
    private bool leftPickDown;
    private Vector2 leftPickPos;

    internal StrMfdPanel(CommandSettings config, IStrHub strHub)
        : base(MfdSlots.Str, "THEATER", "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Crosshair, "ORDERS"),
            (AvIcon.Radar2, "OPS"),
            (AvIcon.Crown, "COMMAND"),
            (AvIcon.AlertTriangle, "CARD"))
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
        DisarmOpsPicker();
        opsHighlight.Dispose();
        WarState.ClearActivePreview();

        headerChips = null;
        seatRow = null;
        seatButton = null;
        appointButton = null;

        ordersStats = null;
        planNote = null;
        ordersCard = null;
        actionHeader = null;
        for (int i = 0; i < choiceBars.Length; i++) choiceBars[i] = null;
        airAssaultBar = null;
        previewNote = null;
        confirmBar = null;
        contextualOpsBar = null;
        ordersSitrepCard = null;
        frontTable = null;

        opsStats = null;
        opsPlanNote = null;
        opsCard = null;
        opsHeader = null;
        for (int i = 0; i < opsChoiceBars.Length; i++) opsChoiceBars[i] = null;
        opsPreviewNote = null;
        opsConfirmBar = null;
        opsAssetsCard = null;
        opsSiteTable = null;
        opsTargetCard = null;
        opsTargetControlRow = null;
        opsTargetSupplyRow = null;

        cmdStats = null;
        cmdCard = null;
        cmdHeader = null;
        cmdCardRow = null;
        cmdActionBar = null;
        docCard = null;
        docSection = null;
        for (int i = 0; i < docRows.Length; i++) { docRows[i] = null; docButtons[i] = null; }
        cmdNote = null;

        cardStats = null;
        cardBanner = null;
        for (int i = 0; i < cardChoiceBars.Length; i++) cardChoiceBars[i] = null;
        cardNote = null;
        cardBriefCard = null;
        cardBriefControlRow = null;
        cardBriefDoctrineRow = null;
        cardBriefContractsRow = null;
        cardEffectsTable = null;

        ResetDraftState();
        ResetOpsDraft();
        wasVisible = false;
        lastWarRev = lastPreviewRev = lastOpsRev = lastPage = -1;
        lastSide = 0;
        lastCausal = string.Empty;
        nextPeriodicRefresh = 0f;
        nextAppointCheck = 0f;
        appointCheckSide = 0;
        cachedManyPlayers = false;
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
        seatRow.Help = "Command seat: AI General commands by default. Take seat to issue direct orders.";
        seatButton = seatRow.AddTrailing(new AvControl.Spec("TAKE SEAT", OnSeatToggleClicked, AvButtonStyle.Primary));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;
        appointButton = seatRow.AddTrailing(new AvControl.Spec("APPOINT", OnAppointMenuClicked, AvButtonStyle.Quiet));
        appointButton.SingleLine();
        appointButton.Help = "Assign command seat to a teammate or return to AI.";
        console.HeaderBand(seatRow);

        headerChips = console.Chips(3);

        ComposeOrdersTab(console);
        ComposeOpsTab(console);
        ComposeCommandTab(console);
        ComposeCardTab(console);
    }

    protected override void Tick()
    {
        bool visible = Visible;
        if (wasVisible && !visible)
        {
            wasVisible = false;
            DisarmTargetPicker();
            DisarmOpsPicker();
            opsHighlight.Hide();
            WarState.ClearActivePreview();
            ResetDraftState();
            ResetOpsDraft();
            return;
        }
        if (!visible) return;
        wasVisible = true;

        TickMapInteractions();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int warRev = warUp ? WarState.Revision : -1;
        int previewRev = WarState.PreviewRevision;
        int opsRev = warUp ? WarState.OpsRevision : -1;
        int currentPage = Console != null ? Console.CurrentPage : TabOrders;
        string causal = WarState.LastCausalSentence;
        bool pickerBusy = MapPicker.IsBusy;
        float now = Time.unscaledTime;

        SyncOpsMapHighlight(warUp, side, currentPage);

        bool dirty = warRev != lastWarRev ||
                     previewRev != lastPreviewRev ||
                     opsRev != lastOpsRev ||
                     currentPage != lastPage ||
                     side != lastSide ||
                     !string.Equals(causal, lastCausal, StringComparison.Ordinal) ||
                     pickerBusy != wasPickerBusy ||
                     now >= nextPeriodicRefresh;

        if (!dirty) return;

        nextPeriodicRefresh = now + 0.35f;
        if (warRev != lastWarRev && HasStagedOrder())
            RecomputeStagedPreview();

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
        lastOpsRev = warUp ? WarState.OpsRevision : -1;
        lastPage = currentPage;
        lastCausal = WarState.LastCausalSentence;
        wasPickerBusy = MapPicker.IsBusy;

        if (!warUp || side == 0)
        {
            RenderInactive(warUp);
            return;
        }

        WarSnapshotView snap = WarState.Snapshot;
        WarSeatView seat = WarState.GetSeat(side);
        bool localSeated = seat.HasPlayerSeat && seat.LocalCanTake;
        bool canAppoint = seat.CanAppointSeat && ShouldShowAppoint(seat);

        BindSeatRow(seat, localSeated, canAppoint);
        BindHeaderChips(in snap, side);

        StrGeneralSeatModel.CollectSideFronts(in snap, side, scratch.Fronts);
        StrGeneralSeatModel.CollectSideRegiments(in snap, side, scratch.Regiments);
        if (selectedFrontId == 0 || !ContainsFront(scratch.Fronts, selectedFrontId))
            selectedFrontId = StrGeneralSeatModel.PickDefaultFrontId(in snap, side, selectedFrontId);

        if (currentPage == TabOps)
        {
            DisarmTargetPicker();
            RenderOpsPage(in snap, side);
            SyncOpsMapHighlight(warUp, side, currentPage);
            return;
        }

        DisarmOpsPicker();
        opsHighlight.Hide();

        if (currentPage == TabCommand)
        {
            DisarmTargetPicker();
            RenderCommandPage(in snap, side);
            return;
        }

        if (currentPage == TabCard)
        {
            DisarmTargetPicker();
            RenderCardPage(in snap, side);
            return;
        }

        RenderOrdersPage(in snap, seat, side, localSeated);
    }

    private void RenderInactive(bool warUp)
    {
        DisarmTargetPicker();
        DisarmOpsPicker();
        opsHighlight.Hide();
        WarState.ClearActivePreview();
        seatRow.Set(warUp ? "NO FACTION" : "WAR SPINE OFF", warUp ? "Join a faction to command" : "Strategic theater offline", string.Empty, AvState.Inert);
        seatButton.Label = "TAKE SEAT";
        seatButton.Interactable = false;
        seatButton.SetStyle(AvButtonStyle.Default);
        AvBind.Active(appointButton.Rect, false);

        if (headerChips != null && headerChips.Length >= 3)
        {
            headerChips[0].Set("MOMENTUM --", AvState.Inert);
            headerChips[1].Set("POOL --", AvState.Inert);
            headerChips[2].Set("THEATER OFF", AvState.Inert);
        }

        string offMsg = warUp ? "Select a faction to command" : "Theater war not active";
        ordersStats.Set(0, "0 LINE", "OFF", AvState.Inert, 0f);
        ordersStats.Set(1, "0 REG", "--", AvState.Inert, 0f);
        ordersStats.Set(2, "--", "STANDBY", AvState.Inert, 0f);
        planNote.Set(offMsg, AvState.Inert);
        actionHeader.SetTitle("ORDERS");
        actionHeader.SetCaption(string.Empty);
        actionHeader[0].Interactable = false;
        for (int i = 0; i < ChoiceCapacity; i++) SetSlotHidden(i);
        airAssaultBar.SetShown(false);
        previewNote.Set(string.Empty);
        confirmBar.SetShown(false);
        contextualOpsBar.SetShown(false);
        ordersSitrepCard.SetShown(true);
        frontTable.SetItems(Array.Empty<StrFrontSitrepRow>(), 0);

        opsStats.Set(0, "--", "OFF", AvState.Inert);
        opsStats.Set(1, "0 / 0", "NONE", AvState.Inert, 0f);
        opsStats.Set(2, "0 LIVE", "STANDBY", AvState.Inert);
        opsPlanNote.Set(offMsg, AvState.Inert);
        opsHeader.SetTitle("OPS");
        opsHeader.SetCaption(string.Empty);
        opsHeader[0].Interactable = false;
        for (int i = 0; i < ChoiceCapacity; i++) SetOpsSlotHidden(i);
        opsPreviewNote.Set(string.Empty);
        opsConfirmBar.SetShown(false);
        opsAssetsCard.SetShown(true);
        opsSiteTable.SetItems(Array.Empty<StrOpsSiteRow>(), 0);
        opsTargetCard.SetShown(false);

        cmdStats.Set(0, "--", "OFF", AvState.Inert, 0f);
        cmdStats.Set(1, "100%", "STANDARD", AvState.Inert);
        cmdStats.Set(2, "NONE", "UNSET", AvState.Inert);
        cmdHeader.SetTitle("FRONT COMMANDER");
        cmdHeader.SetCaption("NO FRONT");
        cmdHeader[0].Interactable = false;
        cmdCardRow.Set("THEATER INACTIVE", offMsg, string.Empty, AvState.Inert);
        cmdActionBar.Controls[0].Interactable = false;
        cmdActionBar.Controls[1].Interactable = false;

        cardStats.Set(0, "--", "OFF", AvState.Inert, 0f);
        cardStats.Set(1, "CLEAR", "STANDBY", AvState.Inert);
        cardStats.Set(2, "NONE", "QUIET", AvState.Inert);
        cardBanner.Bind(string.Empty, "THEATER OFFLINE", offMsg, string.Empty, AvState.Inert, AvIcon.Shield);
        for (int i = 0; i < CardChoiceCapacity; i++) cardChoiceBars[i].SetShown(false);
        cardNote.Set(offMsg, AvState.Inert);
        cardBriefCard.SetShown(false);

        Console.Footer.Set(warUp ? "JOIN A FACTION TO COMMAND" : "THEATER INACTIVE", AvState.Inert);
    }

    private void BindHeaderChips(in WarSnapshotView snap, byte side)
    {
        if (headerChips == null || headerChips.Length < 3) return;
        float share = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        int pct = Mathf.RoundToInt(share * 100f);
        AvState momState = pct >= 55 ? AvState.Ready : pct <= 45 ? AvState.Caution : AvState.Info;
        headerChips[0].Set("MOMENTUM " + pct.ToString(CultureInfo.InvariantCulture) + "%", momState);

        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            int bal = Mathf.RoundToInt(pool.Balance);
            int inc = Mathf.RoundToInt(pool.IncomePerMin);
            AvState poolState = bal >= 40 ? AvState.Ready : bal > 0 ? AvState.Info : AvState.Caution;
            headerChips[1].Set(
                "POOL " + bal.ToString(CultureInfo.InvariantCulture) + " +" + inc.ToString(CultureInfo.InvariantCulture) + "/M",
                poolState);
        }
        else
        {
            headerChips[1].Set("POOL --", AvState.Inert);
        }

        WarDoctrine doc = WarState.GetDoctrine(side);
        WarCabinetCardView card = WarState.GetCabinetCard(side);
        WarWorldEventView ev = snap.ActiveWorldEvent;
        if (card.Valid && card.ChosenIndex < 0)
            headerChips[2].Set("CARD PENDING", AvState.Caution);
        else if (ev.Active)
            headerChips[2].Set("EVENT LIVE", AvState.Info);
        else if (doc != WarDoctrine.None)
            headerChips[2].Set(StrGeneralSeatModel.DoctrineLabel(doc), AvState.Ready);
        else
            headerChips[2].Set("CABINET CLEAR", AvState.Inert);
    }

    private void BindSeatRow(WarSeatView seat, bool localSeated, bool canAppoint)
    {
        if (!seat.HasPlayerSeat)
        {
            seatRow.Set("AI GENERAL", "Automated theater command", string.Empty, AvState.Inert);
            seatButton.Label = "TAKE SEAT";
            seatButton.SetStyle(AvButtonStyle.Primary);
            seatButton.Cue = AvUiCue.Engage;
            seatButton.Interactable = true;
            seatButton.Help = "Take command from the AI general.";
        }
        else if (localSeated)
        {
            seatRow.Set("YOU IN COMMAND", "Direct theater authority", string.Empty, AvState.Ready);
            seatButton.Label = "RELEASE SEAT";
            seatButton.SetStyle(AvButtonStyle.Default);
            seatButton.Cue = AvUiCue.Release;
            seatButton.Interactable = true;
            seatButton.Help = "Release seat so the AI general resumes.";
        }
        else
        {
            string holder = string.IsNullOrWhiteSpace(seat.HolderName) ? "COMMANDER" : seat.HolderName.ToUpperInvariant();
            seatRow.Set(holder, "Allied commander seated", "HELD", AvState.Caution);
            seatButton.Label = "HELD";
            seatButton.SetStyle(AvButtonStyle.Quiet);
            seatButton.Interactable = false;
            seatButton.Help = "Command seat held by another player.";
        }

        AvBind.Active(appointButton.Rect, canAppoint);
        appointButton.Interactable = canAppoint;
    }

    private void BindPlanStrip(AvNote note, in WarSnapshotView snap, byte side, string fallback)
    {
        float gameTime = WarState.GameTime;
        bool showCausal = !string.IsNullOrEmpty(WarState.LastCausalSentence) &&
                          WarState.LastCausalTime >= 0f &&
                          (gameTime - WarState.LastCausalTime) <= CausalDisplaySeconds;

        if (showCausal)
        {
            note.Set(WarState.LastCausalSentence, lastOrderAccepted ? AvState.Ready : AvState.Caution);
            return;
        }

        string plan = StrGeneralSeatModel.FindActivePlanSentence(in snap, side);
        note.Set(string.IsNullOrEmpty(plan) ? fallback : plan, AvState.Info);
    }

    private void RenderPagedList(
        int totalCount,
        Func<int, (string label, AvIcon icon, bool latched, bool armed, bool enabled, string help, Action click)> bind) =>
        RenderPagedSlots(choiceBars, slotActions, ref pageOffset, "StrChoice.", "NONE AVAILABLE", "Nothing available here.", totalCount, bind);

    private void RenderPagedSlots(
        AvButtons[] bars, Action[] actions, ref int offset, string namePrefix, string emptyLabel, string emptyHelp, int totalCount,
        Func<int, (string label, AvIcon icon, bool latched, bool armed, bool enabled, string help, Action click)> bind)
    {
        if (totalCount <= 0)
        {
            SetSlotOn(bars, actions, namePrefix, 0, emptyLabel, AvIcon.AlertCircle, AvButtonStyle.Quiet, false, false, false, emptyHelp, null);
            for (int i = 1; i < ChoiceCapacity; i++) SetSlotHiddenOn(bars, actions, i);
            return;
        }

        if (totalCount <= ChoiceCapacity)
        {
            offset = 0;
            for (int i = 0; i < ChoiceCapacity; i++)
            {
                if (i < totalCount)
                {
                    var item = bind(i);
                    SetSlotOn(bars, actions, namePrefix, i, item.label, item.icon, AvButtonStyle.Default, item.enabled, item.latched, item.armed, item.help, item.click);
                }
                else SetSlotHiddenOn(bars, actions, i);
            }
            return;
        }

        const int perPage = ChoiceCapacity - 1;
        int pages = (totalCount + perPage - 1) / perPage;
        if (offset >= pages) offset = 0;
        int start = offset * perPage;
        for (int i = 0; i < perPage; i++)
        {
            int idx = start + i;
            if (idx < totalCount)
            {
                var item = bind(idx);
                SetSlotOn(bars, actions, namePrefix, i, item.label, item.icon, AvButtonStyle.Default, item.enabled, item.latched, item.armed, item.help, item.click);
            }
            else SetSlotHiddenOn(bars, actions, i);
        }

        bool isOps = ReferenceEquals(bars, opsChoiceBars);
        SetSlotOn(bars, actions, namePrefix, ChoiceCapacity - 1, "MORE · " + (offset + 1) + "/" + pages, AvIcon.ChevronRight,
            AvButtonStyle.Quiet, true, false, false, "Show next choices.", () =>
            {
                if (isOps) opsPageOffset = (opsPageOffset + 1) % pages;
                else pageOffset = (pageOffset + 1) % pages;
                Refresh();
            });
    }

    private void SetSlot(int slot, string label, AvIcon icon, AvButtonStyle style, bool enabled, bool latched, bool armed, string help, Action onClick) =>
        SetSlotOn(choiceBars, slotActions, "StrChoice.", slot, label, icon, style, enabled, latched, armed, help, onClick);

    private void SetSlotHidden(int slot) => SetSlotHiddenOn(choiceBars, slotActions, slot);
    private void SetOpsSlotHidden(int slot) => SetSlotHiddenOn(opsChoiceBars, opsSlotActions, slot);

    private static void SetSlotOn(
        AvButtons[] bars, Action[] actions, string namePrefix, int slot, string label, AvIcon icon, AvButtonStyle style,
        bool enabled, bool latched, bool armed, string help, Action onClick)
    {
        AvButtons bar = bars[slot];
        if (bar == null) return;
        bar.SetShown(true);
        AvControl ctrl = bar.Controls[0];
        ctrl.Rect.name = namePrefix + label;
        ctrl.Label = label;
        ctrl.SetIcon(icon);
        ctrl.SetStyle(style);
        ctrl.Interactable = enabled;
        ctrl.Latched = latched;
        ctrl.Armed = armed;
        if (ctrl.Help != help) ctrl.Help = help;
        actions[slot] = onClick;
    }

    private static void SetSlotHiddenOn(AvButtons[] bars, Action[] actions, int slot)
    {
        AvButtons bar = bars[slot];
        if (bar != null) bar.SetShown(false);
        actions[slot] = null;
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

        lastOrderAccepted = result.Accepted;
        if (!string.IsNullOrEmpty(result.CausalSentence))
            WarState.RecordCausalFeedback(result.CausalSentence, WarState.GameTime);
        AvUiSound.Play(result.Accepted ? AvUiCue.Engage : AvUiCue.Caution);

        if (!result.Accepted || !WarState.GetSeat(side).HasPlayerSeat)
        {
            DisarmTargetPicker();
            WarState.ClearActivePreview();
            ResetDraftState();
        }
        Refresh();
    }

    private void OnAppointMenuClicked()
    {
        ClearStaged();
        pageOffset = 0;
        step = step == SeatStep.Appoint ? SeatStep.Verbs : SeatStep.Appoint;
        if (Console != null && Console.CurrentPage != TabOrders)
        {
            if (TabBar != null) TabBar.Select(TabOrders);
            else Console.SetPage(TabOrders);
        }
        Refresh();
    }

    private void ExecuteAppoint(ulong playerId)
    {
        WarOrderResult result = WarState.AppointSeat(playerId);
        lastOrderAccepted = result.Accepted;
        if (!string.IsNullOrEmpty(result.CausalSentence))
            WarState.RecordCausalFeedback(result.CausalSentence, WarState.GameTime);
        AvUiSound.Play(result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        ResetDraftState();
        Refresh();
    }

    private void OnPageChanged(int index)
    {
        if (index == TabOps)
        {
            DisarmTargetPicker();
            if (selectedOpsZoneId == 0 && step == SeatStep.PickTarget && selectedZoneId != 0)
            {
                byte side = WarState.LocalSide;
                WarSnapshotView snap = WarState.Snapshot;
                if (side != 0 && StrGeneralSeatModel.TryFindZoneById(in snap, selectedZoneId, out WarZoneView z))
                {
                    opsEnteredFromOrders = true;
                    SelectOpsZone(side, in z);
                    return;
                }
            }
        }
        else
        {
            DisarmOpsPicker();
            opsHighlight.Hide();
        }
        Refresh();
    }

    private void TickMapInteractions()
    {
        if (!WarState.Available) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;

        int currentPage = Console != null ? Console.CurrentPage : TabOrders;
        bool inOps = currentPage == TabOps;
        bool wantsPick = inOps || currentPage == TabCommand ||
                         (currentPage == TabOrders && (step == SeatStep.PickTarget || step == SeatStep.PickFront || step == SeatStep.PickDestFront || step == SeatStep.Verbs));
        if (!wantsPick) { rightPickDown = leftPickDown = false; return; }

        if (MapTool.CancelPressed())
        {
            if (inOps) { OnOpsBackClicked(); return; }
            if (currentPage == TabOrders && (step == SeatStep.PickTarget || step == SeatStep.PickFront || step == SeatStep.PickDestFront))
            { OnBackClicked(); return; }
        }

        if (MapPicker.IsBusy && !MapPicker.IsOwner(PickOwner) && !MapPicker.IsOwner(OpsPickOwner))
        {
            rightPickDown = leftPickDown = false;
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return;

        bool rightArmed = (currentPage == TabOrders && step == SeatStep.PickTarget && MapPicker.IsOwner(PickOwner)) ||
                          (inOps && MapPicker.IsOwner(OpsPickOwner));
        if (rightArmed)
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
                    if (inOps) HandleMapOpsZoneClick(side, rightWorld.x, rightWorld.z, requireActions: false);
                    else HandleMapTargetClick(side, rightWorld.x, rightWorld.z);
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
                if (inOps) HandleMapOpsZoneClick(side, leftWorld.x, leftWorld.z, requireActions: false);
                else if (currentPage == TabCommand) HandleMapFrontSelect(side, leftWorld.x, leftWorld.z);
                else if (step == SeatStep.PickTarget) HandleMapTargetClick(side, leftWorld.x, leftWorld.z);
                else if (step == SeatStep.PickFront || step == SeatStep.PickDestFront) HandleMapFrontClick(side, leftWorld.x, leftWorld.z);
                else if (step == SeatStep.Verbs) HandleMapOpsZoneClick(side, leftWorld.x, leftWorld.z, requireActions: true);
            }
        }
    }

    private WarFrontView FindFront(int frontId)
    {
        for (int i = 0; i < scratch.Fronts.Count; i++)
            if (scratch.Fronts[i].Id == frontId) return scratch.Fronts[i];
        return default;
    }

    private static bool ContainsFront(System.Collections.Generic.List<WarFrontView> list, int frontId)
    {
        for (int i = 0; i < list.Count; i++) if (list[i].Id == frontId) return true;
        return false;
    }

    private bool ShouldShowAppoint(WarSeatView seat)
    {
        if (seat.HasPlayerSeat && !seat.LocalCanTake) return true;
        float now = Time.unscaledTime;
        byte side = WarState.LocalSide;
        if (side != appointCheckSide || now >= nextAppointCheck)
        {
            appointCheckSide = side;
            nextAppointCheck = now + 1.5f;
            CollectFactionPlayers();
            cachedManyPlayers = scratch.PlayerIds.Count > 1;
        }
        return cachedManyPlayers;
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
