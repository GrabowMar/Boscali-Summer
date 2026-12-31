using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// STR MFD (3-tab Strategic Sectors &amp; RTS Army Groups Console):
///   0: SECTORS   - Frontline summary, scrollable sectors with bonus/supply/capture, selected sector orders.
///   1: ARMIES    - Live army groups (multi-select), sector order bar + stance, deploy templates, generals roster.
///   2: CONTRACTS - Pilot sortie contracts tied to sectors (usable unseated).
/// </summary>
internal sealed partial class StrMfdPanel : MfdPage
{
    private const int TabSectors = 0;
    private const int TabArmies = 1;
    private const int TabContracts = 2;
    private const int TabCount = 3;
    private const float OrderFeedbackSeconds = 5f;

    private readonly CommandSettings settings;
    private readonly List<AvPart>[] liveParts =
    {
        new List<AvPart>(12),
        new List<AvPart>(12),
        new List<AvPart>(8),
    };
    private readonly AvNote[] offlineNotes = new AvNote[TabCount];
    private readonly List<ulong> appointIds = new List<ulong>(8);
    private readonly List<string> appointNames = new List<string>(8);
    private readonly List<int> selectedGroupScratch = new List<int>(16);

    private RectTransform registeredRoot;
    private StrSeatHeaderBand seatBand;
    private AvControl seatButton;
    private AvControl foldButton;
    private StrHostSeatBand hostBand;

    private int selectedSectorId;
    private bool liveShown = true;
    private string lastOfflineNote = string.Empty;
    private bool lastOrderAccepted = true;
    private string localOrderMessage = string.Empty;
    private string lastSentenceAtOrder = string.Empty;
    private float localOrderUntil;
    private string holderName, holderTitle, holderTip;
    private bool overlayDirty;
    private int lastWarRev = -1;
    private int lastTopoRev = -1;
    private int lastCountersRev = -1;
    private int lastPage = -1;
    private byte lastSide;
    private float nextAppointCheck;
    private byte appointCheckSide;
    private bool appointExpanded;
    private bool lastHostBandShown;
    private float lastHostBandHeight;

    internal StrMfdPanel(CommandSettings config)
        : base(MfdSlots.Str, MfdStrings.Theater.Title, "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Territory, MfdStrings.StrPanel.TabSectors),
            (AvIcon.Tank, MfdStrings.StrPanel.TabArmies),
            (AvIcon.Clipboard, MfdStrings.StrPanel.TabContracts))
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
        CommandOverlayState.CommanderModeChanged -= OnOverlayStateChanged;
        CommandOverlayState.StrSelectionChanged -= OnOverlayStateChanged;
        CommandOverlayState.WarLayersChanged -= OnOverlayStateChanged;
        CommandOverlayState.SetCommanderMode(false);

        if (registeredRoot != null)
        {
            MapControlRects.Unregister(registeredRoot);
            registeredRoot = null;
        }
        if (Console != null)
            Console.PageChanged -= OnPageChanged;

        for (int i = 0; i < TabCount; i++)
        {
            liveParts[i].Clear();
            offlineNotes[i] = null;
        }

        seatBand = null;
        seatButton = null;
        foldButton = null;
        hostBand = null;

        ClearSectorsParts();
        ClearArmiesParts();
        ClearContractsParts();

        selectedSectorId = 0;
        liveShown = true;
        lastOfflineNote = string.Empty;
        localOrderMessage = string.Empty;
        localOrderUntil = 0f;
        overlayDirty = false;
        lastWarRev = lastTopoRev = lastCountersRev = lastPage = -1;
        lastSide = 0;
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
        CommandOverlayState.CommanderModeChanged += OnOverlayStateChanged;
        CommandOverlayState.StrSelectionChanged += OnOverlayStateChanged;
        CommandOverlayState.WarLayersChanged += OnOverlayStateChanged;

        console.SetEyebrow(MfdStrings.Theater.War);
        console.SetTabTip(TabSectors, MfdStrings.StrPanel.TabSectorsTip);
        console.SetTabTip(TabArmies, MfdStrings.StrPanel.TabArmiesTip);
        console.SetTabTip(TabContracts, MfdStrings.StrPanel.TabContractsTip);

