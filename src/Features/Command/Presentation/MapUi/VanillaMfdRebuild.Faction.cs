using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed class FactionPresenter : Presenter
    {
        private enum ForcesView { Live, Reserves, Losses, Value, Manpower }
        private enum InfoMode { Airbases, Players }

        private static readonly string[] ClassLabels = { "BUILDINGS", "VEHICLES", "SHIPS", "AIRCRAFT" };
        private static readonly string[] ViewLabels = { "LIVE", "RESERVES", "LOSSES", "VALUE", "MANPOWER" };
        private static readonly string[] ViewTips =
        {
            "Live: every unit type of the chosen class with its live and lost counts.",
            "Reserves: what is still alive against what is stockpiled and can be brought in, per class.",
            "Losses: units destroyed so far, per class.",
            "Value: the credit worth of what is alive, per class.",
            "Manpower: personnel alive, per class.",
        };
        private static readonly string[] ViewTitles =
            { "ORDER OF BATTLE · LIVE / LOST", "RESERVES BY CLASS", "LOSSES BY CLASS", "VALUE BY CLASS", "MANPOWER BY CLASS" };
        private static readonly string[] BandNames =
            { "MOBILIZED HOME FRONT", "STEADFAST MANDATE", "WAR WEARY", "CABINET IN CRISIS" };
        private static readonly int[] DonateShares = { 10, 25, 50, 100 };
        private static readonly string[] DonateWords = { "10%", "25%", "50%", "ALL" };

        private readonly InfoPanel_Faction source, otherSource;
        private readonly List<UnitDefinition> definitions = new List<UnitDefinition>();
        private readonly List<UnitDefinition> shownDefinitions = new List<UnitDefinition>(48);
        private readonly float[] ledgerFraction = new float[4], lastFraction = new float[4], lastPrimary = new float[4], chartPrimary = new float[4];
        private readonly int[] shownLive = { -2, -2, -2, -2 };
        private readonly List<string> infoRows = new List<string>(), infoSubs = new List<string>();
        private readonly List<Sprite> infoIcons = new List<Sprite>();
        private readonly List<AvControl> ownFactionButtons = new List<AvControl>(4), otherFactionButtons = new List<AvControl>(4);
        private readonly MissionStatsTracker.Stat[] ledgerValues = new MissionStatsTracker.Stat[4];

        private AvTable<UnitDefinition> definitionTable;
        private AvNote definitionSummary;
        private MfdPagingGrid infoGrid;
        private AvControl[] definitionTabs;
        private AvButtons classBar, donateBar;
        private AvSegmented viewTabs, infoTabs;
        private MandateStrip mandateStrip;
        private FactionHeaderPart factionHeader;
        private AvGauge[] ledgerRows;
        private AvNote directorySummary, mandateHeadline, mandateEffect, offNote;
        private AvHazardBar moraleBar;

        private IStrHub supplyHub;
        private StrViewModel supplyBound;
        private AvSection donateSection, convoySection;
        private AvRow donateBalance;
        private readonly AvRow[] convoyRows = new AvRow[StrViewModel.MaxConvoys];
        private readonly AvControl[] convoyBuy = new AvControl[StrViewModel.MaxConvoys];

        private int selectedFaction, definitionGroup, definitionSignature, supplyRevision = -1, selectedPage;
        private bool definitionsLoaded, definitionsDirty = true, ledgerDirty = true, ledgerShowsData, emptyApplied;
        private float infoNext;
        private ForcesView view;
        private InfoMode infoMode;
        private MissionStatsTracker sortStats;
        private Comparison<UnitDefinition> definitionOrder;
        private FactionHQ observedHq;

        private readonly Func<int, string> infoLabelFn, infoSubFn;
        private readonly Func<int, Sprite> infoIconFn;
        private readonly Func<int, bool> alwaysFalseFn;
        private readonly Action<int> noopClickFn;

        public FactionPresenter(MFDScreen screen, InfoPanel_Faction source,
                                InfoPanel_Faction otherSource, VanillaMfdPanelId id)
            : base(screen, id)
        {
            this.source = source;
            this.otherSource = otherSource;
            infoLabelFn = i => infoRows[i];
            infoSubFn = i => infoSubs[i];
            infoIconFn = i => infoIcons[i];
            alwaysFalseFn = _ => false;
            noopClickFn = _ => { };
        }

        protected override (AvIcon Icon, string Label)[] TabItems { get; } =
        {
            (AvIcon.Coins, "ECONOMY"),
            (AvIcon.Shield, "FORCES"),
            (AvIcon.Flag, "POLITICS"),
        };

        protected override string[] TabTips { get; } =
        {
            "Economy: the country's funds, production, plants and policies, your donations and convoy purchases.",
            "Forces: unit types in service by class, live and lost, busiest first. Switch the view to reserves, losses, value or manpower per class.",
            "Politics: war support and why it moved, the doctrine and its ranks, the decisions and the cabinet minutes (the morale mandate while the nation layer is off), and a directory of airbases or players.",
        };

        private const int PageEconomy = 0, PageForces = 1, PagePolitics = 2;

        protected override void BuildContent()
        {
            BoscaliSummer.Core.Ui.CountryStrip.Mount(Console);
            BuildResourcesPage(CreatePage());
            BuildForcesPage(CreatePage());
            BuildStatusPage(CreatePage());
            SelectDefinitions(0);
            Console.Orders(PageEconomy, "OPPOSITION shows the last host sync.");
            Console.Orders(PageForces, "Types run busiest first and idle ones are left out. RSV is mobile reserve supply; a dash means not applicable.");
            Console.Orders(PagePolitics, "Decisions cost war support; the first press wins. The mandate is the host's 0-100 morale, and below 50 contracts pay less.");
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            infoNext = 0f;
            RequestRefresh();
        }

        protected override void RefreshContent()
        {
            RefreshFactionSelector();
            InfoPanel_Faction selected = selectedFaction == 0 ? source : otherSource;
            FactionHQ hq = selected == null ? null : selected.factionHQ;
            if (hq != observedHq)
            {
                observedHq = hq;
                definitionsDirty = ledgerDirty = true;
                infoNext = 0f;
                infoGrid.ResetPage();
            }
            if (hq == null)
            {
                if (!emptyApplied) ApplyNoHq();
                return;
            }
            emptyApplied = false;

            string name = hq.faction == null ? "FACTION" : hq.faction.factionName;
            string extended = hq.faction == null ? null : hq.faction.factionExtendedName;
            factionHeader.Set(name ?? "FACTION", (string.IsNullOrEmpty(extended)
                ? "FACTION STAFF RETURN" : extended.ToUpperInvariant()) + "  ·  SCORE " + AvNum.Fixed(hq.factionScore, 1));
            factionHeader.SetLogo(hq.faction == null ? null : hq.faction.factionColorLogo);

            if (selectedPage == PageEconomy) RefreshSupply(hq);
            else if (selectedPage == PageForces)
            {
                if (view == ForcesView.Live)
                {
                    SetForceTotals(hq.missionStatsTracker);
                    RefreshDefinitionGrid(hq);
                }
                else RefreshLedger(hq);
            }
            else
            {
                RefreshPolitics(hq);
                if (Time.unscaledTime >= infoNext) { infoNext = Time.unscaledTime + 1f; RefreshInfo(hq); }
            }
            RefreshSegments();
        }

        private void ApplyNoHq()
        {
            emptyApplied = true;
            RefreshSupply(null);
            factionHeader.Set("NO RETURN FROM FACTION HQ", "Standing by for the selected faction and its live mission data.");
            factionHeader.SetLogo(null);
            shownDefinitions.Clear();
            definitionSummary.Set(ClassLabels[definitionGroup] + " · STATISTICS UNAVAILABLE");
            definitionTable.SetItems(shownDefinitions);
            SetForceTotals(null);
            foreach (AvGauge row in ledgerRows) row.Set(0f, "—", AvState.Inert);
            ledgerShowsData = false;
            mandateHeadline.Set("REPORT UNAVAILABLE");
            mandateEffect.Set("CONTRACT EFFECT / UNAVAILABLE");
            mandateStrip.SetSeal(null);
            moraleBar.Set(0f, "—", AvState.Inert);
            directorySummary.Set("UNAVAILABLE");
            infoGrid.SetData(0, infoLabelFn, alwaysFalseFn, null);
            RefreshSegments();
        }

        protected override string AmbientStatus() => observedHq == null ? "STANDING BY FOR FACTION HQ"
            : selectedPage == PageEconomy ? "TREASURY · OBSERVED RETURNS"
            : selectedPage == PageForces ? ViewTitles[(int)view]
            : "THE MANDATE · MORALE 0-100";

        private void BuildFactionSelector(AvFlow page)
        {
            AvControl[] controls = MakeButtons(page,
                new ButtonSpec("OWN FACTION", () => SelectFaction(0), AvButtonStyle.Tab, AvIcon.Shield,
                    "Show the numbers of your own faction."),
                new ButtonSpec("OPPOSITION", () => SelectFaction(1), AvButtonStyle.Tab, AvIcon.Target,
                    "Show the opposing faction's numbers. It is read from the same host data, so it is only as fresh as the last sync."));
            ownFactionButtons.Add(controls[0]);
            otherFactionButtons.Add(controls[1]);
        }

        private void RefreshFactionSelector()
        {
            string own = FactionLabel(source, "OWN FACTION");
            string other = FactionLabel(otherSource, "OPPOSITION");
            for (int i = 0; i < ownFactionButtons.Count; i++)
            {
                ownFactionButtons[i].Label = own;
                ownFactionButtons[i].Latched = selectedFaction == 0;
            }
            for (int i = 0; i < otherFactionButtons.Count; i++)
            {
                otherFactionButtons[i].Label = other;
                otherFactionButtons[i].Latched = selectedFaction == 1;
                otherFactionButtons[i].Interactable = otherSource != null;
            }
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
            Refresh(force: true);
        }

        private void RefreshSegments()
        {
            for (int i = 0; i < definitionTabs.Length; i++) definitionTabs[i].Latched = i == definitionGroup;
            viewTabs.Refresh();
            infoTabs.Refresh();
        }

        private void BuildResourcesPage(AvFlow page)
        {
            BuildFactionSelector(page);
            supplyHub = StrViewHub.Active;
            offNote = page.Add(new AvNote(page.Content, ""));

            donateSection = page.Section(AvIcon.Coins, "HELP THE COUNTRY", "FROM YOUR ALLOCATION · ONE DONATION A MINUTE");
            donateBalance = page.Add(new AvRow(page.Content));
            var donateSpecs = new AvControl.Spec[DonateShares.Length];
            for (int i = 0; i < DonateShares.Length; i++)
            {
                int share = DonateShares[i];
                donateSpecs[i] = new AvControl.Spec(DonateWords[i], () => DonateShare(share), AvButtonStyle.Default);
            }
            donateBar = page.Add(new AvButtons(page.Content, donateSpecs));

            convoySection = page.Section(AvIcon.Shield, "CONVOYS", "BOUGHT FROM YOUR ALLOCATION · A DEPOT DELIVERS");
            for (int i = 0; i < StrViewModel.MaxConvoys; i++)
            {
                int index = i;
                AvRow row = page.Add(new AvRow(page.Content));
                row.SetShown(false);
                convoyRows[i] = row;
                convoyBuy[i] = row.AddTrailing(new AvControl.Spec("BUY", () => BuyConvoy(index), AvButtonStyle.Primary));
            }
        }

        private void DonateShare(int share)
        {
            if (supplyHub == null) return;
            supplyHub.Run(StrActionKind.Donate, StrItemId.None, share);
            RequestRefresh();
        }

        private void BuyConvoy(int index)
        {
            if (supplyHub == null) return;
            supplyHub.Run(StrActionKind.BuyConvoy, StrItemId.None, index);
            RequestRefresh();
        }

        private void RefreshSupply(FactionHQ hq)
        {
            StrViewHub live = StrViewHub.Active;
            bool own = hq != null && selectedFaction == 0;
            bool str = own && live != null && ReferenceEquals(live, supplyHub) && live.Current.Built;

            offNote.SetShown(own && !str);
            if (own && !str) offNote.Set("STRATEGIC COMMAND OFF");
            donateSection.SetShown(str);
            donateBalance.SetShown(str);
            donateBar.SetShown(str);
            if (!str)
            {
                for (int i = 0; i < convoyRows.Length; i++) convoyRows[i].SetShown(false);
                convoySection.SetShown(false);
                supplyBound = null;
                return;
            }
            StrViewModel vm = live.Current;
            convoySection.SetShown(vm.Supply.RowCount > 0);
            if (ReferenceEquals(vm, supplyBound) && live.Revision == supplyRevision) return;
            supplyBound = vm; supplyRevision = live.Revision;

            StrSupplyView s = vm.Supply;
            donateBalance.Set("ALLOCATION", s.Note.Length > 0 ? s.Note : "GIVE A SHARE TO FUNDS, OR BUY A CONVOY BELOW",
                s.FundsText, AvState.Inert);
            for (int i = 0; i < DonateShares.Length; i++)
            {
                int share = DonateShares[i];
                StrAct gate = StrGate.Check(vm, StrActionKind.Donate, StrItemId.None, share);
                AvControl btn = donateBar.Controls[i];
                btn.Interactable = gate.Allowed;
                string why = gate.Allowed || string.IsNullOrEmpty(gate.Text) ? "" : " (" + gate.Text + ")";
                btn.Help = "Give " + (share == 100 ? "all" : share + "%") +
                    " of your allocation to the faction's funds. The staff pays its reinforcement waves from them." + why;
            }
            for (int i = 0; i < convoyRows.Length; i++)
            {
                bool show = i < s.RowCount && s.Rows[i] != null;
                convoyRows[i].SetShown(show);
                if (!show) continue;
                StrSupplyRow r = s.Rows[i];
                convoyRows[i].Set(r.Name, r.Detail, r.CostText + " · " + r.StateText, r.Ready ? AvState.Ready : AvState.Inert);
                StrAct gate = StrGate.Check(vm, StrActionKind.BuyConvoy, StrItemId.None, i);
                convoyBuy[i].Interactable = gate.Allowed;
                string why = gate.Allowed || string.IsNullOrEmpty(gate.Text) ? "" : " (" + gate.Text + ")";
                convoyBuy[i].Help = "Buy this group from your allocation. A depot of your side delivers it and the AI takes it to the front." + why;
            }
        }

        private void BuildForcesPage(AvFlow page)
        {
            BuildFactionSelector(page);
            factionHeader = page.Add(new FactionHeaderPart(page.Content));
            viewTabs = page.Add(AvSegmented.Strip(page.Content, ViewLabels, () => (int)view, SelectView));
            for (int i = 0; i < ViewTips.Length && i < viewTabs.Options.Length; i++)
                viewTabs.Options[i].Help = ViewTips[i];

            var classSpecs = new ButtonSpec[ClassLabels.Length];
            for (int i = 0; i < classSpecs.Length; i++)
            {
                int index = i;
                classSpecs[i] = new ButtonSpec(ClassLabels[i], () => SelectDefinitions(index), AvButtonStyle.Tab,
                    help: "List every " + ClassLabels[i].ToLowerInvariant().TrimEnd('s') + " type with its live and lost counts, busiest first.");
            }
            classBar = MakeButtonBar(page, classSpecs);
            definitionTabs = classBar.Controls;
            definitionSummary = page.Add(new AvNote(page.Content, AvTextRole.Micro));
            definitionTable = page.Add(new AvTable<UnitDefinition>(
                page.Content, page.Ticker, 10,
                new[]
                {
                    new AvColumn<UnitDefinition>("TYPE / DESIGNATION", DefinitionLabel, weight: 2.2f),
                    new AvColumn<UnitDefinition>("LIVE", DefinitionLiveText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLiveState),
                    new AvColumn<UnitDefinition>("LOST", DefinitionLostText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLostState),
                    new AvColumn<UnitDefinition>("RSV", DefinitionReserveText, fixedWidth: 56f, align: TextAlignmentOptions.MidlineRight, state: DefinitionReserveState),
                },
                rowHelp: DefinitionTooltipForObserved));
            definitionTable.EmptyText = "NO UNITS RECORDED";

            ledgerRows = new AvGauge[ClassLabels.Length];
            for (int i = 0; i < ledgerRows.Length; i++)
            {
                ledgerRows[i] = new AvGauge(page.Content, ClassLabels[i]);
                ledgerRows[i].Help = ClassLabels[i] + " in the chosen view, as a share of everything that class ever fielded.";
            }
            page.Row(ledgerRows[0], ledgerRows[1], ledgerRows[2], ledgerRows[3]);
            ApplyView();
        }

        private void SelectView(int selected)
        {
            view = (ForcesView)Mathf.Clamp(selected, 0, 4);
            ledgerDirty = true;
            ApplyView();
            RequestRefresh();
        }

        private void ApplyView()
        {
            bool live = view == ForcesView.Live;
            classBar.SetShown(live);
            definitionSummary.SetShown(live);
            definitionTable.SetShown(live);
            foreach (AvGauge g in ledgerRows) g.SetShown(!live);
        }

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
                definitionTabs[i].Label = ClassLabels[i] + "\n" + (n < 0 ? "—" : AvNum.Fixed(n, 0)) + " LIVE";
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
            int live = 0, reserves = 0;
            if (stats != null)
            {
                for (int i = 0; i < definitions.Count; i++)
                {
                    UnitDefinition d = definitions[i];
                    if (d == null) continue;
                    int current = stats.GetCurrentUnits(d);
                    int rsv = SupportedSupply(hq, d);
                    live += current;
                    reserves += rsv;
                    if (current > 0 || stats.GetLostUnits(d) > 0) shownDefinitions.Add(d);
                }
                sortStats = stats;
                shownDefinitions.Sort(definitionOrder ??= CompareDefinitions);
            }
            definitionSummary.Set(ClassLabels[definitionGroup] + " · " +
                (stats == null ? "STATISTICS UNAVAILABLE" : shownDefinitions.Count + " TYPES / " + live + " LIVE / " + reserves + " RSV"));
            definitionTable.SetItems(shownDefinitions);
        }

        private string DefinitionLiveText(UnitDefinition d) =>
            observedHq == null || observedHq.missionStatsTracker == null ? "—" : AvNum.Fixed(observedHq.missionStatsTracker.GetCurrentUnits(d), 0);

        private string DefinitionLostText(UnitDefinition d) =>
            observedHq == null || observedHq.missionStatsTracker == null ? "—" : AvNum.Fixed(observedHq.missionStatsTracker.GetLostUnits(d), 0);

        private string DefinitionReserveText(UnitDefinition d)
        {
            int rsv = SupportedSupply(observedHq, d);
            return rsv > 0 ? AvNum.Fixed(rsv, 0) : "—";
        }

        private static AvState DefinitionLiveState(UnitDefinition _) => AvState.Ready;

        private AvState DefinitionLostState(UnitDefinition d) =>
            observedHq != null && observedHq.missionStatsTracker != null && observedHq.missionStatsTracker.GetLostUnits(d) > 0
                ? AvState.Caution : AvState.Inert;

        private AvState DefinitionReserveState(UnitDefinition d) =>
            SupportedSupply(observedHq, d) > 0 ? AvState.Info : AvState.Inert;

        private string DefinitionTooltipForObserved(UnitDefinition d) => DefinitionTooltip(d, observedHq);

        private int CompareDefinitions(UnitDefinition a, UnitDefinition b)
        {
            int byLive = sortStats.GetCurrentUnits(b).CompareTo(sortStats.GetCurrentUnits(a));
            if (byLive != 0) return byLive;
            int byLost = sortStats.GetLostUnits(b).CompareTo(sortStats.GetLostUnits(a));
            return byLost != 0 ? byLost : string.Compare(a.unitName ?? a.code, b.unitName ?? b.code, StringComparison.OrdinalIgnoreCase);
        }

        private static string DefinitionLabel(UnitDefinition definition)
        {
            if (definition == null) return "UNKNOWN";
            string code = !string.IsNullOrEmpty(definition.code) ? definition.code : definition.unitName;
            return string.IsNullOrEmpty(code) ? "UNIT" : code.ToUpperInvariant();
        }

        private static string DefinitionTooltip(UnitDefinition definition, FactionHQ hq)
        {
            if (definition == null) return "UNIT";
            string full = !string.IsNullOrEmpty(definition.unitName) ? definition.unitName : definition.code;
            return (full ?? "UNIT").ToUpperInvariant() + " · " + DefinitionDetail(definition, hq);
        }

        private static string DefinitionDetail(UnitDefinition definition, FactionHQ hq)
        {
            if (definition == null || hq == null || hq.missionStatsTracker == null) return "—";
            return AvNum.Fixed(hq.missionStatsTracker.GetCurrentUnits(definition), 0) + " LIVE  ·  " +
                   AvNum.Fixed(hq.missionStatsTracker.GetLostUnits(definition), 0) + " LOST";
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

        private void RefreshLedger(FactionHQ hq)
        {
            if (ledgerRows == null) return;
            if (hq.missionStatsTracker == null)
            {
                if (ledgerShowsData || ledgerDirty)
                    for (int i = 0; i < ledgerRows.Length; i++) ledgerRows[i].Set(0f, "—", AvState.Inert);
                ledgerShowsData = ledgerDirty = false;
                return;
            }
            MissionStatsTracker.TypeStat category = view == ForcesView.Losses || view == ForcesView.Reserves
                ? hq.missionStatsTracker.units : view == ForcesView.Value ? hq.missionStatsTracker.value : hq.missionStatsTracker.manpower;
            ledgerValues[0] = category.buildings;
            ledgerValues[1] = category.vehicles;
            ledgerValues[2] = category.ships;
            ledgerValues[3] = category.aircraft;
            bool reserves = view == ForcesView.Reserves, losses = view == ForcesView.Losses;
            bool same = ledgerShowsData && !ledgerDirty;
            for (int i = 0; i < ledgerRows.Length; i++)
            {
                MissionStatsTracker.Stat stat = ledgerValues[i];
                float value = reserves ? ReserveCount(hq, i) : (losses ? stat.lost : stat.current);
                float denominator = reserves ? Mathf.Max(1f, value + stat.current) : Mathf.Max(1f, stat.total);
                chartPrimary[i] = value;
                ledgerFraction[i] = Mathf.Clamp01(losses ? stat.lost / denominator : value / denominator);
                if (chartPrimary[i] != lastPrimary[i] || ledgerFraction[i] != lastFraction[i]) same = false;
            }
            if (same) return;
            ledgerShowsData = true;
            ledgerDirty = false;
            for (int i = 0; i < ledgerRows.Length; i++)
            {
                lastPrimary[i] = chartPrimary[i]; lastFraction[i] = ledgerFraction[i];
                ledgerRows[i].Set(ledgerFraction[i],
                    view == ForcesView.Value ? AvNum.Money(chartPrimary[i]) : AvNum.Fixed(chartPrimary[i], 0),
                    losses ? AvState.Caution : AvState.Ready);
            }
        }

        private static int ReserveCount(FactionHQ hq, int group)
        {
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (hq == null || encyclopedia == null) return 0;
            int total = 0;
            IReadOnlyList<UnitDefinition> list = ClassGroup(encyclopedia, group);
            if (list != null)
                for (int i = 0; i < list.Count; i++) total += SupportedSupply(hq, list[i]);
            return total;
        }

        private static int SupportedSupply(FactionHQ hq, UnitDefinition definition)
        {
            if (hq == null || definition == null) return 0;
            if (!(definition is AircraftDefinition) && !(definition is VehicleDefinition)) return 0;
            return Mathf.Max(0, hq.GetUnitSupply(definition));
        }

        private void BuildStatusPage(AvFlow page)
        {
            BuildFactionSelector(page);
            mandateStrip = page.Add(new MandateStrip(page.Content));
            moraleBar = mandateStrip.Bar;
            mandateHeadline = mandateStrip.Headline;
            mandateEffect = mandateStrip.Effect;
            moraleBar.Set(0f, "—", AvState.Inert);
            mandateHeadline.Set("AWAITING HOST");
            mandateEffect.Set("—");
            moraleBar.Help = "Morale: the host's 0-100 mandate. It starts at 50; authored events and contract results move it, " +
                             "and it scales contract money and XP.";

            infoTabs = page.Add(AvSegmented.Strip(page.Content, new[] { "AIRBASES", "PLAYERS" },
                () => infoMode == InfoMode.Airbases ? 0 : 1, SelectInfo));
            infoTabs.Options[0].Help = "List the faction's airbases with their operational state and aircraft count.";
            infoTabs.Options[1].Help = "List the players on this faction with their craft and score.";
            directorySummary = page.Add(new AvNote(page.Content, AvTextRole.DataSmall));
            infoGrid = AddGrid(page, 1, 12, readOnly: true, rowHeight: 40f);
        }

        private static int BandOf(float morale) => morale >= 80f ? 0 : morale >= 50f ? 1 : morale >= 25f ? 2 : 3;

        private void SelectInfo(int selected)
        {
            infoMode = selected == 0 ? InfoMode.Airbases : InfoMode.Players;
            infoNext = 0f;
            infoGrid.ResetPage();
            RequestRefresh();
        }

        private void RefreshPolitics(FactionHQ hq)
        {
            bool known = TheaterState.TryGetShownMorale(hq.GetInstanceID(), out float morale, out float multiplier);
            mandateStrip.SetSeal(hq.faction == null ? null : hq.faction.factionColorLogo);
            AvState state = !known ? AvState.Inert : morale >= 50f ? AvState.Ready : AvState.Caution;
            mandateHeadline.Set(known ? BandNames[BandOf(morale)] : "REPORT UNAVAILABLE", state);
            int percent = known ? Mathf.RoundToInt((multiplier - 1f) * 100f) : 0;
            moraleBar.Set(known ? Mathf.Clamp01(morale / 100f) : 0f,
                known ? AvNum.Fixed(morale, 1) + " / 100" : "—", state);
            mandateEffect.Set(known ? "CONTRACTS " + AvNum.Signed(percent, 0) + "% MONEY / XP" : "—");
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
                    infoRows.Add(MfdAirbaseFormatter.Format(airbase).ToUpperInvariant());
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
                        ? player.Aircraft.definition.unitName : "NO ACTIVE CRAFT";
                    Sprite icon = player.Aircraft != null && player.Aircraft.definition != null
                        ? player.Aircraft.definition.mapIcon : null;
                    infoRows.Add(player.ToString().ToUpperInvariant());
                    infoSubs.Add(craft.ToUpperInvariant() + "  ·  SCORE " + AvNum.Fixed(player.PlayerScore, 1));
                    infoIcons.Add(icon);
                }
            }

            directorySummary.Set(infoRows.Count + (infoMode == InfoMode.Airbases ? " AIRBASES" : " PLAYERS · SCORE ORDER"));
            if (infoRows.Count == 0)
            {
                infoRows.Add(infoMode == InfoMode.Airbases ? "NO ACTIVE AIRBASES" : "NO ACTIVE PLAYERS");
                infoSubs.Add("—");
                infoIcons.Add(null);
            }

            infoGrid.SetData(infoRows.Count, infoLabelFn, alwaysFalseFn, noopClickFn,
                icons: infoIconFn, subs: infoSubFn);
        }

        private sealed class MandateStrip : AvPart
        {
            private const float Inset = 10f, FlagSize = 40f;
            private readonly AvFrame frame;
            private readonly Image flag;
            public readonly AvNote Headline, Effect;
            public readonly AvHazardBar Bar;
            private AvSlot lastSlot;
            private bool placed;

            public MandateStrip(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Mandate");
                frame = AvLay.Framed(Rect, "Frame", AvChamfer.Diagonal(6f), AvTheme.Surface, AvTheme.Hairline);
                AvLay.Fill(frame.rectTransform);
                frame.Bracket = 8f;
                flag = AvLay.Solid(Rect, "Flag", Color.white);
                flag.preserveAspect = true;
                flag.enabled = false;
                Headline = new AvNote(Rect, AvTextRole.Head, true);
                Effect = new AvNote(Rect, AvTextRole.Prose);
                Bar = new AvHazardBar(Rect, "MORALE");
                Restyle();
            }

            private float FlagSpace => flag.enabled ? FlagSize + 8f : 0f;

            public void SetSeal(Sprite sprite)
            {
                bool on = sprite != null;
                flag.sprite = sprite;
                if (flag.enabled == on) return;
                flag.enabled = on;
                if (placed) Place(lastSlot);
                Changed();
            }

            private float RowHeight(float w) =>
                Mathf.Max(flag.enabled ? FlagSize : 0f, Headline.Measure(w - FlagSpace) + 2f + Effect.Measure(w - FlagSpace));

            public override float Measure(float width)
            {
                float w = width - 2f * Inset;
                return 8f + RowHeight(w) + 6f + Bar.Measure(w) + 8f;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastSlot = s; placed = true;
                float w = s.W - 2f * Inset, tx = Inset + FlagSpace, tw = w - FlagSpace, row = RowHeight(w);
                AvLay.Place(flag.rectTransform, Inset, 8f, FlagSize, FlagSize);
                float hh = Headline.Measure(tw), eh = Effect.Measure(tw);
                float y = 8f + Mathf.Max(0f, (row - hh - 2f - eh) * 0.5f);
                Headline.Place(new AvSlot(tx, y, tw, hh));
                Effect.Place(new AvSlot(tx, y + hh + 2f, tw, eh));
                Bar.Place(new AvSlot(Inset, 8f + row + 6f, w, Bar.Measure(w)));
            }

            public override void Restyle()
            {
                AvStyle c = AvStyleHost.FuiStyle("card");
                frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.Surface), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
                frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
                frame.SetVerticesDirty();
                Headline?.Restyle(); Effect?.Restyle(); Bar?.Restyle();
            }
        }

        private sealed class FactionHeaderPart : AvPart
        {
            private const float LogoSize = 26f, TextX = 34f;
            private readonly TMP_Text name, subtitle;
            private AvSlot lastSlot;
            private bool placed;

            public FactionHeaderPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "FactionHeader");
                Logo = AvLay.Solid(Rect, "Logo", Color.white);
                Logo.preserveAspect = true;
                Logo.enabled = false;
                name = AvText.Make(Rect, "Name", AvTextRole.Label, "SYNCING FACTION", TextAlignmentOptions.TopLeft, true);
                subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.Micro, "LIVE THEATER ORDER OF BATTLE",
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

            public void Set(string factionName, string extended)
            {
                if (AvText.Set(name, factionName)) Changed();
                if (AvText.Set(subtitle, extended)) Changed();
            }

            private float Indent => Logo.enabled ? TextX : 0f;

            public override float Measure(float width)
            {
                float w = width - Indent;
                return Mathf.Max(Logo.enabled ? LogoSize : 0f,
                    AvText.Height(name, w) + (subtitle.text.Length > 0 ? 2f + AvText.Height(subtitle, w) : 0f));
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastSlot = s; placed = true;
                float w = s.W - Indent, nh = AvText.Height(name, w);
                AvLay.Place(Logo.rectTransform, 0f, 0f, LogoSize, LogoSize);
                AvLay.Place(name, Indent, 0f, w, nh);
                AvLay.Show(subtitle, subtitle.text.Length > 0);
                AvLay.Place(subtitle, Indent, nh + 2f, w, AvText.Height(subtitle, w));
            }

            public override void Restyle()
            {
                name.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
                subtitle.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            }
        }
    }
}
