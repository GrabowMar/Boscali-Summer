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
using BoscaliSummer.Features.Command.Presentation.Str;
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

        private readonly InfoPanel_Faction source, otherSource;
        private readonly List<UnitDefinition> definitions = new List<UnitDefinition>();
        private readonly List<UnitDefinition> shownDefinitions = new List<UnitDefinition>(48);
        private readonly float[] ledgerFraction = new float[4], lastFraction = new float[4], lastPrimary = new float[4], chartPrimary = new float[4];
        private readonly int[] shownLive = { -2, -2, -2, -2 };
        private readonly List<string> infoRows = new List<string>(), infoSubs = new List<string>();
        private readonly List<Sprite> infoIcons = new List<Sprite>();
        private readonly List<AvControl> ownFactionButtons = new List<AvControl>(4), otherFactionButtons = new List<AvControl>(4);
        private readonly MissionStatsTracker.Stat[] ledgerValues = new MissionStatsTracker.Stat[4];

        private UnitRosterPart definitionGrid;
        private MfdPagingGrid infoGrid;
        private AvControl[] definitionTabs;
        private AvButtons classBar;
        private ChoiceRow viewTabs;
        private AvSegmented infoTabs;
        private MandateStrip mandateStrip;
        private FactionHeaderPart factionHeader;
        private AvGauge[] ledgerRows;
        private AvNote directorySummary, mandateHeadline, mandateEffect, moneyNote, offNote;
        private AvHazardBar moraleBar;
        private FacPolitics politics;
        private FacStockPart stockPart;
        private FacPlantsPart plantsPart;
        private FacForcePart forcePart;

        private readonly List<AvPart> nationPoliticsParts = new List<AvPart>(2), nationEconomyParts = new List<AvPart>(8), mandateParts = new List<AvPart>(3);
        private readonly List<StrPart> supplyParts = new List<StrPart>(12), nationSupplyParts = new List<StrPart>(6);
        private readonly StrControls supplyControls = new StrControls();
        private IStrHub supplyHub;
        private StrViewModel supplyBound;
        private AvSection donateSection, convoySection;

        private int selectedFaction, definitionGroup, definitionSignature, supplyRevision = -1, supplyKey, selectedPage;
        private bool definitionsLoaded, definitionsDirty = true, ledgerDirty = true, ledgerShowsData, emptyApplied, nationApplied, nationOn, nationOnShown, supplyNation;
        private float infoNext;
        private ForcesView view;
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
                definitionGrid.ResetPage();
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

            RefreshNation(hq);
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
            RefreshNation(null);
            RefreshSupply(null);
            factionHeader.Set("NO RETURN FROM FACTION HQ", "Standing by for the selected faction and its live mission data.");
            factionHeader.SetLogo(null);
            shownDefinitions.Clear();
            definitionGrid.Set(shownDefinitions, null, ClassLabels[definitionGroup], "STATISTICS UNAVAILABLE");
            SetForceTotals(null);
            foreach (AvGauge row in ledgerRows) row.Set(0f, "—", AvState.Inert);
            ledgerShowsData = false;
            mandateHeadline.Set("REPORT UNAVAILABLE");
            mandateEffect.Set("CONTRACT EFFECT / UNAVAILABLE");
            mandateStrip.SetSeal(null);
            moraleBar.Set(0f, "—", AvState.Inert);
            directorySummary.Set("UNAVAILABLE");
            infoGrid.SetData(0, _ => "", _ => false, null);
            RefreshSegments();
        }

        protected override string AmbientStatus() => observedHq == null ? "STANDING BY FOR FACTION HQ"
            : selectedPage == PageEconomy ? "TREASURY · OBSERVED RETURNS"
            : selectedPage == PageForces ? ViewTitles[(int)view]
            : nationOn ? "POLITICS · WAR SUPPORT AND THE CABINET" : "THE MANDATE · MORALE 0-100";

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

        private void AddSupply(AvFlow page, StrPart part, bool nation)
        {
            page.Add(part);
            part.SetShown(false);
            (nation ? nationSupplyParts : supplyParts).Add(part);
        }

        private T AddNationPart<T>(AvFlow page, T part) where T : AvPart
        {
            page.Add(part);
            nationEconomyParts.Add(part);
            return part;
        }

        private void BuildResourcesPage(AvFlow page)
        {
            BuildFactionSelector(page);
            supplyHub = StrViewHub.Active;

            nationEconomyParts.Add(page.Section(AvIcon.Coins, "FUNDS", "WHAT THE COUNTRY HAS TO SPEND"));
            moneyNote = AddNationPart(page, new AvNote(page.Content, AvTextRole.DataSmall, true));
            nationEconomyParts.Add(page.Section(AvIcon.BuildingFactory, "PRODUCTION", "THE STAFF RUNS THE PLANTS · FAVOUR ONE ARM"));
            AddSupply(page, new StrNationReply(page.Content, supplyControls, supplyHub), true);
            for (int i = 0; i < StrNationView.MaxLines; i++) AddSupply(page, new StrLineRowPart(page.Content, supplyControls, supplyHub, i), true);
            nationEconomyParts.Add(page.Section(AvIcon.Tank, "STOCK", "WHAT THE FACTION CAN FIELD NOW"));
            stockPart = AddNationPart(page, new FacStockPart(page.Content));
            nationEconomyParts.Add(page.Section(AvIcon.BuildingFactory, "PLANTS", "FACTORIES AND FREE SLOTS"));
            plantsPart = AddNationPart(page, new FacPlantsPart(page.Content));
            AddSupply(page, new StrConstructionRow(page.Content, supplyControls, supplyHub), true);
            AddSupply(page, new StrBuildRow(page.Content, supplyControls, supplyHub), true);
            nationEconomyParts.Add(page.Section(AvIcon.Scale, "POLICIES", "HOW HARD THE COUNTRY WORKS"));
            AddSupply(page, new StrPolicyRow(page.Content, supplyControls, supplyHub, StrPolicyRow.Kind.Economy), true);
            nationEconomyParts.Add(page.Section(AvIcon.ListDetails, "IN FORCE", "POLICIES AND OUTPUT"));
            forcePart = AddNationPart(page, new FacForcePart(page.Content));
            foreach (AvPart p in nationEconomyParts) p.SetShown(false);
            offNote = page.Add(new AvNote(page.Content, ""));

            donateSection = page.Section(AvIcon.Coins, "HELP THE COUNTRY", "FROM YOUR ALLOCATION · ONE DONATION A MINUTE");
            AddSupply(page, new StrDonateRow(page.Content, supplyControls, supplyHub), false);
            convoySection = page.Section(AvIcon.Shield, "CONVOYS", "BOUGHT FROM YOUR ALLOCATION · A DEPOT DELIVERS");
            for (int i = 0; i < StrViewModel.MaxConvoys; i++) AddSupply(page, new StrConvoyRow(page.Content, supplyControls, supplyHub, i), false);
        }

        private void RefreshSupply(FactionHQ hq)
        {
            StrViewHub live = StrViewHub.Active;
            bool own = hq != null && selectedFaction == 0;
            bool str = own && live != null && ReferenceEquals(live, supplyHub) && live.Current.Built;
            int key = StrNation.Refresh();
            bool nation = str && IsLocalFaction(hq) && StrNation.Active;

            bool off = own && (!str || !StrNation.Active);
            offNote.SetShown(off);
            if (off) offNote.Set(!str ? "STRATEGIC COMMAND OFF" : "NATION OFF");
            donateSection.SetShown(str);
            if (!nation) foreach (StrPart p in nationSupplyParts) p.SetShown(false);
            if (!str)
            {
                foreach (StrPart p in supplyParts) p.SetShown(false);
                convoySection.SetShown(false);
                supplyBound = null;
                return;
            }
            StrViewModel vm = live.Current;
            convoySection.SetShown(vm.Supply.RowCount > 0);
            if (ReferenceEquals(vm, supplyBound) && live.Revision == supplyRevision && key == supplyKey && nation == supplyNation) return;
            supplyBound = vm; supplyRevision = live.Revision; supplyKey = key; supplyNation = nation;
            supplyControls.Clear();
            StrNation.Fill();
            foreach (StrPart p in supplyParts) { p.SetShown(true); p.Bind(vm); }
            if (nation) foreach (StrPart p in nationSupplyParts) { p.SetShown(true); p.Bind(vm); }
        }

        private void BuildForcesPage(AvFlow page)
        {
            BuildFactionSelector(page);
            factionHeader = page.Add(new FactionHeaderPart(page.Content));
            viewTabs = new ChoiceRow(page, ViewLabels, () => (int)view, SelectView, ViewTips);

            var classSpecs = new ButtonSpec[ClassLabels.Length];
            for (int i = 0; i < classSpecs.Length; i++)
            {
                int index = i;
                classSpecs[i] = new ButtonSpec(ClassLabels[i], () => SelectDefinitions(index), AvButtonStyle.Tab,
                    help: "List every " + ClassLabels[i].ToLowerInvariant().TrimEnd('s') + " type with its live and lost counts, busiest first.");
            }
            classBar = MakeButtonBar(page, classSpecs);
            definitionTabs = classBar.Controls;
            definitionGrid = page.Add(new UnitRosterPart(page.Content));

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
            definitionGrid.SetShown(live);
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
            int live = 0;
            if (stats != null)
            {
                for (int i = 0; i < definitions.Count; i++)
                {
                    UnitDefinition d = definitions[i];
                    if (d == null) continue;
                    int current = stats.GetCurrentUnits(d);
                    live += current;
                    if (current > 0 || stats.GetLostUnits(d) > 0) shownDefinitions.Add(d);
                }
                sortStats = stats;
                shownDefinitions.Sort(definitionOrder ??= CompareDefinitions);
            }
            definitionGrid.Set(shownDefinitions, hq, ClassLabels[definitionGroup] + " · LIVE / LOST",
                stats == null ? "STATISTICS UNAVAILABLE" : shownDefinitions.Count + " TYPES / " + live + " LIVE");
        }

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
            definitionGrid?.ResetPage();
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
            politics = new FacPolitics(page, nationPoliticsParts);
            foreach (AvPart p in nationPoliticsParts) p.SetShown(false);
            mandateStrip = page.Add(new MandateStrip(page.Content));
            mandateParts.Add(mandateStrip);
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
            mandateStrip.Changed();
        }

        private void RefreshNation(FactionHQ hq)
        {
            NationView v = TheaterState.NationActive ? TheaterState.LocalNation : null;
            bool on = selectedFaction == 0 && IsLocalFaction(hq) && v != null;
            nationOn = on;
            if (!nationApplied || on != nationOnShown)
            {
                nationApplied = true; nationOnShown = on;
                foreach (AvPart p in nationEconomyParts) p.SetShown(on);
                foreach (AvPart p in nationPoliticsParts) p.SetShown(on);
                foreach (AvPart p in mandateParts) p.SetShown(!on);
            }
            if (!on) return;
            if (selectedPage == PageEconomy)
            {
                moneyNote.Set("FUNDS " + AvNum.Thousands(Mathf.Round(v.Funds)) + "   ·   NEW FACTORY " +
                              AvNum.Thousands(Mathf.Round(v.FactoryCost)) + "   ·   OUTPUT x" + AvNum.Fixed(v.Output, 2));
                stockPart.Set(v);
                plantsPart.Set(v);
                forcePart.Set(v);
            }
            else if (selectedPage == PagePolitics) politics.Set();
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
            directorySummary.Changed();
            if (infoRows.Count == 0)
            {
                infoRows.Add(infoMode == InfoMode.Airbases ? "NO ACTIVE AIRBASES" : "NO ACTIVE PLAYERS");
                infoSubs.Add("—");
                infoIcons.Add(null);
            }

            infoGrid.SetData(infoRows.Count, i => infoRows[i], _ => false, _ => { },
                icons: i => infoIcons[i], subs: i => infoSubs[i]);
        }

        private static bool IsLocalFaction(FactionHQ hq) =>
            hq != null && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.HQ == hq;

        private abstract class FramedPart : AvPart
        {
            protected const float Inset = 10f;
            private readonly AvFrame frame;

            protected FramedPart(RectTransform parent, string name)
            {
                Rect = AvLay.Child(parent, name);
                frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f));
                AvLay.Fill(frame.rectTransform);
                frame.Bracket = 8f;
            }

            public override void Restyle()
            {
                AvStyle c = AvStyleHost.FuiStyle("card");
                frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.Surface), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
                frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
                frame.SetVerticesDirty();
            }
        }

        private sealed class UnitRosterPart : FramedPart
        {
            private const int Capacity = 20;
            private const float RowHeight = 28f, HeaderHeight = 58f, TotalHeight = 26f, FooterHeight = 28f;
            private static readonly (string Heading, string Name, float XFrac, float WFrac)[] NumCols =
            {
                ("LIVE", "Live", .57f, .12f),
                ("LOST", "Lost", .71f, .12f),
                ("RSV", "ReserveOrShare", .85f, .15f),
            };

            private sealed class RosterRow
            {
                public readonly RectTransform Rect;
                public readonly Image Icon;
                public readonly TMP_Text Name;
                public readonly TMP_Text[] Cols = new TMP_Text[3];
                public readonly AvStepProgress Bar;

                public RosterRow(RectTransform parent, int index)
                {
                    Rect = AvLay.Child(parent, "Record " + index);
                    Icon = AvLay.Solid(Rect, "Symbol", AvTheme.Dim);
                    Icon.preserveAspect = true;
                    Name = AvText.Make(Rect, "Type", AvTextRole.Label);
                    AvText.Fit(Name, true);
                    for (int c = 0; c < 3; c++)
                    {
                        Cols[c] = AvText.Make(Rect, NumCols[c].Name, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                        AvText.Fit(Cols[c], false);
                    }
                    Bar = new AvStepProgress(Rect, "RecordedLossShare");
                }
            }

            private readonly TMP_Text title, summary, columns, pageText, empty, totalName;
            private readonly TMP_Text[] headings = new TMP_Text[3], totalCols = new TMP_Text[3];
            private readonly Image totalRule;
            private readonly RosterRow[] rows = new RosterRow[Capacity];
            private readonly AvControl previous, next;
            private int count, page, visible = 4;
            private Func<int, string> nameAt, helpAt;
            private Func<int, Sprite> iconAt;
            private Func<int, int> liveAt, lostAt, reserveAt;

            public UnitRosterPart(RectTransform parent) : base(parent, "UnitRoster")
            {
                title = AvText.Make(Rect, "Title", AvTextRole.Label);
                summary = AvText.Make(Rect, "Summary", AvTextRole.Micro);
                columns = AvText.Make(Rect, "Columns", AvTextRole.Micro, "TYPE / DESIGNATION");
                for (int c = 0; c < 3; c++)
                    headings[c] = AvText.Make(Rect, NumCols[c].Heading + "Heading", AvTextRole.Micro, NumCols[c].Heading, TextAlignmentOptions.MidlineRight);
                for (int i = 0; i < Capacity; i++) rows[i] = new RosterRow(Rect, i);
                empty = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall);
                totalRule = AvLay.Solid(Rect, "TotalRule", AvTheme.Hairline);
                totalName = AvText.Make(Rect, "TotalName", AvTextRole.Label, "CLASS TOTAL");
                AvText.Fit(totalName, false);
                for (int c = 0; c < 3; c++)
                {
                    totalCols[c] = AvText.Make(Rect, "Total" + NumCols[c].Heading, AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                    AvText.Fit(totalCols[c], false);
                }
                previous = AvControl.Make(Rect, new AvControl.Spec("PREV", () => { page--; Render(); }));
                next = AvControl.Make(Rect, new AvControl.Spec("NEXT", () => { page++; Render(); }));
                pageText = AvText.Make(Rect, "Page", AvTextRole.Micro, "", TextAlignmentOptions.Midline);
                Restyle();
            }

            public void ResetPage() => page = 0;

            public void Set(IList<UnitDefinition> entries, FactionHQ hq, string heading, string detail)
            {
                bool known = hq != null && hq.missionStatsTracker != null && Encyclopedia.i != null;
                SetRecords(entries.Count, i => DefinitionLabel(entries[i]),
                    i => DefinitionTooltip(entries[i], hq), i => entries[i] != null ? entries[i].mapIcon : null,
                    i => known && entries[i] != null ? hq.missionStatsTracker.GetCurrentUnits(entries[i]) : -1,
                    i => known && entries[i] != null ? hq.missionStatsTracker.GetLostUnits(entries[i]) : -1,
                    i => known && (entries[i] is AircraftDefinition || entries[i] is VehicleDefinition)
                        ? SupportedSupply(hq, entries[i]) : -1, heading, detail);
            }

            public void SetRecords(int count, Func<int, string> name, Func<int, string> help,
                Func<int, Sprite> icon, Func<int, int> current, Func<int, int> lostCount,
                Func<int, int> reserves, string heading, string detail)
            {
                bool resized = this.count != count;
                this.count = count; nameAt = name; helpAt = help; iconAt = icon;
                liveAt = current; lostAt = lostCount; reserveAt = reserves;
                title.text = heading; summary.text = detail;
                Render();
                if (resized) Changed();
            }

            private void Render()
            {
                int pages = Mathf.Max(1, (count + visible - 1) / visible);
                page = Mathf.Clamp(page, 0, pages - 1);
                empty.text = summary.text.Contains("UNAVAILABLE") ? "AWAITING MISSION STATISTICS" : "NONE FIELDED OR LOST";
                AvLay.Show(empty, count == 0);
                for (int r = 0; r < Capacity; r++)
                {
                    int at = page * visible + r;
                    bool shown = r < visible && at < count;
                    RosterRow row = rows[r];
                    AvLay.Show(row.Rect, shown);
                    if (!shown)
                    {
                        row.Name.text = row.Cols[0].text = row.Cols[1].text = row.Cols[2].text = "";
                        row.Icon.enabled = false;
                        row.Bar.SetProgress(0, 1);
                        AvHelpTip.Attach(row.Name.gameObject, "");
                        continue;
                    }
                    int current = liveAt(at), dead = lostAt(at), reserve = reserveAt(at);
                    bool known = current >= 0 && dead >= 0;
                    row.Name.text = nameAt(at);
                    row.Cols[0].text = known ? AvNum.Fixed(current, 0) : "\u2014";
                    row.Cols[1].text = known ? AvNum.Fixed(dead, 0) : "\u2014";
                    row.Cols[1].color = known && dead > 0 ? AvTheme.Warning : AvTheme.Dim;
                    row.Cols[2].text = known && reserve >= 0 ? AvNum.Fixed(reserve, 0) : "\u2014";
                    row.Icon.sprite = iconAt(at);
                    row.Icon.enabled = row.Icon.sprite != null;
                    row.Bar.SetProgress(Mathf.Max(0, dead), Mathf.Max(1, current + dead));
                    AvHelpTip.Attach(row.Name.gameObject, helpAt(at) +
                        ". Strip: lost / (live + lost), recorded mission accounting. RSV: current mobile reserve supply; dash means not applicable.");
                }
                RenderTotals();
                previous.Interactable = page > 0;
                next.Interactable = page + 1 < pages;
                pageText.text = "PAGE " + (page + 1) + "/" + pages + " · " + count + " TYPES";
            }

            private void RenderTotals()
            {
                int sumLive = 0, sumLost = 0, sumReserve = 0, known = 0, reserveKnown = 0;
                for (int at = 0; at < count; at++)
                {
                    int current = liveAt(at), dead = lostAt(at), reserve = reserveAt(at);
                    if (current < 0 || dead < 0) continue;
                    known++; sumLive += current; sumLost += dead;
                    if (reserve >= 0) { reserveKnown++; sumReserve += reserve; }
                }
                bool any = known > 0, shownTotals = count > 0;
                totalCols[0].text = any ? AvNum.Fixed(sumLive, 0) : "\u2014";
                totalCols[1].text = any ? AvNum.Fixed(sumLost, 0) : "\u2014";
                totalCols[1].color = any && sumLost > 0 ? AvTheme.Warning : AvTheme.Dim;
                totalCols[2].text = any && reserveKnown > 0 ? AvNum.Fixed(sumReserve, 0) : "\u2014";
                AvLay.Show(totalRule, shownTotals);
                AvLay.Show(totalName, shownTotals);
                for (int c = 0; c < 3; c++) AvLay.Show(totalCols[c], shownTotals);
            }

            private static void PlaceNumCols(TMP_Text[] targets, float baseX, float y, float w, float h)
            {
                for (int c = 0; c < 3; c++)
                    AvLay.Place(targets[c], baseX + w * NumCols[c].XFrac, y, w * NumCols[c].WFrac, h);
            }

            public override float Measure(float width) =>
                HeaderHeight + Mathf.Clamp(count, 4, Capacity) * RowHeight + TotalHeight + FooterHeight;

            public override void Place(AvSlot slot)
            {
                base.Place(slot);
                float w = slot.W - 2f * Inset, room = slot.H - HeaderHeight - TotalHeight - FooterHeight;
                visible = Mathf.Clamp(Mathf.FloorToInt(room / RowHeight), 4, Capacity);
                float pitch = Mathf.Clamp(room / visible, RowHeight, RowHeight * 1.4f);
                AvLay.Place(title, Inset, 7f, w, 18f);
                AvLay.Place(summary, Inset, 25f, w, 14f);
                AvLay.Place(columns, Inset, 41f, w * .58f, 14f);
                PlaceNumCols(headings, Inset, 41f, w, 14f);

                for (int i = 0; i < Capacity; i++)
                {
                    float textH = pitch - 3f;
                    RosterRow row = rows[i];
                    AvLay.Place(row.Rect, Inset, HeaderHeight + i * pitch, w, pitch);
                    AvLay.Place(row.Icon.rectTransform, 0, (textH - 18f) * .5f, 18f, 18f);
                    AvLay.Place(row.Name, 25f, 0, w * .56f - 25f, textH);
                    PlaceNumCols(row.Cols, 0f, 0f, w, textH);
                    AvLay.Place(row.Bar.Rect, 25f, pitch - 2f, w - 25f, 2f);
                }
                AvLay.Place(empty, Inset + 25f, HeaderHeight, w - 25f, pitch - 3f);
                float ty = HeaderHeight + visible * pitch + 2f;
                AvLay.Place(totalRule.rectTransform, Inset, ty, w, 1f);
                AvLay.Place(totalName, Inset + 25f, ty + 2f, w * .56f - 25f, TotalHeight - 4f);
                PlaceNumCols(totalCols, Inset, ty + 2f, w, TotalHeight - 4f);
                float y = slot.H - FooterHeight;
                AvLay.Place(previous.Rect, Inset, y, 54f, 22f);
                AvLay.Place(next.Rect, slot.W - Inset - 54f, y, 54f, 22f);
                AvLay.Place(pageText, Inset + 58f, y, w - 116f, 22f);
                Render();
            }

            public override void Restyle()
            {
                base.Restyle();
                if (title == null) return;
                title.color = AvTheme.RailInfo;
                summary.color = columns.color = pageText.color = totalCols[2].color = AvTheme.Dim;
                empty.color = totalName.color = totalCols[0].color = AvTheme.TextPrimary;
                totalRule.color = AvTheme.Hairline;
                for (int c = 0; c < 3; c++) headings[c].color = AvTheme.Dim;
                for (int i = 0; i < Capacity; i++)
                {
                    rows[i].Name.color = rows[i].Cols[0].color = AvTheme.TextPrimary;
                    rows[i].Cols[2].color = AvTheme.Dim;
                    rows[i].Bar.Paint(AvTheme.Warning, AvTheme.Hairline.WithAlpha(.4f));
                }
                previous.Restyle(); next.Restyle();
                Render();
            }
        }

        private sealed class MandateStrip : FramedPart
        {
            private const float FlagSize = 40f;
            private readonly Image flag;
            public readonly AvNote Headline, Effect;
            public readonly AvHazardBar Bar;
            private AvSlot lastSlot;
            private bool placed;

            public MandateStrip(RectTransform parent) : base(parent, "Mandate")
            {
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
                base.Restyle();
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
