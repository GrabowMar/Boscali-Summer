using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the stock page rebuild that holds the Faction page: Economy with donations, Politics with morale and focus
/// choices, and War effort with losses, airbases and players.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    // FAC MFD: ECONOMY (macro sparklines, nerd ledger, pinned donate bar), POLITICS (morale, every modifier in force with the live event, focus lanes),
    // WAR EFFORT (value, losses, scrollable order of battle, airbases and players).
    private sealed partial class FactionPresenter : Presenter
    {
        private enum InfoMode { Airbases, Players }

        private const int PageEconomy = 0, PagePolitics = 1;
        private const float DonateCooldownSeconds = 60f;

        private static readonly string[] ClassLabels =
        {
            MfdStrings.Faction.Buildings,
            MfdStrings.Faction.Vehicles,
            MfdStrings.Faction.Ships,
            MfdStrings.Faction.Aircraft,
        };

        private readonly InfoPanel_Faction source, otherSource;
        private readonly List<UnitDefinition> definitions = new List<UnitDefinition>();
        private readonly List<UnitDefinition> shownDefinitions = new List<UnitDefinition>(48);
        private readonly int[] shownLive = { -2, -2, -2, -2 };
        private readonly List<string> infoRows = new List<string>(), infoSubs = new List<string>();
        private readonly List<Sprite> infoIcons = new List<Sprite>();

        private FactionSelectorPart factionSelector;

        // Page 0: Economy
        private FactionEconomyUi.MacroSparklineDeck economyMacro;
        private FactionEconomyUi.EconomyNerdLedger economyLedger;
        private FactionEconomyUi.EconomyBottomActionBar economyBottomBar;
        private float donateReadyAt = float.NaN;
        private float nextDonatePoll;
        private float nextEconomyBind;
        private int donateEpoch;
        private string economyNotice = "";
        private float economyNoticeUntil;

        // Page 1: Politics
        private FactionPoliticsUi.MoraleStrip politicsMorale;
        private FactionPoliticsUi.NationBoard politicsBoard;
        private readonly List<NationModifier> nationRows = new List<NationModifier>(12);
        private readonly List<NationModifierTerm> nationTerms = new List<NationModifierTerm>(32);
        private FactionPoliticsUi.FocusLanes politicsLanes;
        private FactionPoliticsUi.FocusInspector politicsInspector;
        private int selectedFocusId;
        private bool focusPicked;
        private byte observedPoliticsSide;
        private string politicsNotice = "";
        private float politicsNoticeUntil;

        // Page 2: War Effort
        private FactionHeaderPart factionHeader;
        private FactionEffortKpiDeck effortStats;
        private AvControl[] definitionTabs;
        private AvNote definitionSummary, directorySummary;
        private ScrollUnitListPart definitionScroll;
        private AvSegmented infoTabs;
        private ScrollDirectoryPart directoryScroll;

        private int selectedFaction, selectedPage, definitionGroup, definitionSignature, mutedZeroGen = -1;
        private string mutedZeroText = "0";
        private bool definitionsLoaded, definitionsDirty = true, emptyApplied;
        private float slowNext;
        private InfoMode infoMode;
        private MissionStatsTracker sortStats;
        private Comparison<UnitDefinition> definitionOrder;
        private FactionHQ observedHq;

        public FactionPresenter(MFDScreen screen, InfoPanel_Faction source,
                                InfoPanel_Faction otherSource, VanillaMfdPanelId id)
            : base(screen, id)
        {
            this.source = source;
            this.otherSource = otherSource;
        }

        protected override (AvIcon Icon, string Label)[] TabItems { get; } =
        {
            (AvIcon.BuildingFactory, MfdStrings.Chrome.FacTabEconomy),
            (AvIcon.Flag, MfdStrings.Chrome.FacTabPolitics),
            (AvIcon.Swords, MfdStrings.Chrome.FacTabWarEffort),
        };

        protected override void BuildContent()
        {
            Console.SetTabTip(0, MfdStrings.Chrome.FacTipEconomy);
            Console.SetTabTip(1, MfdStrings.Chrome.FacTipPolitics);
            Console.SetTabTip(2, MfdStrings.Chrome.FacTipWarEffort);
            factionSelector = new FactionSelectorPart(Console.Root, SelectFaction);
            Console.HeaderRight(factionSelector, 200f);

            BuildEconomyPage(CreatePage());
            BuildPoliticsPage(CreatePage());
            BuildWarEffortPage(CreatePage());
            SelectDefinitions(0);
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            slowNext = 0f;
            nextEconomyBind = 0f;
            RequestRefresh();
        }

        public override void OnParked()
        {
            ResetDonatePoll();
        }

        protected override void RefreshContent()
        {
            RefreshFactionSelector();
            InfoPanel_Faction selected = selectedFaction == 0 ? source : otherSource;
            FactionHQ hq = selected == null ? null : selected.factionHQ;
            if (hq != observedHq)
            {
                ResetDonatePoll();
                observedHq = hq;
                definitionsDirty = true;
                slowNext = 0f;
                focusPicked = false;
                observedPoliticsSide = 0;
            }
            if (hq == null)
            {
                if (!emptyApplied) ApplyNoHq();
                return;
            }
            emptyApplied = false;

            // War effort directory walks whole lists, so throttle slow paths to 1 Hz.
            float now = Time.unscaledTime;
            bool slow = now >= slowNext;
            if (slow) slowNext = now + 1f;

            if (selectedPage == PageEconomy) RefreshEconomy(hq);
            else if (selectedPage == PagePolitics) RefreshPolitics(hq);
            else RefreshWarEffort(hq, slow);
            RefreshSegments();
        }

        private void ApplyNoHq()
        {
            emptyApplied = true;
            economyMacro.Bind(null, default, false);
            economyLedger.Bind(default, default, false);
            economyBottomBar.Bind(selectedFaction == 0, false, 0f, 0);

            politicsMorale.Bind(null, false, 0f);
            politicsBoard.SetShown(false);
            politicsLanes.Bind(default, 0);
            politicsInspector.SetShown(false);

            factionHeader.Set(MfdStrings.Faction.NoReturnFromFactionHq, "", ownSide: selectedFaction == 0);
            factionHeader.SetLogo(null);
            for (int i = 0; i < 3; i++) effortStats.Set(i, "—", null, AvState.Inert, 0f);
            shownDefinitions.Clear();
            definitionSummary.Set(MfdStrings.Faction.StatisticsUnavailable(ClassLabels[definitionGroup]));
            definitionScroll.SetItems(shownDefinitions);
            SetForceTotals(null);
            directorySummary.Set(MfdStrings.Faction.Unavailable);
            infoRows.Clear();
            infoSubs.Clear();
            infoIcons.Clear();
            directoryScroll.SetItems(infoRows, infoSubs, infoIcons);
            RefreshSegments();
        }

        protected override string AmbientStatus()
        {
            if (selectedPage == PageEconomy && Time.unscaledTime < economyNoticeUntil) return economyNotice;
            if (selectedPage == PagePolitics && Time.unscaledTime < politicsNoticeUntil) return politicsNotice;
            return "";
        }

        private void RefreshFactionSelector()
        {
            factionSelector.Set(FactionLabel(source, MfdStrings.Faction.Bdf), FactionLabel(otherSource, MfdStrings.Faction.Pala),
                selectedFaction, otherSource != null);
        }

        private static string FactionLabel(InfoPanel_Faction controller, string fallback)
        {
            if (controller == null) return fallback;
            MFDScreen screen = controller.GetComponent<MFDScreen>();
            return screen == null || string.IsNullOrWhiteSpace(screen.shortName) ? fallback : screen.shortName.ToUpperInvariant();
        }

        private void SelectFaction(int faction)
        {
            if (faction == selectedFaction || (faction == 1 && otherSource == null)) return;
            selectedFaction = faction;
            ResetDonatePoll();
            slowNext = 0f;
            focusPicked = false;
            observedPoliticsSide = 0;
            Refresh(force: true);
        }

        // The war side shown: ours for OWN FACTION, whoever we fight for OPPOSITION; 0 while the theater war is off.
        private byte SelectedSide()
        {
            if (!WarState.Available || WarState.LocalSide == 0) return 0;
            if (selectedFaction == 0) return WarState.LocalSide;
            WarSnapshotView snap = WarState.Snapshot;
            return WarIntel.EnemyOf(in snap, WarState.LocalSide);
        }

        private void RefreshSegments()
        {
            for (int i = 0; i < definitionTabs.Length; i++) definitionTabs[i].Latched = i == definitionGroup;
            infoTabs.Refresh();
        }

        // ECONOMY

        private void BuildEconomyPage(AvFlow page)
        {
            economyMacro = page.Add(new FactionEconomyUi.MacroSparklineDeck(page.Content));
            economyLedger = page.Add(new FactionEconomyUi.EconomyNerdLedger(page.Content));
            economyBottomBar = page.Add(new FactionEconomyUi.EconomyBottomActionBar(page.Content, DonateShare));
        }

        private void RefreshEconomy(FactionHQ hq)
        {
            float now = Time.unscaledTime;
            if (now >= nextEconomyBind)
            {
                nextEconomyBind = now + 1f;
                byte side = SelectedSide();
                bool hasWar = WarState.Available && side != 0;
                WarEconomyTelemetryView econ = hasWar ? WarState.ReadEconomyTelemetry(side) : default;
                WarCategoryProductionView catProd = hasWar ? WarState.ReadCategoryProduction(side) : default;

                economyMacro.Bind(hq, in econ, hasWar);
                economyLedger.Bind(in econ, in catProd, hasWar);
            }

            bool own = selectedFaction == 0;
            if (own && TryGetLocalDonor(hq, out Player donor))
            {
                if (float.IsNaN(donateReadyAt) && now >= nextDonatePoll)
                {
                    nextDonatePoll = now + 1f;
                    PollDonateCooldownAsync(donor, donateEpoch).Forget();
                }
                int cooldown = float.IsNaN(donateReadyAt)
                    ? -1
                    : Mathf.CeilToInt(Mathf.Max(0f, donateReadyAt - now));
                float alloc = float.IsFinite(donor.Allocation) ? Mathf.Max(0f, donor.Allocation) : 0f;
                economyBottomBar.Bind(true, true, alloc, cooldown);
            }
            else
            {
                economyBottomBar.Bind(own, false, 0f, 0);
            }
        }

        private void ResetDonatePoll()
        {
            donateEpoch++;
            donateReadyAt = float.NaN;
            nextDonatePoll = 0f;
            nextEconomyBind = 0f;
        }

        private static bool TryGetLocalDonor(FactionHQ viewedHq, out Player player)
        {
            player = null;
            if (!GameAccess.TryGetLocalFaction(out FactionHQ ownHq) || ownHq == null) return false;
            if (viewedHq != null && viewedHq != ownHq) return false;
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.HQ == null) return false;
            if (local.HQ != ownHq) return false;
            player = local;
            return true;
        }

        private async UniTaskVoid PollDonateCooldownAsync(Player player, int epoch)
        {
            float left;
            try { left = await player.CmdGetDelayContribute(); }
            catch (Exception ex) { ModLog.WarnOnce("Command.FactionDonateCooldown", ex); return; }
            if (Screen == null || epoch != donateEpoch || !float.IsFinite(left)) return;
            donateReadyAt = Time.unscaledTime + Mathf.Max(0f, left);
        }

        private void DonateShare(int share)
        {
            if (selectedFaction != 0 || share < 1 || share > 100) return;
            if (!TryGetLocalDonor(observedHq, out Player player)) return;

            if (float.IsNaN(donateReadyAt) || Time.unscaledTime < donateReadyAt) return;

            donateReadyAt = float.NaN; // Blocks a second press while the server is asked.
            nextDonatePoll = Time.unscaledTime + 5f;
            DonateAsync(player, share, ++donateEpoch).Forget();
        }

        // The server drops a donation inside its own 60 s cooldown without a word (the hangar screen may have started it),
        // so ask first and only report what went through.
        private async UniTaskVoid DonateAsync(Player player, int share, int epoch)
        {
            float left;
            try { left = await player.CmdGetDelayContribute(); }
            catch (Exception ex) { ModLog.WarnOnce("Command.FactionDonate", ex); return; }
            if (Screen == null || epoch != donateEpoch || !float.IsFinite(left)) return;

            float now = Time.unscaledTime;
            float alloc = player.Allocation;
            float amount = Mathf.Min(alloc * (share / 100f), alloc);
            if (left > 0f)
            {
                donateReadyAt = now + left;
                AvUiSound.Play(AvUiCue.Caution);
                economyNotice = MfdStrings.Chrome.DonateCooldownWait(Mathf.CeilToInt(left));
            }
            else
            {
                if (!(amount > 0f) || !float.IsFinite(amount)) return;
                player.CmdDonateFactionFunds(amount);
                donateReadyAt = now + DonateCooldownSeconds;
                AvUiSound.Play(AvUiCue.Confirm);
                economyNotice = MfdStrings.Chrome.DonateSuccess(UnitConverter.ValueReading(amount));
            }
            economyNoticeUntil = now + 4f;
            RequestRefresh();
        }

        // POLITICS

        private void BuildPoliticsPage(AvFlow page)
        {
            politicsMorale = page.Add(new FactionPoliticsUi.MoraleStrip(page.Content));
            politicsBoard = page.Add(new FactionPoliticsUi.NationBoard(page.Content));
            politicsLanes = page.Add(new FactionPoliticsUi.FocusLanes(page.Content, SelectFocusNode));
            politicsInspector = page.Add(new FactionPoliticsUi.FocusInspector(page.Content, EnactFocusNode, TakePoliticsSeat));
        }

        private static bool LocalHoldsSeat(WarSeatView seat)
        {
            if (!seat.HasPlayerSeat) return false;
            if (seat.LocalCanTake) return true;
            ulong localId = GameManager.GetLocalPlayer<Player>(out Player p) && p != null
                ? PlayerIdentity.Of(p)
                : (GameAccess.IsServer() ? 1UL : 0UL);
            return localId != 0UL && seat.HolderPlayerId == localId;
        }

        private void SelectFocusNode(int nodeId)
        {
            selectedFocusId = nodeId;
            focusPicked = true;
            RequestRefresh();
        }

        private void EnactFocusNode(int nodeId)
        {
            byte side = SelectedSide();
            if (side == 0 || selectedFaction != 0 || !WarState.Available) return;
            WarOrderResult res = WarState.StartFocus(side, nodeId);
            AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
            politicsNotice = res.CausalSentence ?? "";
            politicsNoticeUntil = Time.unscaledTime + 3.5f;
            RequestRefresh();
        }

        private void TakePoliticsSeat()
        {
            if (selectedFaction != 0 || !WarState.Available) return;
            WarOrderResult res = WarState.TakeSeat();
            AvUiSound.Play(res.Accepted ? AvUiCue.Engage : AvUiCue.Caution);
            politicsNotice = res.CausalSentence ?? "";
            politicsNoticeUntil = Time.unscaledTime + 3.5f;
            RequestRefresh();
        }

        private void RefreshPolitics(FactionHQ hq)
        {
            bool known = TheaterState.TryGetShownMorale(hq.GetInstanceID(), out float morale, out float multiplier);
            byte side = SelectedSide();
            bool hasWar = WarState.Available && side != 0;
            WarFocusTreeView tree = hasWar ? WarState.ReadFocusTree(side) : default;
            if (side != observedPoliticsSide)
            {
                observedPoliticsSide = side;
                focusPicked = false;
            }
            int pick = PickFocus(tree.Nodes, tree.ActiveFocusId);

            politicsMorale.Bind(hq, known, morale);
            if (hasWar)
            {
                WarSnapshotView snap = WarState.Snapshot;
                WarIntel.CollectNationModifiers(in snap, side, known ? multiplier : 1f, nationRows, nationTerms);
                politicsBoard.Bind(nationRows, nationTerms, snap.GameTime);
            }
            politicsBoard.SetShown(hasWar && nationRows.Count > 0);

            WarSeatView seat = hasWar ? WarState.GetSeat(side) : default;
            bool seated = hasWar && selectedFaction == 0 && LocalHoldsSeat(seat);

            politicsLanes.Bind(in tree, selectedFocusId);
            politicsInspector.SetShown(pick >= 0);
            if (pick >= 0) politicsInspector.Bind(in tree, in tree.Nodes[pick], selectedFaction == 0, in seat, seated);
        }

        // A clicked focus stays selected; until then the inspector follows the active focus, else the first open one.
        private int PickFocus(WarFocusNodeView[] nodes, int activeId)
        {
            if (nodes == null || nodes.Length == 0) return -1;
            int active = -1, open = -1;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (focusPicked && nodes[i].Id == selectedFocusId) return i;
                if (nodes[i].Id == activeId) active = i;
                if (open < 0 && nodes[i].Status == WarFocusStatus.Available) open = i;
            }
            int pick = active >= 0 ? active : open >= 0 ? open : 0;
            focusPicked = false;
            selectedFocusId = nodes[pick].Id;
            return pick;
        }

        // WAR EFFORT

        private void BuildWarEffortPage(AvFlow page)
        {
            factionHeader = page.Add(new FactionHeaderPart(page.Content));
            effortStats = page.Add(new FactionEffortKpiDeck(page.Content));

            page.Section(AvIcon.Stack2, MfdStrings.Faction.OrderOfBattle);
            AvIcon[] classIcons = { AvIcon.BuildingFactory, AvIcon.Tank, AvIcon.Ship, AvIcon.Plane };
            var classSpecs = new AvControl.Spec[ClassLabels.Length];
            for (int i = 0; i < classSpecs.Length; i++)
            {
                int index = i;
                classSpecs[i] = new AvControl.Spec(ClassLabels[i], () => SelectDefinitions(index), AvButtonStyle.Tab,
                    icon: classIcons[i]);
            }
            definitionTabs = MakeButtons(page, classSpecs);
            definitionSummary = page.Add(new AvNote(page.Content, AvTextRole.Micro));
            definitionScroll = page.Add(new ScrollUnitListPart(page.Content,
                DefinitionLabel,
                DefinitionLiveText,
                DefinitionLostText,
                DefinitionLiveState,
                DefinitionLostState));

            page.Section(AvIcon.Runway, MfdStrings.Faction.Directory);
            infoTabs = page.Add(AvSegmented.Strip(page.Content, new[] { MfdStrings.Faction.Airbases, MfdStrings.Faction.Players },
                () => infoMode == InfoMode.Airbases ? 0 : 1, SelectInfo));
            directorySummary = page.Add(new AvNote(page.Content, AvTextRole.DataSmall));
            directoryScroll = page.Add(new ScrollDirectoryPart(page.Content));
        }

        private void RefreshWarEffort(FactionHQ hq, bool slow)
        {
            string name = hq.faction == null ? MfdStrings.Faction.Title : hq.faction.factionName;
            string extended = hq.faction == null ? null : hq.faction.factionExtendedName;
            factionHeader.Set(name ?? MfdStrings.Faction.Title,
                MfdStrings.Chrome.FactionScoreLine(string.IsNullOrEmpty(extended) ? "" : extended.ToUpperInvariant(), AvNum.Fixed(hq.factionScore, 1)),
                ownSide: selectedFaction == 0);
            factionHeader.SetLogo(hq.faction == null ? null : hq.faction.factionColorLogo);

            MissionStatsTracker t = hq.missionStatsTracker;
            if (t == null)
                for (int i = 0; i < 3; i++) effortStats.Set(i, "—", null, AvState.Inert, 0f);
            else
            {
                float val = Current(t.value);
                float lost = Lost(t.units);
                float crew = Current(t.manpower);
                effortStats.Set(0, UnitConverter.ValueReading(val), MfdStrings.Chrome.KpiAlive, AvState.Ready, val > 0f ? 1f : 0f);
                effortStats.Set(1, AvNum.Fixed(lost, 0), MfdStrings.Chrome.KpiUnits, lost > 0f ? AvState.Caution : AvState.Inert, lost > 0f ? Mathf.Clamp01(lost / 40f) : 0f);
                effortStats.Set(2, AvNum.Fixed(crew, 0), MfdStrings.Chrome.KpiCrew, AvState.Ready, crew > 0f ? Mathf.Clamp01(crew / 200f) : 0f);
            }

            SetForceTotals(t);
            RefreshDefinitionGrid(hq);
            if (slow) RefreshInfo(hq);
        }

        private static float Current(MissionStatsTracker.TypeStat s) =>
            s.buildings.current + s.vehicles.current + s.ships.current + s.aircraft.current;

        private static float Lost(MissionStatsTracker.TypeStat s) =>
            s.buildings.lost + s.vehicles.lost + s.ships.lost + s.aircraft.lost;

        private void SetForceTotals(MissionStatsTracker tracker)
        {
            if (definitionTabs == null) return;
            MissionStatsTracker.TypeStat stats = tracker == null ? default : tracker.units;
            for (int i = 0; i < ClassLabels.Length; i++)
            {
                int n = tracker == null ? -1 :
                    Mathf.RoundToInt(i == 0 ? stats.buildings.current : i == 1 ? stats.vehicles.current : i == 2 ? stats.ships.current : stats.aircraft.current);
                if (n == shownLive[i]) continue;
                shownLive[i] = n;
                definitionTabs[i].Label = MfdStrings.Chrome.ClassLiveCount(ClassLabels[i], n < 0 ? MfdStrings.Chrome.NoDataDash : AvNum.Fixed(n, 0));
            }
        }

        private void RefreshDefinitionGrid(FactionHQ hq)
        {
            if (!definitionsLoaded) PopulateDefinitions();
            MissionStatsTracker stats = hq != null ? hq.missionStatsTracker : null;
            int signature = definitions.Count;
            if (stats != null)
                unchecked
                {
                    for (int i = 0; i < definitions.Count; i++)
                        if (definitions[i] != null) signature = signature * 31 + stats.GetCurrentUnits(definitions[i]) * 7 + stats.GetLostUnits(definitions[i]);
                }
            if (!definitionsDirty && signature == definitionSignature) return;
            definitionsDirty = false;
            definitionSignature = signature;

            shownDefinitions.Clear();
            int live = 0, lost = 0;
            if (stats != null)
            {
                for (int i = 0; i < definitions.Count; i++)
                {
                    UnitDefinition d = definitions[i];
                    if (d == null) continue;
                    int current = stats.GetCurrentUnits(d), gone = stats.GetLostUnits(d);
                    live += current;
                    lost += gone;
                    if (current > 0 || gone > 0) shownDefinitions.Add(d);
                }
                sortStats = stats;
                shownDefinitions.Sort(definitionOrder ??= CompareDefinitions);
            }
            definitionSummary.Set(stats == null ? MfdStrings.Chrome.StatsUnavailableUpper :
                MfdStrings.Faction.TypesLiveLost(shownDefinitions.Count, live, lost));
            definitionScroll.SetItems(shownDefinitions);
        }

        private string MutedZero()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen != mutedZeroGen)
            {
                mutedZeroGen = gen;
                mutedZeroText = "<color=#" + ColorUtility.ToHtmlStringRGB(AvInk.Muted) + ">0</color>";
            }
            return mutedZeroText;
        }

        private string DefinitionLiveText(UnitDefinition d)
        {
            if (observedHq == null || observedHq.missionStatsTracker == null) return "—";
            int current = observedHq.missionStatsTracker.GetCurrentUnits(d);
            return current == 0 ? MutedZero() : AvNum.Fixed(current, 0);
        }

        private string DefinitionLostText(UnitDefinition d) =>
            observedHq == null || observedHq.missionStatsTracker == null ? "—" : AvNum.Fixed(observedHq.missionStatsTracker.GetLostUnits(d), 0);

        private AvState DefinitionLiveState(UnitDefinition d) =>
            observedHq != null && observedHq.missionStatsTracker != null && observedHq.missionStatsTracker.GetCurrentUnits(d) > 0
                ? AvState.Ready : AvState.Inert;

        private AvState DefinitionLostState(UnitDefinition d) =>
            observedHq != null && observedHq.missionStatsTracker != null && observedHq.missionStatsTracker.GetLostUnits(d) > 0
                ? AvState.Caution : AvState.Inert;

        private int CompareDefinitions(UnitDefinition a, UnitDefinition b)
        {
            int byLive = sortStats.GetCurrentUnits(b).CompareTo(sortStats.GetCurrentUnits(a));
            if (byLive != 0) return byLive;
            int byLost = sortStats.GetLostUnits(b).CompareTo(sortStats.GetLostUnits(a));
            return byLost != 0 ? byLost : string.Compare(a.unitName ?? a.code, b.unitName ?? b.code, StringComparison.OrdinalIgnoreCase);
        }

        private static string DefinitionLabel(UnitDefinition definition)
        {
            if (definition == null) return MfdStrings.Faction.Unknown;
            string name = !string.IsNullOrEmpty(definition.unitName) ? definition.unitName : definition.code;
            return string.IsNullOrEmpty(name) ? MfdStrings.Faction.Unit : name.ToUpperInvariant();
        }

        private void SelectDefinitions(int selected)
        {
            definitionGroup = Mathf.Clamp(selected, 0, 3);
            definitionsDirty = true;
            PopulateDefinitions();
            RequestRefresh();
        }

        private void PopulateDefinitions()
        {
            definitions.Clear();
            definitionsLoaded = false;
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (encyclopedia == null) return;

            IReadOnlyList<UnitDefinition> group = ClassGroup(encyclopedia, definitionGroup);
            if (group == null) return;
            for (int i = 0; i < group.Count; i++) definitions.Add(group[i]);
            definitionsLoaded = true;
        }

        private static IReadOnlyList<UnitDefinition> ClassGroup(Encyclopedia encyclopedia, int group) =>
            group == 0 ? encyclopedia.buildings : group == 1 ? encyclopedia.vehicles : group == 2 ? encyclopedia.ships :
            (IReadOnlyList<UnitDefinition>)encyclopedia.aircraft;

        private void SelectInfo(int selected)
        {
            infoMode = selected == 0 ? InfoMode.Airbases : InfoMode.Players;
            slowNext = 0f;
            RequestRefresh();
        }

        private void RefreshInfo(FactionHQ hq)
        {
            infoRows.Clear(); infoSubs.Clear(); infoIcons.Clear();
            if (infoMode == InfoMode.Airbases)
            {
                foreach (Airbase airbase in hq.GetAirbases())
                {
                    if (airbase == null) continue;
                    Sprite icon = airbase.TryGetAttachedUnit(out Unit unit) && unit != null && unit.definition != null
                        ? unit.definition.mapIcon : null;
                    infoRows.Add(MfdAirbaseFormatter.Format(airbase));
                    infoSubs.Add(MfdAirbaseFormatter.OperationalTelemetry(airbase));
                    infoIcons.Add(icon);
                }
            }
            else
            {
                foreach (var player in hq.GetPlayers(sortByScore: true))
                {
                    if (player == null) continue;
                    string craft = player.Aircraft != null && player.Aircraft.definition != null
                        ? player.Aircraft.definition.unitName : MfdStrings.Faction.NoActiveCraft;
                    Sprite icon = player.Aircraft != null && player.Aircraft.definition != null
                        ? player.Aircraft.definition.mapIcon : null;
                    infoRows.Add(player.ToString());
                    infoSubs.Add(MfdStrings.Chrome.PlayerSubline(craft.ToUpperInvariant(), AvNum.Fixed(player.PlayerScore, 1)));
                    infoIcons.Add(icon);
                }
            }

            directorySummary.Set(infoMode == InfoMode.Airbases ? MfdStrings.Chrome.AirbaseCount(infoRows.Count) : MfdStrings.Chrome.PlayerCount(infoRows.Count));
            if (infoRows.Count == 0)
            {
                infoRows.Add(infoMode == InfoMode.Airbases ? MfdStrings.Chrome.NoActiveAirbases : MfdStrings.Chrome.NoActivePlayers);
                infoSubs.Add(MfdStrings.Chrome.NoDataDash);
                infoIcons.Add(null);
            }

            directoryScroll.SetItems(infoRows, infoSubs, infoIcons);
        }

        private sealed class ScrollUnitListPart : AvPart
        {
            private const float HeaderH = 22f, RowH = 30f, MaxViewportH = 220f, PadX = 8f;

            private sealed class UnitRow
            {
                public RectTransform Rect;
                public AvFrame Frame;
                public Image Rule;
                public TMP_Text Icon, TypeText, LiveText, LostText;
                public AvState LiveState, LostState;
                public bool Hover;
            }

            private readonly Func<UnitDefinition, string> typeFn, liveFn, lostFn;
            private readonly Func<UnitDefinition, AvState> liveStateFn, lostStateFn;
            private readonly TMP_Text[] headers = new TMP_Text[3];
            private readonly Image headerRule;
            private readonly AvScrollView scroll;
            private readonly AvNote emptyNote;
            private readonly List<UnitRow> rows = new List<UnitRow>(32);
            private int count;

            public ScrollUnitListPart(
                RectTransform parent,
                Func<UnitDefinition, string> typeText,
                Func<UnitDefinition, string> liveText,
                Func<UnitDefinition, string> lostText,
                Func<UnitDefinition, AvState> liveState,
                Func<UnitDefinition, AvState> lostState)
            {
                typeFn = typeText;
                liveFn = liveText;
                lostFn = lostText;
                liveStateFn = liveState;
                lostStateFn = lostState;

                Rect = AvLay.Child(parent, "ScrollUnitList");
                string[] cols = { MfdStrings.Faction.TypeDesignation, MfdStrings.Faction.Live, MfdStrings.Faction.Lost };
                for (int i = 0; i < 3; i++)
                {
                    headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                        i == 0 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                    AvText.Fit(headers[i], false);
                }
                headerRule = AvLay.Solid(Rect, "HeadRule", Color.clear);

                var scrollHost = AvLay.Child(Rect, "ScrollHost");
                scroll = new AvScrollView(scrollHost, true);
                scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);

                emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
                emptyNote.Set(MfdStrings.Faction.NoUnitsRecorded);
                Restyle();
            }

            public void SetItems(IReadOnlyList<UnitDefinition> items)
            {
                int next = items != null ? items.Count : 0;
                bool sizeChanged = next != count;
                count = next;
                emptyNote.SetShown(count == 0);
                EnsurePool(count);
                for (int i = 0; i < rows.Count; i++)
                {
                    UnitRow r = rows[i];
                    bool show = i < count;
                    AvLay.Show(r.Rect, show);
                    if (!show) continue;
                    UnitDefinition d = items[i];
                    AvIcons.Set(r.Icon, UnitIcon(d), 14f);
                    AvText.Set(r.TypeText, typeFn(d));
                    AvText.Set(r.LiveText, liveFn(d));
                    AvText.Set(r.LostText, lostFn(d));
                    r.LiveState = liveStateFn(d);
                    r.LostState = lostStateFn(d);
                    PaintRow(r);
                }
                if (sizeChanged) Changed();
            }

            private void EnsurePool(int needed)
            {
                while (rows.Count < needed)
                {
                    int idx = rows.Count;
                    var r = new UnitRow { Rect = AvLay.Child(scroll.Content, "UnitRow_" + idx) };
                    r.Frame = AvFrame.Add(r.Rect, "Frame", default);
                    r.Frame.Radius = 0f;
                    r.Frame.Stroke = 0f;
                    r.Frame.Bracket = 0f;
                    AvLay.Fill(r.Frame.rectTransform);
                    r.Rule = AvLay.Solid(r.Rect, "Rule", Color.clear);

                    r.Icon = AvIcons.Make(r.Rect, AvIcon.Plane, 14f, Color.white);
                    r.TypeText = AvText.Make(r.Rect, "Type", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    r.LiveText = AvText.Make(r.Rect, "Live", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    r.LostText = AvText.Make(r.Rect, "Lost", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    AvText.Fit(r.TypeText, false);
                    AvText.Fit(r.LiveText, false);
                    AvText.Fit(r.LostText, false);

                    AvHit hit = AvHit.On(r.Frame);
                    hit.Hover = h => { r.Hover = h; PaintRow(r); };
                    rows.Add(r);
                }
            }

            public override float Measure(float width)
            {
                float bodyH = count == 0 ? 28f : Mathf.Min(MaxViewportH, count * RowH);
                return HeaderH + bodyH;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                const float liveW = 54f, lostW = 54f, gap = 6f;
                float cw = count * RowH > MaxViewportH + 1f ? Mathf.Max(80f, s.W - 14f) : s.W;
                float nameW = Mathf.Max(40f, cw - 2f * PadX - liveW - lostW - 2f * gap);

                AvLay.Place(headers[0].rectTransform, PadX, 0f, nameW, HeaderH - 2f);
                AvLay.Place(headers[1].rectTransform, PadX + nameW + gap, 0f, liveW, HeaderH - 2f);
                AvLay.Place(headers[2].rectTransform, PadX + nameW + gap + liveW + gap, 0f, lostW, HeaderH - 2f);
                AvLay.Place(headerRule.rectTransform, 0f, HeaderH - 1f, s.W, 1f);

                float viewH = Mathf.Max(0f, s.H - HeaderH);
                AvLay.Place((RectTransform)scroll.Scroll.transform, 0f, HeaderH, s.W, viewH);
                scroll.Place(s.W, viewH);
                scroll.Content.sizeDelta = new Vector2(s.W, count * RowH);

                if (count == 0)
                {
                    emptyNote.Place(new AvSlot(PadX, HeaderH + 4f, Mathf.Max(40f, s.W - 2f * PadX), 22f));
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    UnitRow r = rows[i];
                    AvLay.Place(r.Rect, 0f, i * RowH, cw, RowH);
                    AvLay.Place(r.Rule.rectTransform, 0f, RowH - 1f, cw, 1f);
                    AvLay.Place(r.Icon.rectTransform, PadX, (RowH - 14f) * 0.5f, 14f, 14f);
                    AvLay.Place(r.TypeText.rectTransform, PadX + 20f, 0f, Mathf.Max(20f, nameW - 20f), RowH);
                    AvLay.Place(r.LiveText.rectTransform, PadX + nameW + gap, 0f, liveW, RowH);
                    AvLay.Place(r.LostText.rectTransform, PadX + nameW + gap + liveW + gap, 0f, lostW, RowH);
                }
            }

            public override void Restyle()
            {
                scroll.Restyle();
                Color cap = AvStyleHost.FuiInk("page-index", AvTheme.Disabled);
                for (int i = 0; i < 3; i++) headers[i].color = cap;
                headerRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
                emptyNote.Restyle();
                for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
            }

            private static void PaintRow(UnitRow r)
            {
                r.Frame.Paint(r.Hover ? AvInk.Surface : Color.clear, Color.clear);
                r.Rule.color = AvInk.Hairline.WithAlpha(0.35f);
                r.Icon.color = AvInk.State(AvState.Info);
                r.TypeText.color = AvInk.Ink;
                r.LiveText.color = r.LiveState == AvState.Inert ? AvInk.Muted : AvInk.State(r.LiveState);
                r.LostText.color = r.LostState == AvState.Inert ? AvInk.Muted : AvInk.State(r.LostState);
            }

            private static AvIcon UnitIcon(UnitDefinition d)
            {
                if (d == null) return AvIcon.Square;
                if (d is ShipDefinition) return AvIcon.Ship;
                if (d is BuildingDefinition) return AvIcon.BuildingFactory;
                if (d is VehicleDefinition vd)
                {
                    switch (vd.vehicleType)
                    {
                        case VehicleType.MBT:
                        case VehicleType.AFV:
                            return AvIcon.Tank;
                        case VehicleType.IR_SAM:
                        case VehicleType.R_SAM:
                        case VehicleType.AAA:
                        case VehicleType.RDR:
                            return AvIcon.Sam;
                        case VehicleType.ART:
                            return !string.IsNullOrEmpty(d.unitName) &&
                                   (d.unitName.IndexOf("SAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    d.unitName.IndexOf("SPAAG", StringComparison.OrdinalIgnoreCase) >= 0)
                                ? AvIcon.Sam : AvIcon.Tank;
                        default:
                            return AvIcon.Truck;
                    }
                }
                if (d is AircraftDefinition ad)
                {
                    if (IsRotary(ad)) return AvIcon.Helicopter;
                    if (HasWord(ad.unitName, "drone") || HasWord(ad.unitName, "uav") ||
                        HasWord(ad.unitName, "vanguard") || HasWord(ad.code, "uav") || HasWord(ad.jsonKey, "uav"))
                        return AvIcon.Drone;
                    return AvIcon.Plane;
                }
                return AvIcon.Square;
            }

            private static bool IsRotary(AircraftDefinition ad)
            {
                GameObject prefab = ad.unitPrefab;
                if (prefab != null)
                {
                    Aircraft tmpl = prefab.GetComponent<Aircraft>();
                    if (tmpl != null && tmpl.pilots != null && tmpl.pilots.Length > 0 && tmpl.pilots[0] != null)
                    {
                        Pilot.PilotType pt = tmpl.pilots[0].pilotType;
                        if (pt == Pilot.PilotType.Helo || pt == Pilot.PilotType.Tiltwing) return true;
                    }
                }
                return HasWord(ad.unitName, "UH-") || HasWord(ad.unitName, "SAH-") || HasWord(ad.unitName, "AH-") ||
                       HasWord(ad.unitName, "CHICANE") || HasWord(ad.unitName, "IBIS") || HasWord(ad.unitName, "VL-49") ||
                       HasWord(ad.unitName, "TARANTULA") || HasWord(ad.unitName, "HELI");
            }

            private static bool HasWord(string hay, string needle) =>
                !string.IsNullOrEmpty(hay) && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private sealed class ScrollDirectoryPart : AvPart
        {
            private const float RowH = 40f, MaxViewportH = 216f, PadX = 8f;

            private sealed class DirRow
            {
                public RectTransform Rect;
                public AvFrame Frame;
                public Image SpriteIcon, Rule;
                public TMP_Text FallbackIcon, Title, Sub;
                public bool HasSprite, Hover;
            }

            private readonly AvScrollView scroll;
            private readonly List<DirRow> rows = new List<DirRow>(16);
            private int count;

            public ScrollDirectoryPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "ScrollDirectory");
                scroll = new AvScrollView(Rect, true);
                scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);
                Restyle();
            }

            public void SetItems(IReadOnlyList<string> titles, IReadOnlyList<string> subs, IReadOnlyList<Sprite> icons)
            {
                int next = titles != null ? titles.Count : 0;
                bool sizeChanged = next != count;
                count = next;
                EnsurePool(count);
                for (int i = 0; i < rows.Count; i++)
                {
                    DirRow r = rows[i];
                    bool show = i < count;
                    AvLay.Show(r.Rect, show);
                    if (!show) continue;
                    AvText.Set(r.Title, titles[i] ?? "");
                    AvText.Set(r.Sub, subs != null && i < subs.Count ? subs[i] ?? "" : "");
                    Sprite sp = icons != null && i < icons.Count ? icons[i] : null;
                    r.HasSprite = sp != null;
                    r.SpriteIcon.sprite = sp;
                    r.SpriteIcon.enabled = r.HasSprite;
                    r.FallbackIcon.enabled = !r.HasSprite;
                    PaintRow(r);
                }
                if (sizeChanged) Changed();
            }

            private void EnsurePool(int needed)
            {
                while (rows.Count < needed)
                {
                    int idx = rows.Count;
                    var r = new DirRow { Rect = AvLay.Child(scroll.Content, "DirRow_" + idx) };
                    r.Frame = AvFrame.Add(r.Rect, "Frame", default);
                    r.Frame.Radius = 0f;
                    r.Frame.Stroke = 0f;
                    r.Frame.Bracket = 0f;
                    AvLay.Fill(r.Frame.rectTransform);
                    r.Rule = AvLay.Solid(r.Rect, "Rule", Color.clear);

                    r.SpriteIcon = AvLay.Solid(r.Rect, "Icon", Color.white);
                    r.SpriteIcon.preserveAspect = true;
                    r.SpriteIcon.enabled = false;
                    r.FallbackIcon = AvIcons.Make(r.Rect, AvIcon.Runway, 16f, Color.white);
                    r.Title = AvText.Make(r.Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
                    r.Sub = AvText.Make(r.Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(r.Title, false);
                    AvText.Fit(r.Sub, false);

                    AvHit hit = AvHit.On(r.Frame);
                    hit.Hover = h => { r.Hover = h; PaintRow(r); };
                    rows.Add(r);
                }
            }

            public override float Measure(float width) =>
                count == 0 ? RowH : Mathf.Min(MaxViewportH, count * RowH);

            public override void Place(AvSlot s)
            {
                base.Place(s);
                scroll.Place(s.W, s.H);
                scroll.Content.sizeDelta = new Vector2(s.W, count * RowH);
                float cw = count * RowH > s.H + 1f ? Mathf.Max(80f, s.W - 14f) : s.W;
                for (int i = 0; i < count; i++)
                {
                    DirRow r = rows[i];
                    AvLay.Place(r.Rect, 0f, i * RowH, cw, RowH);
                    AvLay.Place(r.Rule.rectTransform, 0f, RowH - 1f, cw, 1f);
                    AvLay.Place(r.SpriteIcon.rectTransform, PadX, (RowH - 18f) * 0.5f, 18f, 18f);
                    AvLay.Place(r.FallbackIcon.rectTransform, PadX, (RowH - 16f) * 0.5f, 16f, 16f);
                    float tx = PadX + 24f;
                    float tw = Mathf.Max(40f, cw - tx - PadX);
                    AvLay.Place(r.Title.rectTransform, tx, 4f, tw, 18f);
                    AvLay.Place(r.Sub.rectTransform, tx, 21f, tw, 16f);
                }
            }

            public override void Restyle()
            {
                scroll.Restyle();
                for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
            }

            private static void PaintRow(DirRow r)
            {
                r.Frame.Paint(r.Hover ? AvInk.Surface : Color.clear, Color.clear);
                r.Rule.color = AvInk.Hairline.WithAlpha(0.35f);
                r.SpriteIcon.color = AvInk.Ink;
                r.FallbackIcon.color = AvInk.Dim;
                r.Title.color = AvInk.Ink;
                r.Sub.color = AvInk.Dim;
            }
        }

        private sealed class FactionHeaderPart : AvPart
        {
            private const float PadX = 14f, PadY = 12f, LogoSize = 38f, TextX = 50f;
            private readonly AvFrame frame;
            private readonly TMP_Text name, subtitle;
            private AvSlot lastSlot;
            private bool placed, ownSide = true;

            public FactionHeaderPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "FactionHeader");
                frame = AvLay.Framed(Rect, "Frame", default, AvTheme.Surface, Color.clear);
                frame.Radius = 0f; frame.Stroke = 0f;
                AvLay.Fill(frame.rectTransform);
                Logo = AvLay.Solid(Rect, "Logo", Color.white);
                Logo.preserveAspect = true;
                Logo.enabled = false;
                name = AvText.Make(Rect, "Name", AvTextRole.Headline, MfdStrings.Faction.SyncingFaction, TextAlignmentOptions.TopLeft, true);
                subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.ProseSmall, "",
                    TextAlignmentOptions.TopLeft, true);
                Restyle();
            }

            public Image Logo { get; }

            public void SetLogo(Sprite sprite)
            {
                bool on = sprite != null;
                Logo.sprite = sprite;
                if (Logo.enabled == on) return;
                Logo.enabled = on;
                if (placed) Place(lastSlot);
                Changed();
            }

            public void Set(string factionName, string extended, bool ownSide = true)
            {
                if (this.ownSide != ownSide) { this.ownSide = ownSide; Restyle(); }
                if (AvText.Set(name, factionName)) Changed();
                if (AvText.Set(subtitle, extended)) Changed();
            }

            private float Indent => Logo.enabled ? TextX : 0f;

            public override float Measure(float width)
            {
                float w = width - 2f * PadX - Indent;
                return 2f * PadY + Mathf.Max(Logo.enabled ? LogoSize : 0f,
                    AvText.Height(name, w) + (subtitle.text.Length > 0 ? 2f + AvText.Height(subtitle, w) : 0f));
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastSlot = s; placed = true;
                float w = s.W - 2f * PadX - Indent, nh = AvText.Height(name, w);
                AvLay.Place(Logo.rectTransform, PadX, PadY, LogoSize, LogoSize);
                AvLay.Place(name, PadX + Indent, PadY, w, nh);
                AvLay.Show(subtitle, subtitle.text.Length > 0);
                AvLay.Place(subtitle, PadX + Indent, PadY + nh + 2f, w, AvText.Height(subtitle, w));
            }

            public override void Restyle()
            {
                Color accent = ownSide ? GlassKit.FriendlyBlue() : AvInk.State(AvState.Danger);
                frame.SetLeftBar(3f, accent);
                frame.Paint(Color.Lerp(GlassKit.Card(), accent, .05f), Color.clear);
                name.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
                subtitle.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            }
        }

        private sealed class FactionEffortKpiDeck : AvPart
        {
            private const float PadX = 12f, PadY = 8f;
            private readonly AvFrame[] frames = new AvFrame[3];
            private readonly TMP_Text[] keys = new TMP_Text[3];
            private readonly TMP_Text[] icons = new TMP_Text[3];
            private readonly TMP_Text[] vals = new TMP_Text[3];
            private readonly TMP_Text[] units = new TMP_Text[3];
            private readonly AvGaugeGraphic[] bars = new AvGaugeGraphic[3];
            private readonly AvState[] states = { AvState.Ready, AvState.Inert, AvState.Ready };

            public FactionEffortKpiDeck(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "EffortKpiDeck");
                string[] titles = { MfdStrings.Faction.Value, MfdStrings.Faction.Losses, MfdStrings.Faction.Manpower };
                AvIcon[] glyphs = { AvIcon.Coins, AvIcon.Skull, AvIcon.UsersGroup };
                for (int i = 0; i < 3; i++)
                {
                    frames[i] = AvFrame.Add(Rect, "Tile" + i, default);
                    frames[i].Radius = 0f;
                    frames[i].Stroke = 0f;
                    keys[i] = AvText.Make(Rect, "K" + i, AvTextRole.Label, titles[i]);
                    icons[i] = AvIcons.Make(Rect, glyphs[i], 18f, Color.white);
                    vals[i] = AvText.Make(Rect, "V" + i, AvTextRole.Display, "—");
                    units[i] = AvText.Make(Rect, "U" + i, AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(keys[i], false);
                    AvText.Fit(vals[i], false);
                    AvText.Fit(units[i], false);

                    var go = new GameObject("Bar" + i, typeof(RectTransform), typeof(CanvasRenderer));
                    go.transform.SetParent(Rect, false);
                    bars[i] = go.AddComponent<AvGaugeGraphic>();
                    bars[i].Shape = AvGaugeShape.Bar;
                    bars[i].raycastTarget = false;
                }
                Restyle();
            }

            public void Set(int index, string value, string unit, AvState state, float fill01)
            {
                if (index < 0 || index >= 3) return;
                AvText.Set(vals[index], value ?? "—");
                AvText.Set(units[index], unit ?? "");
                bars[index].Value = Mathf.Clamp01(fill01);
                if (states[index] != state)
                {
                    states[index] = state;
                    RestyleTile(index);
                }
            }

            public override float Measure(float width) => 80f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float colW = AvFlowMath.ColumnWidth(s.W, 3, 6f);
                for (int i = 0; i < 3; i++)
                {
                    float x = i * (colW + 6f);
                    float ix = x + PadX, iw = Mathf.Max(0f, colW - 2f * PadX);
                    AvLay.Place(frames[i].rectTransform, x, 0f, colW, s.H);
                    AvLay.Place(keys[i].rectTransform, ix, PadY, Mathf.Max(0f, iw - 22f), 14f);
                    AvLay.Place(icons[i].rectTransform, x + colW - PadX - 18f, PadY - 1f, 18f, 18f);
                    AvLay.Place(vals[i].rectTransform, ix, PadY + 18f, iw, 26f);
                    AvLay.Place(units[i].rectTransform, ix, PadY + 44f, iw, 16f);
                    AvLay.Place((RectTransform)bars[i].transform, ix, s.H - 8f, iw, 3f);
                }
            }

            public override void Restyle()
            {
                for (int i = 0; i < 3; i++) RestyleTile(i);
            }

            private void RestyleTile(int i)
            {
                AvState st = states[i];
                AvStyle m = AvStyleHost.FuiStyle("metric");
                Color edge = m.Border.HasValue ? AvStyleHost.Resolve(m.Border, Color.clear) : Color.clear;
                Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
                frames[i].Stroke = edge.a > 0f ? 1f : 0f;
                frames[i].Paint(AvStyleHost.Resolve(m.Background, AvTheme.Surface), edge);
                keys[i].color = AvStyleHost.FuiInk("metric-key", AvTheme.Dim);
                vals[i].color = st == AvState.Caution || st == AvState.Danger
                    ? AvInk.State(st)
                    : AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary);
                units[i].color = st == AvState.Caution || st == AvState.Danger
                    ? AvStyleHost.FuiInk("chip", st, AvTheme.Warning)
                    : AvStyleHost.FuiInk("metric-unit", AvTheme.Dim);
                icons[i].color = st == AvState.Caution || st == AvState.Danger
                    ? AvInk.State(st).WithAlpha(0.65f)
                    : st == AvState.Inert
                        ? AvInk.Dim
                        : select.WithAlpha(.75f);
                bars[i].Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                bars[i].FillColor = bars[i].FillEnd = AvStyleHost.FuiFill("metric-fill", st, AvTheme.Accent);
                bars[i].SetVerticesDirty();
            }
        }

        private sealed class FactionSelectorPart : AvPart
        {
            private const float Pad = 2f, H = 32f, Gap = 2f;
            private readonly AvFrame well;
            private readonly AvFrame[] btns = new AvFrame[2];
            private readonly App6Graphic[] shapes = new App6Graphic[2];
            private readonly TMP_Text[] labels = new TMP_Text[2];
            private readonly AvHit[] hits = new AvHit[2];
            private readonly bool[] hover = new bool[2];
            private int selected;
            private bool otherEnabled = true;

            public FactionSelectorPart(RectTransform parent, Action<int> onPick)
            {
                Rect = AvLay.Child(parent, "FactionSelector");
                well = AvFrame.Add(Rect, "Well", default);
                well.Radius = 0f; well.Stroke = 0f;
                AvLay.Fill(well.rectTransform);
                for (int i = 0; i < 2; i++)
                {
                    int idx = i;
                    btns[i] = AvFrame.Add(Rect, "Option" + i, default);
                    btns[i].Radius = 0f; btns[i].Stroke = 0f;
                    shapes[i] = App6Graphic.Make(btns[i].rectTransform, "Shape", i == 0 ? App6Kind.Friendly : App6Kind.Hostile);
                    labels[i] = AvText.Make(btns[i].rectTransform, "Label", AvTextRole.Head, i == 0 ? MfdStrings.Faction.Bdf : MfdStrings.Faction.Pala, TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(labels[i], false);
                    hits[i] = AvHit.On(btns[i]);
                    hits[i].Hover = h => { hover[idx] = h; Restyle(); };
                    hits[i].Click = e => { if (e.button == PointerEventData.InputButton.Left && (idx == 0 || otherEnabled)) onPick?.Invoke(idx); };
                }
                Restyle();
            }

            public void Set(string ownLabel, string otherLabel, int sel, bool canOther)
            {
                AvText.Set(labels[0], ownLabel);
                AvText.Set(labels[1], otherLabel);
                if (selected != sel || otherEnabled != canOther)
                {
                    selected = sel;
                    otherEnabled = canOther;
                    hits[1].Interactable = canOther;
                }
                Restyle();
            }

            public override float Measure(float width) => H;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float bw = (s.W - 2f * Pad - Gap) * 0.5f;
                float bh = s.H - 2f * Pad;
                for (int i = 0; i < 2; i++)
                {
                    AvLay.Place(btns[i].rectTransform, Pad + i * (bw + Gap), Pad, bw, bh);
                    AvLay.Place(shapes[i].rectTransform, 12f, (bh - 14f) * 0.5f, 14f, 14f);
                    AvLay.Place(labels[i].rectTransform, 32f, 0f, Mathf.Max(10f, bw - 36f), bh);
                }
            }

            public override void Restyle()
            {
                well.Paint(GlassKit.Sunken(), Color.clear);
                Color cy = GlassKit.Select();
                for (int i = 0; i < 2; i++)
                {
                    bool on = selected == i;
                    bool enabled = i == 0 || otherEnabled;
                    btns[i].Paint(on ? Color.Lerp(GlassKit.Raised(), cy, .1f) : hover[i] && enabled ? GlassKit.Raised() : Color.clear, Color.clear);
                    btns[i].SetBottomBar(on ? 2f : 0f, on ? cy : Color.clear);
                    shapes[i].color = enabled ? App6Graphic.ColorFor(i == 0 ? App6Kind.Friendly : App6Kind.Hostile) : AvInk.Muted;
                    labels[i].color = !enabled ? AvInk.Muted : on ? cy : hover[i] ? AvInk.Ink : AvInk.Dim;
                }
            }
        }
    }
}