        seatButton = AvControl.Make(console.Root, new AvControl.Spec(MfdStrings.Theater.TakeSeat, OnSeatToggleClicked, AvButtonStyle.Quiet));
        seatButton.SingleLine();
        seatButton.Cue = AvUiCue.Engage;

        foldButton = AvControl.Make(console.Root, new AvControl.Spec(string.Empty, OnFoldDrawerClicked, AvButtonStyle.Quiet, AvIcon.Minimize));
        foldButton.Bracket = 0f;
        AvTip.Set(foldButton.Rect, MfdStrings.StrPanel.FoldDrawerTip);

        seatBand = new StrSeatHeaderBand(console.Root, seatButton, foldButton);
        console.HeaderRight(seatBand, 310f);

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
                MinHeight = 24f,
            });
        }

        ComposeSectorsTab(console);
        ComposeArmiesTab(console);
        ComposeContractsTab(console);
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
        if (!Visible) return;

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        if (warUp && side != 0)
        {
            if (!CommandOverlayState.CommanderMode) CommandOverlayState.SetCommanderMode(true);
        }
        else if (CommandOverlayState.CommanderMode)
        {
            CommandOverlayState.SetCommanderMode(false);
        }

        int warRev = warUp ? WarState.Revision : -1;
        int topoRev = warUp ? WarState.TopologyRevision : -1;
        int countersRev = warUp ? WarState.CountersRevision : -1;
        int currentPage = Console != null ? Console.CurrentPage : TabSectors;
        float now = Time.unscaledTime;

        bool feedbackExpired = !string.IsNullOrEmpty(localOrderMessage) && now >= localOrderUntil;
        if (feedbackExpired) localOrderMessage = string.Empty;

        if (overlayDirty || feedbackExpired || warRev != lastWarRev || topoRev != lastTopoRev ||
            countersRev != lastCountersRev || currentPage != lastPage || side != lastSide)
        {
            overlayDirty = false;
            Refresh();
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
            selectedSectorId = 0;
            appointExpanded = false;
            localOrderMessage = string.Empty;
        }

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

        int overlaySector = CommandOverlayState.SelectedSectorId;
        if (overlaySector > 0 && snap.TryGetSector(overlaySector, out _))
        {
            selectedSectorId = overlaySector;
        }
        else if (selectedSectorId <= 0 || !snap.TryGetSector(selectedSectorId, out _))
        {
            selectedSectorId = PickDefaultSector(in snap, side);
            CommandOverlayState.SetSelectedSector(selectedSectorId);
        }

        switch (currentPage)
        {
            case TabSectors:
                RenderSectorsPage(in snap, seat, side, canCommand);
                break;
            case TabArmies:
                RenderArmiesPage(in snap, seat, side, canCommand);
                break;
            case TabContracts:
                RenderContractsPage(in snap, side);
                break;
        }

        if (!MissionProfile.AllowsModule("living-war"))
            Console.Footer.Set("READ-ONLY - LIVING WAR OFF", AvState.Inert);
    }

    private void RenderInactive(bool warUp)
    {
        selectedSectorId = 0;
        CommandOverlayState.SetSelectedSector(0);
        CommandOverlayState.ClearSelectedGroups();
        seatBand.Set(
            warUp ? "NO FACTION" : "OFFLINE",
            AvState.Inert,
            null,
            warUp ? "Join a faction to command its theater." : "Theater war is not active.");
        SetHostBandShown(false);
        ShowLive(false, warUp ? "Join a faction to command its war." : "Theater war not active.");
        Console.Footer.Set(warUp ? "NO FACTION" : "THEATER INACTIVE", AvState.Inert);
    }

    private void BindSeatBand(WarSeatView seat, bool seated)
    {
        if (!MissionProfile.AllowsModule("living-war"))
        {
            seatBand.Set("READ-ONLY", AvState.Inert, null, "Living war is disabled for this mission.");
            return;
        }
        if (IsSingleplayerDirect())
        {
            if (seated)
                seatBand.Set("YOU COMMAND", AvState.Ready, "RELEASE", MfdStrings.StrPanel.HandBackToAiTip, AvUiCue.Release);
            else
                seatBand.Set("AI COMMAND", AvState.Info, seat.LocalCanTake ? "TAKE" : null, MfdStrings.StrPanel.AiAutoTakeTip);
            return;
        }
        if (seat.HasPlayerSeat && !seated)
        {
            if (holderName != seat.HolderName)
            {
                holderName = seat.HolderName;
                holderTitle = string.IsNullOrWhiteSpace(holderName) ? "COMMANDER" : holderName.ToUpperInvariant();
                holderTip = "Seat held by " + holderTitle;
            }
            seatBand.Set(holderTitle, AvState.Caution, null, holderTip);
        }
        else if (seated)
        {
            seatBand.Set(seat.SeatLocked ? "YOU CMD (LOCK)" : "YOU COMMAND", AvState.Ready, "RELEASE", MfdStrings.StrPanel.ReleaseToAiTip, AvUiCue.Release);
        }
        else if (seat.SeatLocked && !seat.CanAppointSeat)
        {
            seatBand.Set("LOCKED", AvState.Caution, null, MfdStrings.StrPanel.SeatLockedTip);
        }
        else
        {
            seatBand.Set("AI COMMAND", AvState.Inert, "TAKE", MfdStrings.StrPanel.TakeSeatTip, style: AvButtonStyle.Primary);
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
        hostBand.Bind(seat, appointExpanded, appointIds, appointNames);
        SetHostBandShown(true);
    }

    private void SetHostBandShown(bool shown)
    {
        if (hostBand == null) return;
        float h = shown ? hostBand.Measure(AvTokens.PanelWidth - 2f * AvGridTokens.Side) : 0f;
        bool changed = shown != lastHostBandShown || Mathf.Abs(h - lastHostBandHeight) > 0.5f;
        hostBand.SetShown(shown);
        lastHostBandShown = shown;
        lastHostBandHeight = h;
        if (changed && Console != null) Console.Relayout();
    }

    private void RefreshFactionPlayers()
    {
        float now = Time.unscaledTime;
        byte side = WarState.LocalSide;
        if (side == appointCheckSide && now < nextAppointCheck) return;
        appointCheckSide = side;
        nextAppointCheck = now + 1.5f;
        appointIds.Clear();
        appointNames.Clear();
        if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq == null) return;
        foreach (Player p in hq.GetPlayers(sortByScore: true))
        {
            if (p == null) continue;
            ulong id = PlayerIdentity.Of(p);
            if (id == PlayerIdentity.None) continue;
            string name = p.GetDisplayName(PlayerNameContext.Other);
            appointIds.Add(id);
            appointNames.Add(string.IsNullOrWhiteSpace(name) ? MfdStrings.StrPanel.PlayerFallback : name.ToUpperInvariant());
        }
    }

    private string ReadOnlyFooter(WarSeatView seat) =>
        seat.HasPlayerSeat ? holderTip : seat.LocalCanTake ? MfdStrings.StrPanel.ReadOnlyUntilCommand : MfdStrings.StrPanel.SeatLockedTip;

    private void SetFooterWithFeedback(string fallback, AvState fallbackState)
    {
        if (Console == null) return;
        if (!string.IsNullOrEmpty(localOrderMessage) && Time.unscaledTime < localOrderUntil)
        {
            bool answered = !GameAccess.IsServer() && !ReferenceEquals(WarState.LastCausalSentence, lastSentenceAtOrder);
            Console.Footer.Set(
                answered ? WarState.LastCausalSentence : localOrderMessage,
                answered ? AvState.Info : lastOrderAccepted ? AvState.Ready : AvState.Caution);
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
            lastSentenceAtOrder = WarState.LastCausalSentence;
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
        WarOrderResult result = !seat.HasPlayerSeat ? WarState.TakeSeat() : seat.LocalCanTake ? WarState.ReleaseSeat() : default;
        if (string.IsNullOrEmpty(result.CausalSentence) && !result.Accepted) return;
        Feedback(result, AvUiCue.Engage);
        Refresh();
    }

    private void OnFoldDrawerClicked()
    {
        AvUiSound.Play(AvUiCue.Press);
        MfdColumnFold.Fold(Screen);
    }

    private void OnHostLockToggled()
    {
        byte side = WarState.LocalSide;
        if (side == 0) return;
        Feedback(WarState.LockSeat(!WarState.GetSeat(side).SeatLocked), AvUiCue.Confirm);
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
        if (appointExpanded) { nextAppointCheck = 0f; RefreshFactionPlayers(); }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void ExecuteAppoint(ulong playerId)
    {
        Feedback(WarState.AppointSeat(playerId), AvUiCue.Confirm);
        appointExpanded = false;
        Refresh();
    }

    private void OnPageChanged(int _) => Refresh();
    private void OnOverlayStateChanged() => overlayDirty = true;

    private void SelectSector(int sectorId, bool focusMap)
    {
        if (sectorId <= 0) return;
        selectedSectorId = sectorId;
        CommandOverlayState.SetSelectedSector(sectorId);
        if (focusMap && WarState.TryGetSector(sectorId, out WarSectorView s))
            CommandOverlayState.MapProjection.Focus(s.CenterX, s.CenterZ);
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void CollectActiveSelectedGroups(in WarSnapshotView snap, byte side, List<int> dest)
    {
        dest.Clear();
        IReadOnlyList<int> sel = CommandOverlayState.SelectedGroupIds;
        WarGroupView[] groups = snap.Groups;
        if (groups == null) return;
        for (int i = 0; i < sel.Count; i++)
        {
            int id = sel[i];
            for (int k = 0; k < groups.Length; k++)
            {
                if (groups[k].Id == id && groups[k].Side == side && groups[k].AliveCount > 0)
                {
                    dest.Add(id);
                    break;
                }
            }
        }
    }

    private static int PickDefaultSector(in WarSnapshotView snap, byte side)
    {
        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        if (sectors == null || sectors.Count == 0) return 0;
        for (int i = 0; i < sectors.Count; i++)
            if (sectors[i].IsContested) return sectors[i].Id;
        for (int i = 0; i < sectors.Count; i++)
            if (sectors[i].Owner == side) return sectors[i].Id;
        return sectors[0].Id;
    }

    private static string SectorName(in WarSnapshotView snap, int sectorId)
    {
        if (sectorId > 0 && snap.TryGetSector(sectorId, out WarSectorView s) && !string.IsNullOrEmpty(s.Name))
            return s.Name.ToUpperInvariant();
        return "SECTOR";
    }

    private static AvIcon ArchetypeIcon(WarSectorArchetype a) => a switch
    {
        WarSectorArchetype.NuclearComplex => AvIcon.Flame,
        WarSectorArchetype.FuelBasin => AvIcon.Fuel,
        WarSectorArchetype.MunitionsDepot => AvIcon.Bomb,
        WarSectorArchetype.ComponentsPlant => AvIcon.Wrench,
        WarSectorArchetype.IndustrialHub => AvIcon.BuildingFactory,
        WarSectorArchetype.AirHub => AvIcon.Plane,
        WarSectorArchetype.LogisticsNexus => AvIcon.Truck,
        WarSectorArchetype.FortifiedGate => AvIcon.ShieldLock,
        _ => AvIcon.Territory,
    };

    private static string ShortBonus(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return string.Empty;
        int sp = tag.IndexOf(' ');
        return sp > 0 ? tag.Substring(0, sp) : tag;
    }

    private static int CountBits(byte mask)
    {
        int n = 0;
        for (int i = 0; i < 8; i++)
            if ((mask & (1 << i)) != 0) n++;
        return n;
    }

    private sealed class StrSeatHeaderBand : AvPart
    {
        private const float FoldW = 28f, Gap = 5f;
        private readonly AvFrame pillFrame;
        private readonly TMP_Text pillText;
        private readonly AvControl button;
        private readonly AvControl foldBtn;
        private (string Status, AvState State, string Action, string Tip) shown;
        private float placedW = -1f;

        public StrSeatHeaderBand(RectTransform parent, AvControl seatBtn, AvControl fold)
        {
            Rect = AvLay.Child(parent, "SeatHeader");
            pillFrame = AvFrame.Add(Rect, "SeatPill", default);
            pillFrame.Radius = 0f;
            pillFrame.Bracket = 0f;
            pillFrame.Stroke = 1f;
            pillText = AvText.Make(pillFrame.rectTransform, "Label", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
            AvLay.Fill(pillText.rectTransform);
            AvText.Fit(pillText, false);

            button = seatBtn;
            foldBtn = fold;
            button.Rect.SetParent(Rect, false);
            foldBtn.Rect.SetParent(Rect, false);
        }

        public void Set(string status, AvState state, string action, string tip,
            AvUiCue cue = AvUiCue.Engage, AvButtonStyle style = AvButtonStyle.Quiet)
        {
            var next = (status, state, action, tip);
            if (shown == next) return;
            shown = next;
            AvBind.Active(button, action != null);
            if (action != null)
            {
                button.Label = action;
                button.SetStyle(style);
                button.Cue = cue;
                AvTip.Set(button.Rect, tip);
            }
            AvTip.Set(pillFrame.rectTransform, action == null ? tip : null);
            AvText.Set(pillText, status ?? string.Empty);
            Color tone = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            pillFrame.Paint(AvInk.Ground.WithAlpha(0.75f), tone.WithAlpha(0.65f));
            pillText.color = tone;
            if (placedW > 0f) Layout(placedW, 30f);
        }

        public override float Measure(float width) => 30f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            Layout(s.W, s.H);
        }

        private void Layout(float w, float h)
        {
            float foldX = Mathf.Max(0f, w - FoldW);
            float btnW = Mathf.Clamp(button.PreferredWidth + 10f, 64f, 126f);
            float btnX = shown.Action != null ? Mathf.Max(0f, foldX - Gap - btnW) : foldX;
            float pillW = Mathf.Clamp(AvText.Width(pillText) + 18f, 76f, Mathf.Max(76f, btnX - Gap));
            float pillX = Mathf.Max(0f, btnX - Gap - pillW);

            AvLay.Place(pillFrame.rectTransform, pillX, (h - 24f) * 0.5f, pillW, 24f);
            AvLay.Place(button.Rect, btnX, (h - 26f) * 0.5f, btnW, 26f);
            AvLay.Place(foldBtn.Rect, foldX, (h - 26f) * 0.5f, FoldW, 26f);
        }

        public override void Restyle()
        {
            button.Restyle();
            foldBtn.Restyle();
            Color tone = shown.State == AvState.Inert ? AvInk.Dim : AvInk.State(shown.State);
            pillFrame.Paint(AvInk.Ground.WithAlpha(0.75f), tone.WithAlpha(0.65f));
            pillText.color = tone;
        }
    }

    private sealed class StrHostSeatBand : AvPart
    {
        private const int MaxCandidates = 4;
        private const float BarH = 30f, CandidateH = 28f, Pad = 6f, Gap = 5f;

        private readonly AvFrame frame;
        private readonly TMP_Text label;
        private readonly AvControl lockBtn, kickBtn, appointBtn;
        private readonly RectTransform[] candRows = new RectTransform[MaxCandidates];
        private readonly TMP_Text[] candNames = new TMP_Text[MaxCandidates];
        private readonly AvControl[] candBtns = new AvControl[MaxCandidates];
        private readonly ulong[] candIds = new ulong[MaxCandidates];
        private int visibleCandidates;
        private bool expanded;
        private float placedW = -1f;

        public StrHostSeatBand(RectTransform parent, Action onToggleLock, Action onKickToAi, Action onToggleAppoint, Action<ulong> onAppointPlayer)
        {
            Rect = AvLay.Child(parent, "HostSeatBand");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            label = AvText.Make(Rect, "HostLabel", AvTextRole.Label, MfdStrings.StrPanel.HostControls, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);

            lockBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.StrPanel.Lock, onToggleLock, AvButtonStyle.Toggle, AvIcon.Lock));
            kickBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.StrPanel.KickToAi, onKickToAi, AvButtonStyle.Quiet, AvIcon.X));
            appointBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.StrPanel.Appoint, onToggleAppoint, AvButtonStyle.Default, AvIcon.UsersGroup));
            lockBtn.SingleLine(); kickBtn.SingleLine(); appointBtn.SingleLine();
            AvTip.Set(lockBtn.Rect, MfdStrings.StrPanel.HostLockTip);
            AvTip.Set(kickBtn.Rect, MfdStrings.StrPanel.HostKickTip);
            AvTip.Set(appointBtn.Rect, MfdStrings.StrPanel.HostAppointTip);

            for (int i = 0; i < MaxCandidates; i++)
            {
                int idx = i;
                RectTransform row = AvLay.Child(Rect, "CandRow" + i.ToString(CultureInfo.InvariantCulture));
                TMP_Text name = AvText.Make(row, "Name", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(name, false);
                AvControl btn = AvControl.Make(row, new AvControl.Spec(MfdStrings.StrPanel.Appoint, () => onAppointPlayer?.Invoke(candIds[idx]), AvButtonStyle.Default));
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
            lockBtn.Label = seat.SeatLocked ? MfdStrings.StrPanel.Unlock : MfdStrings.StrPanel.Lock;
            lockBtn.SetIcon(seat.SeatLocked ? AvIcon.LockOpen : AvIcon.Lock);
            lockBtn.Latched = seat.SeatLocked;

            if (AvBind.Active(kickBtn, seat.HasPlayerSeat) && placedW > 0f) PlaceBar(placedW);
            appointBtn.Latched = showCandidates;

            visibleCandidates = showCandidates && playerIds != null ? Mathf.Min(playerIds.Count, MaxCandidates) : 0;
            for (int i = 0; i < MaxCandidates; i++)
            {
                bool active = i < visibleCandidates;
                AvBind.Active(candRows[i], active);
                if (!active) { candIds[i] = 0UL; continue; }
                ulong pid = playerIds[i];
                candIds[i] = pid;
                bool isHolder = seat.HasPlayerSeat && seat.HolderPlayerId == pid;
                AvText.Set(candNames[i], isHolder ? MfdStrings.StrPanel.CurrentHolder(playerNames[i]) : playerNames[i]);
                AvBind.Active(candBtns[i], !isHolder);
            }
        }

        public override float Measure(float width) =>
            !expanded || visibleCandidates == 0 ? BarH + 4f : BarH + 6f + visibleCandidates * (CandidateH + 2f) + 4f;

        private void PlaceBar(float width)
        {
            float btnH = 24f, yBtn = (BarH - btnH) * 0.5f + 2f;
            float wLock = Mathf.Clamp(lockBtn.PreferredWidth + 10f, 80f, 112f);
            float wKick = Mathf.Clamp(kickBtn.PreferredWidth + 10f, 92f, 128f);
            float wApp = Mathf.Clamp(appointBtn.PreferredWidth + 10f, 88f, 120f);
            float rightX = width - Pad;

            AvLay.Place(appointBtn.Rect, rightX - wApp, yBtn, wApp, btnH);
            rightX -= wApp + Gap;
            if (kickBtn.gameObject.activeSelf)
            {
                AvLay.Place(kickBtn.Rect, rightX - wKick, yBtn, wKick, btnH);
                rightX -= wKick + Gap;
            }
            AvLay.Place(lockBtn.Rect, rightX - wLock, yBtn, wLock, btnH);
            rightX -= wLock + Gap;
            AvLay.Place(label.rectTransform, Pad, 2f, Mathf.Max(40f, rightX - Pad), BarH);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            PlaceBar(s.W);
            float cy = BarH + 4f;
            for (int i = 0; i < visibleCandidates; i++)
            {
                float cw = s.W - 2f * Pad, bw = 84f;
                AvLay.Place(candRows[i], Pad, cy, cw, CandidateH);
                AvLay.Place(candNames[i].rectTransform, 4f, 0f, Mathf.Max(40f, cw - bw - 10f), CandidateH);
                AvLay.Place(candBtns[i].Rect, cw - bw, 2f, bw, CandidateH - 4f);
                cy += CandidateH + 2f;
            }
        }

        public override void Restyle()
        {
            AvRowChrome.Flat(frame);
            label.color = AvInk.Dim;
            lockBtn.Restyle(); kickBtn.Restyle(); appointBtn.Restyle();
            for (int i = 0; i < MaxCandidates; i++)
            {
                candNames[i].color = AvInk.Ink;
                candBtns[i].Restyle();
            }
        }
    }
}
