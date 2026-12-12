using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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
    // FAC MFD: ECONOMY (treasury, production stock, donations, convoys), POLITICS (mandate, cabinet, doctrine),
    // WAR EFFORT (value, losses, order of battle, airbases and players). The header picks own faction or the opposition.
    private sealed partial class FactionPresenter : Presenter
    {
        private enum InfoMode { Airbases, Players }

        private const int PageEconomy = 0, PagePolitics = 1, PageWarEffort = 2;
        private const int CabinetChoices = 3;

        private static readonly string[] ClassLabels = { MfdStrings.Faction.Buildings, MfdStrings.Faction.Vehicles, MfdStrings.Faction.Ships, MfdStrings.Faction.Aircraft };
        private static readonly string[] BandNames =
            { MfdStrings.Faction.MobilizedHomeFront, MfdStrings.Faction.SteadfastMandate, MfdStrings.Faction.WarWeary, MfdStrings.Faction.CabinetInCrisis };
        private static readonly int[] DonateShares = { 10, 25, 50, 100 };
        private static readonly string[] DonateWords = { "10%", "25%", "50%", MfdStrings.Faction.All };

        private readonly InfoPanel_Faction source, otherSource;
        private readonly List<UnitDefinition> definitions = new List<UnitDefinition>();
        private readonly List<UnitDefinition> shownDefinitions = new List<UnitDefinition>(48);
        private readonly List<UnitDefinition> stock = new List<UnitDefinition>(32);
        private readonly int[] shownLive = { -2, -2, -2, -2 };
        private readonly List<string> infoRows = new List<string>(), infoSubs = new List<string>();
        private readonly List<Sprite> infoIcons = new List<Sprite>();

        private FactionSelectorPart factionSelector;

        private TreasuryLedger economyStats;
        private AvNote offNote;
        private IStrHub supplyHub;
        private StrViewModel supplyBound;
        private AvSection donateSection, convoySection;
        private AllocationDonateCard donateCard;
        private ConvoyDeckPart convoyDeck;
        private ReserveStockTable stockTable;

        private MandateStrip mandateStrip;
        private AvSection cabinetSection, doctrineSection;
        private StrCardBanner cabinetBanner;
        private readonly AvButtons[] cabinetChoices = new AvButtons[CabinetChoices];
        private AvNote cabinetNote;
        private AvRow doctrineRow;
        private AvControl doctrineChange;

        private FactionHeaderPart factionHeader;
        private FactionEffortKpiDeck effortStats;
        private AvControl[] definitionTabs;
        private AvNote definitionSummary, directorySummary;
        private AvTable<UnitDefinition> definitionTable;
        private AvSegmented infoTabs;
        private MfdPagingGrid infoGrid;

        private int selectedFaction, selectedPage, definitionGroup, definitionSignature, supplyRevision = -1, cabinetSerial, mutedZeroGen = -1;
        private string mutedZeroText = "0";
        private bool definitionsLoaded, definitionsDirty = true, emptyApplied;
        private float slowNext;
        private WarDoctrine boundDoctrine = (WarDoctrine)255;
        private InfoMode infoMode;
        private MissionStatsTracker sortStats;
        private Comparison<UnitDefinition> definitionOrder, stockOrder;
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
            (AvIcon.BuildingFactory, "Economy"),
            (AvIcon.Flag, "Politics"),
            (AvIcon.Swords, "War effort"),
            (AvIcon.BuildingFactory, "Production"),
        };

        protected override void BuildContent()
        {
            Console.SetTabTip(0, "View funds, convoys and reserve stock.");
            Console.SetTabTip(1, "Review morale, cabinet decisions and doctrine.");
            Console.SetTabTip(2, "Compare active units and losses by type.");
            Console.SetTabTip(3, "Manage factory assignments and inspect resource use.");
            factionSelector = new FactionSelectorPart(Console.Root, SelectFaction);
            Console.HeaderRight(factionSelector, 176f);

            BuildEconomyPage(CreatePage());
            BuildPoliticsPage(CreatePage());
            BuildWarEffortPage(CreatePage());
            BuildProductionPage(CreatePage());
            SelectDefinitions(0);
        }

        protected override void OnPageChanged(int index)
        {
            if (selectedPage == PageProduction && index != PageProduction) LeaveProduction();
            selectedPage = index;
            slowNext = 0f;
            RequestRefresh();
        }

        protected override void RefreshContent()
        {
            RefreshFactionSelector();
            InfoPanel_Faction selected = selectedFaction == 0 ? source : otherSource;
            FactionHQ hq = selected == null ? null : selected.factionHQ;
            if (hq != observedHq)
            {
                LeaveProduction();
                observedHq = hq;
                definitionsDirty = true;
                slowNext = 0f;
                infoGrid.ResetPage();
            }
            if (selectedPage == PageProduction)
            {
                RefreshProduction(hq);
                return;
            }
            if (hq == null)
            {
                if (!emptyApplied) ApplyNoHq();
                return;
            }
            emptyApplied = false;

            // Stock, warheads and the directory walk whole lists, so they refresh once a second.
            float now = Time.unscaledTime;
            bool slow = now >= slowNext;
            if (slow) slowNext = now + 1f;

            if (selectedPage == PageEconomy) RefreshEconomy(hq, slow);
            else if (selectedPage == PagePolitics) RefreshPolitics(hq);
            else RefreshWarEffort(hq, slow);
            RefreshSegments();
        }

        private void ApplyNoHq()
        {
            emptyApplied = true;
            economyTheater.SetShown(false);
            economyLinks.SetShown(false);
            RefreshSupply(null);
            for (int i = 0; i < 4; i++) economyStats.Set(i, "—", AvState.Inert);
            stock.Clear();
            stockTable.SetItems(stock);

            mandateStrip.Headline.Set(MfdStrings.Faction.ReportUnavailable);
            mandateStrip.Effect.Set(MfdStrings.Faction.ContractEffectUnavailable);
            mandateStrip.SetSeal(null);
            mandateStrip.SetState(AvState.Inert);
            mandateStrip.Bar.Set(0f, "—", AvState.Inert);
            RefreshCabinet(0);
            RefreshDoctrine(0);

            factionHeader.Set(MfdStrings.Faction.NoReturnFromFactionHq, "Standing by for the selected faction and its live mission data.", ownSide: selectedFaction == 0);
            factionHeader.SetLogo(null);
            for (int i = 0; i < 3; i++) effortStats.Set(i, "—", null, AvState.Inert, 0f);
            shownDefinitions.Clear();
            definitionSummary.Set(MfdStrings.Faction.StatisticsUnavailable(ClassLabels[definitionGroup]));
            definitionTable.SetItems(shownDefinitions);
            SetForceTotals(null);
            directorySummary.Set(MfdStrings.Faction.Unavailable);
            infoGrid.SetData(0, infoLabelFn, alwaysFalseFn, null);
            RefreshSegments();
        }

        protected override string AmbientStatus() => selectedPage == PageProduction ? productionStatus : "";

        private void RefreshFactionSelector()
        {
            factionSelector.Set(FactionLabel(source, "BDF"), FactionLabel(otherSource, "PALA"),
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
            LeaveProduction();
            slowNext = 0f;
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
            economyStats = page.Add(new TreasuryLedger(page.Content));
            economyTheater = page.Add(new AvRow(page.Content) { Dense = true });
            economyLinks = page.Buttons(
                new AvControl.Spec("OPEN STR", OpenTheater, AvButtonStyle.Quiet, AvIcon.Territory),
                new AvControl.Spec("PRODUCTION", () => Console.ShowPage("Production"), AvButtonStyle.Default, AvIcon.BuildingFactory));

            supplyHub = StrViewHub.Active;
            AvTip.Set(economyLinks.Controls[0].Rect, "Open theater command and choose a main effort.");
            AvTip.Set(economyLinks.Controls[1].Rect, "View resource use and factory assignments.");
            offNote = page.Add(new AvNote(page.Content, ""));

            donateSection = page.Section(AvIcon.Coins, MfdStrings.Faction.TreasuryTransfer, "");
            donateCard = page.Add(new AllocationDonateCard(page.Content, DonateWords, i => DonateShare(DonateShares[i])));

            convoySection = page.Section(AvIcon.Truck, MfdStrings.Faction.Convoys, "");
            convoyDeck = page.Add(new ConvoyDeckPart(page.Content, BuyConvoy));

            page.Section(AvIcon.BuildingFactory, MfdStrings.Faction.ReserveStock, "");
            stockTable = page.Add(new ReserveStockTable(page.Content, page.Ticker,
                DefinitionLabel,
                d => d is AircraftDefinition ? "Aircraft" : d is ShipDefinition ? "Ship" : "Vehicle",
                d => AvNum.Fixed(SupportedSupply(observedHq, d), 0),
                DefinitionLiveText,
                DefinitionLiveState));
            stockTable.EmptyText = MfdStrings.Faction.NothingInReserve;
        }

        private void RefreshEconomy(FactionHQ hq, bool slow)
        {
            RefreshSupply(hq);
            RefreshEconomyLinks();
            float funds = hq.factionFunds;
            economyStats.Set(0, AvNum.Money(funds), funds < 0f ? AvState.Caution : AvState.Ready);
            if (!slow) return;

            byte side = SelectedSide();
            int held = 0, total = 0;
            if (side != 0)
            {
                WarSnapshotView snap = WarState.Snapshot;
                if (snap.Zones != null)
                {
                    for (int i = 0; i < snap.Zones.Count; i++)
                    {
                        if (snap.Zones[i].Kind != WarZoneKind.Factory) continue;
                        total++;
                        if (snap.Zones[i].Owner == side) held++;
                    }
                }
            }
            if (side == 0) economyStats.Set(1, MfdStrings.Faction.Off, AvState.Inert);
            else if (total == 0) economyStats.Set(1, MfdStrings.Faction.None, AvState.Inert);
            else economyStats.Set(1, held + "/" + total, held * 2 >= total ? AvState.Ready : AvState.Caution);

            int warheads = hq.GetWarheadStockpile();
            economyStats.Set(2, AvNum.Fixed(warheads, 0), warheads > 0 ? AvState.Info : AvState.Inert);

            int reserve = CollectStock(hq);
            economyStats.Set(3, AvNum.Fixed(reserve, 0), reserve > 0 ? AvState.Ready : AvState.Caution);
            stockTable.SetItems(stock);
        }

        private int CollectStock(FactionHQ hq)
        {
            stock.Clear();
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (encyclopedia == null) return 0;
            int total = AddStock(hq, encyclopedia.aircraft) + AddStock(hq, encyclopedia.vehicles);
            stock.Sort(stockOrder ??= (a, b) => SupportedSupply(observedHq, b).CompareTo(SupportedSupply(observedHq, a)));
            return total;
        }

        private int AddStock(FactionHQ hq, IReadOnlyList<UnitDefinition> list)
        {
            if (list == null) return 0;
            int total = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int n = SupportedSupply(hq, list[i]);
                if (n <= 0) continue;
                total += n;
                stock.Add(list[i]);
            }
            return total;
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
            if (own && !str) offNote.Set(MfdStrings.Faction.StrategicCommandOff);
            donateSection.SetShown(str);
            donateCard.SetShown(str);
            if (!str)
            {
                convoyDeck.SetShown(false);
                convoySection.SetShown(false);
                supplyBound = null;
                return;
            }
            StrViewModel vm = live.Current;
            bool showConvoys = vm.Supply.RowCount > 0;
            convoySection.SetShown(showConvoys);
            convoyDeck.SetShown(showConvoys);
            if (ReferenceEquals(vm, supplyBound) && live.Revision == supplyRevision) return;
            supplyBound = vm; supplyRevision = live.Revision;

            StrSupplyView s = vm.Supply;
            donateCard.SetValue(s.FundsText);
            for (int i = 0; i < DonateShares.Length; i++)
            {
                int share = DonateShares[i];
                StrAct gate = StrGate.Check(vm, StrActionKind.Donate, StrItemId.None, share);
                donateCard.SetButton(i, gate.Allowed);
            }
            convoyDeck.Bind(s, vm);
        }

        // POLITICS

        private void BuildPoliticsPage(AvFlow page)
        {
            mandateStrip = page.Add(new MandateStrip(page.Content));
            mandateStrip.Bar.Set(0f, "—", AvState.Inert);
            mandateStrip.Headline.Set(MfdStrings.Faction.AwaitingHost);
            mandateStrip.Effect.Set("—");

            cabinetSection = page.Section(AvIcon.BuildingBank, MfdStrings.Faction.Cabinet, MfdStrings.Faction.Quiet);
            cabinetBanner = page.Add(new StrCardBanner(page.Content));
            for (int i = 0; i < CabinetChoices; i++)
            {
                int index = i;
                cabinetChoices[i] = page.Buttons(new AvControl.Spec(MfdStrings.Faction.Choice, () => PickCabinet(index), AvButtonStyle.Primary, AvIcon.Check));
                cabinetChoices[i].MinHeight = 30f;
                cabinetChoices[i].Controls[0].SingleLine();
            }
            cabinetNote = page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true) { MinHeight = 20f });

            doctrineSection = page.Section(AvIcon.Crest, MfdStrings.Faction.TheaterDoctrine);
            doctrineRow = page.Add(new AvRow(page.Content));
            doctrineRow.BadgeSlot = true;
            doctrineChange = doctrineRow.AddTrailing(new AvControl.Spec(MfdStrings.Faction.Change, () => AvConsole.Open(MfdSlots.Str, "CHAIN OF COMMAND"),
                AvButtonStyle.Default, AvIcon.ArrowRight, iconRight: true));
            doctrineChange.SingleLine();
        }

        private static int BandOf(float morale) => morale >= 80f ? 0 : morale >= 50f ? 1 : morale >= 25f ? 2 : 3;

        private void RefreshPolitics(FactionHQ hq)
        {
            bool known = TheaterState.TryGetShownMorale(hq.GetInstanceID(), out float morale, out float multiplier);
            mandateStrip.SetSeal(hq.faction == null ? null : hq.faction.factionColorLogo);
            AvState state = !known ? AvState.Inert : morale >= 50f ? AvState.Ready : AvState.Caution;
            mandateStrip.SetState(state);
            mandateStrip.Headline.Set(known ? BandNames[BandOf(morale)] : MfdStrings.Faction.ReportUnavailable, state);
            int percent = known ? Mathf.RoundToInt((multiplier - 1f) * 100f) : 0;
            mandateStrip.Bar.Set(known ? Mathf.Clamp01(morale / 100f) : 0f, known ? AvNum.Fixed(morale, 1) + " / 100" : "—", state);
            mandateStrip.Effect.Set(known ? MfdStrings.Faction.ContractsMoneyXp(AvNum.Signed(percent, 0)) : "—");

            byte side = SelectedSide();
            RefreshCabinet(selectedFaction == 0 ? side : (byte)0);
            RefreshDoctrine(side);
        }

        // Only our own cabinet's business is shown; side 0 hides the block.
        private void RefreshCabinet(byte side)
        {
            bool show = side != 0;
            cabinetSection.SetShown(show);
            cabinetNote.SetShown(show);
            WarCabinetCardView card = show ? WarState.GetCabinetCard(side) : default;
            if (!card.Valid)
            {
                cabinetBanner.SetShown(false);
                for (int i = 0; i < CabinetChoices; i++) cabinetChoices[i].SetShown(false);
                if (!show) return;
                cabinetSection.SetCaption(MfdStrings.Faction.QuietUpper);
                cabinetNote.SetShown(false);
                AvTip.Set(cabinetSection.Rect, MfdStrings.Faction.NoDecisionBeforeTheCabinet);
                return;
            }

            bool waiting = card.ChosenIndex < 0;
            AvTip.Set(cabinetSection.Rect, null);
            string clock = AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, card.ExpiresAt - WarState.GameTime)));
            cabinetSerial = card.Serial;
            cabinetSection.SetCaption(waiting ? MfdStrings.Faction.Decide(clock) : MfdStrings.Faction.Decided);
            cabinetBanner.SetShown(true);
            cabinetBanner.Bind(card.ArtKey, card.Title.ToUpperInvariant(), card.Prompt, waiting ? clock : "DONE",
                waiting ? AvState.Caution : AvState.Ready, AvIcon.Flag);

            int count = card.Choices != null ? Mathf.Min(CabinetChoices, card.Choices.Length) : 0;
            for (int i = 0; i < CabinetChoices; i++)
            {
                bool on = i < count;
                cabinetChoices[i].SetShown(on);
                if (!on) continue;
                WarCabinetChoiceView choice = card.Choices[i];
                AvControl c = cabinetChoices[i].Controls[0];
                c.Label = choice.Label.ToUpperInvariant() + " · " + choice.Summary;
                c.SetStyle(waiting ? AvButtonStyle.Primary : i == card.ChosenIndex ? AvButtonStyle.Default : AvButtonStyle.Quiet);
                c.Latched = !waiting && i == card.ChosenIndex;
                c.Interactable = waiting;
            }

            string fallback = card.Choices != null && card.DefaultChoice >= 0 && card.DefaultChoice < card.Choices.Length
                ? card.Choices[card.DefaultChoice].Label.ToUpperInvariant() : MfdStrings.Faction.DefaultMandate;
            cabinetNote.Set(waiting ? MfdStrings.Faction.UnansweredTheStaffPicksIn(fallback, clock)
                    : "Decided by " + (string.IsNullOrEmpty(card.ChosenBy) ? "the staff" : card.ChosenBy),
                waiting ? AvState.Caution : AvState.Ready);
        }

        private void PickCabinet(int index)
        {
            if (!WarState.Available) return;
            WarOrderResult result = WarState.PickCabinetChoice(cabinetSerial, index);
            AvUiSound.Play(result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
            RequestRefresh();
        }

        private void RefreshDoctrine(byte side)
        {
            bool show = side != 0;
            doctrineSection.SetShown(show);
            doctrineRow.SetShown(show);
            if (!show) return;
            WarDoctrine doc = WarState.GetDoctrine(side);
            if (doc != boundDoctrine)
            {
                boundDoctrine = doc;
                Sprite art = NationArt.Get(StrGeneralSeatModel.DoctrineArtKey(doc));
                doctrineRow.SetBadge(art != null ? art.texture : null);
            }
            doctrineRow.Set(StrGeneralSeatModel.DoctrineLabel(doc), StrGeneralSeatModel.DoctrineEffect(doc),
                MfdStrings.Faction.OpsCost(AvNum.PercentWhole(WarState.GetOpsCostFactor(side))), doc == WarDoctrine.None ? AvState.Inert : AvState.Ready);
            doctrineChange.Interactable = selectedFaction == 0;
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
            definitionTable = page.Add(new AvTable<UnitDefinition>(page.Content, page.Ticker, 8, new[]
            {
                new AvColumn<UnitDefinition>(MfdStrings.Faction.TypeDesignation, DefinitionLabel, weight: 2.2f),
                new AvColumn<UnitDefinition>(MfdStrings.Faction.Live, DefinitionLiveText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLiveState),
                new AvColumn<UnitDefinition>(MfdStrings.Faction.Lost, DefinitionLostText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLostState),
            }));
            definitionTable.EmptyText = MfdStrings.Faction.NoUnitsRecorded;

            page.Section(AvIcon.Runway, MfdStrings.Faction.Directory);
            infoTabs = page.Add(AvSegmented.Strip(page.Content, new[] { MfdStrings.Faction.Airbases, MfdStrings.Faction.Players },
                () => infoMode == InfoMode.Airbases ? 0 : 1, SelectInfo));
            directorySummary = page.Add(new AvNote(page.Content, AvTextRole.DataSmall));
            infoGrid = AddGrid(page, 1, 6, readOnly: true, rowHeight: 40f);
        }

        private void RefreshWarEffort(FactionHQ hq, bool slow)
        {
            string name = hq.faction == null ? MfdStrings.Faction.Title : hq.faction.factionName;
            string extended = hq.faction == null ? null : hq.faction.factionExtendedName;
            factionHeader.Set(name ?? MfdStrings.Faction.Title, (string.IsNullOrEmpty(extended)
                ? "FACTION STAFF RETURN" : extended.ToUpperInvariant()) + "  ·  SCORE " + AvNum.Fixed(hq.factionScore, 1),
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
                effortStats.Set(0, AvNum.Money(val), "ALIVE", AvState.Ready, val > 0f ? 1f : 0f);
                effortStats.Set(1, AvNum.Fixed(lost, 0), "UNITS", lost > 0f ? AvState.Caution : AvState.Inert, lost > 0f ? Mathf.Clamp01(lost / 40f) : 0f);
                effortStats.Set(2, AvNum.Fixed(crew, 0), "CREW", AvState.Ready, crew > 0f ? Mathf.Clamp01(crew / 200f) : 0f);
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
            definitionSummary.Set(stats == null ? "STATISTICS UNAVAILABLE" :
                MfdStrings.Faction.TypesLiveLost(shownDefinitions.Count, live, lost));
            definitionTable.SetItems(shownDefinitions);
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
            // Full name first: short codes repeat across types (two building types are both "FAC").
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

        private static int SupportedSupply(FactionHQ hq, UnitDefinition definition)
        {
            if (hq == null || definition == null) return 0;
            if (!(definition is AircraftDefinition) && !(definition is VehicleDefinition)) return 0;
            return Mathf.Max(0, hq.GetUnitSupply(definition));
        }

        private void SelectInfo(int selected)
        {
            infoMode = selected == 0 ? InfoMode.Airbases : InfoMode.Players;
            slowNext = 0f;
            infoGrid.ResetPage();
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
                        ? player.Aircraft.definition.unitName : MfdStrings.Faction.NoActiveCraft;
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
            private readonly TMP_Text icon;
            public readonly AvNote Headline, Effect;
            public readonly AvHazardBar Bar;
            private AvState state = AvState.Inert;
            private AvSlot lastSlot;
            private bool placed;

            public MandateStrip(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Mandate");
                frame = AvLay.Framed(Rect, "Frame", default, AvTheme.Surface, Color.clear);
                frame.Radius = 0f;
                frame.Stroke = 0f;
                AvLay.Fill(frame.rectTransform);
                flag = AvLay.Solid(Rect, "Flag", Color.white);
                flag.preserveAspect = true;
                flag.enabled = false;
                icon = AvIcons.Make(Rect, AvIcon.Flame, 16f, Color.white);
                Headline = new AvNote(Rect, AvTextRole.Title, true);
                Effect = new AvNote(Rect, AvTextRole.Prose);
                Bar = new AvHazardBar(Rect, MfdStrings.Faction.Morale);
                Restyle();
            }

            public void SetState(AvState next)
            {
                if (state == next) return;
                state = next;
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
                Mathf.Max(flag.enabled ? FlagSize : 0f, Headline.Measure(Mathf.Max(20f, w - FlagSpace - 22f)) + 2f + Effect.Measure(w - FlagSpace));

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
                AvLay.Place(icon.rectTransform, s.W - Inset - 16f, 8f, 16f, 16f);
                float hw = Mathf.Max(20f, tw - 22f);
                float hh = Headline.Measure(hw), eh = Effect.Measure(tw);
                float y = 8f + Mathf.Max(0f, (row - hh - 2f - eh) * 0.5f);
                Headline.Place(new AvSlot(tx, y, hw, hh));
                Effect.Place(new AvSlot(tx, y + hh + 2f, tw, eh));
                Bar.Place(new AvSlot(Inset, 8f + row + 6f, w, Bar.Measure(w)));
            }

            public override void Restyle()
            {
                Color ink = state == AvState.Inert ? GlassKit.Hairline() : AvInk.State(state);
                frame.SetLeftBar(state == AvState.Inert ? 0f : 3f, ink);
                frame.Paint(GlassKit.Card(), Color.clear);
                icon.color = state == AvState.Inert ? AvInk.Dim : ink;
                Headline?.Restyle(); Effect?.Restyle(); Bar?.Restyle();
            }
        }

        private sealed class TreasuryLedger : AvPart
        {
            private readonly AvFrame frame;
            private readonly Image divider;
            private readonly TMP_Text[] labels = new TMP_Text[4], values = new TMP_Text[4];
            private readonly AvState[] states = new AvState[4];

            public TreasuryLedger(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Treasury ledger");
                frame = AvFrame.Add(Rect, "Surface", default);
                frame.raycastTarget = false;
                frame.Stroke = 0f;
                frame.Radius = 0f;
                AvLay.Fill(frame.rectTransform);
                divider = AvLay.Solid(Rect, "Column rule", Color.clear);
                string[] titles = { MfdStrings.Faction.Funds, "INDUSTRIAL ZONES", MfdStrings.Faction.Warheads, MfdStrings.Faction.Stock };
                for (int i = 0; i < titles.Length; i++)
                {
                    labels[i] = AvText.Make(Rect, "Label " + i, i == 0 ? AvTextRole.Label : AvTextRole.ProseSmall, titles[i]);
                    values[i] = AvText.Make(Rect, "Value " + i, i == 0 ? AvTextRole.Display : AvTextRole.DataStrong, "—",
                        i == 0 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                    AvText.Fit(labels[i], false);
                    AvText.Fit(values[i], false);
                }
                Restyle();
            }

            public void Set(int i, string value, AvState state)
            {
                AvText.Set(values[i], value);
                if (states[i] == state) return;
                states[i] = state;
                AvBind.Color(values[i], Ink(i));
            }

            public override float Measure(float width) => width < 292f ? 116f : 76f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                bool stacked = s.W < 292f;
                float split = stacked ? s.W : Mathf.Floor(s.W * .44f);
                AvLay.Place(labels[0], 14f, stacked ? 2f : 12f, split - 24f, 18f);
                AvLay.Place(values[0], 14f, stacked ? 18f : 30f, split - 24f, 28f);
                AvLay.Place(divider.rectTransform, stacked ? 14f : split, stacked ? 48f : 9f,
                    stacked ? Mathf.Max(0f, s.W - 28f) : 1f, stacked ? 1f : s.H - 18f);
                float x = stacked ? 14f : split + 14f, w = Mathf.Max(1f, s.W - 14f - x);
                for (int i = 1; i < 4; i++)
                {
                    float y = (stacked ? 51f : 8f) + (i - 1) * 20f;
                    AvLay.Place(labels[i], x, y, w * .58f, 20f);
                    AvLay.Place(values[i], x + w * .6f, y, w * .4f, 20f);
                }
            }

            private Color Ink(int i) => states[i] == AvState.Caution ? AvInk.State(AvState.Caution)
                : states[i] == AvState.Inert ? AvInk.Dim : AvInk.Ink;

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), Color.clear);
                divider.color = GlassKit.Hairline().WithAlpha(.65f);
                for (int i = 0; i < labels.Length; i++)
                {
                    labels[i].color = AvInk.Dim;
                    values[i].color = Ink(i);
                }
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
                subtitle = AvText.Make(Rect, "Subtitle", AvTextRole.ProseSmall, MfdStrings.Faction.LiveTheaterOrderOfBattle,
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

        private sealed class AllocationDonateCard : AvPart
        {
            private const float PadX = 12f, RightPad = 10f, PadY = 10f, LeftW = 88f, Gap = 8f, BtnGap = 5f, BtnH = 28f;
            private readonly AvFrame frame;
            private readonly TMP_Text eyebrow, amount;
            private readonly AvControl[] buttons;

            public AllocationDonateCard(RectTransform parent, string[] labels, Action<int> onPick)
            {
                Rect = AvLay.Child(parent, "AllocationCard");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 0f;
                AvLay.Fill(frame.rectTransform);
                eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Label, MfdStrings.Faction.Allocation, TextAlignmentOptions.MidlineLeft);
                amount = AvText.Make(Rect, "Amount", AvTextRole.Display, "0", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(eyebrow, false);
                AvText.Fit(amount, false);
                buttons = new AvControl[labels.Length];
                for (int i = 0; i < labels.Length; i++)
                {
                    int idx = i;
                    buttons[i] = AvControl.Make(Rect, new AvControl.Spec(labels[i], () => onPick?.Invoke(idx)));
                    AvTip.Set(buttons[i].Rect, "Transfer this share of your allocation to the faction treasury.");
                    buttons[i].SingleLine();
                    buttons[i].SetLabelInsets(4f, 0f, 4f, 0f);
                }
                Restyle();
            }

            public void SetValue(string text) => AvText.Set(amount, string.IsNullOrEmpty(text) ? "0" : text);

            public void SetButton(int index, bool interactable)
            {
                if (index < 0 || index >= buttons.Length) return;
                buttons[index].Interactable = interactable;
            }

            public override float Measure(float width) => 62f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                AvLay.Place(eyebrow.rectTransform, PadX, PadY, LeftW, 14f);
                AvLay.Place(amount.rectTransform, PadX, PadY + 15f, LeftW, 26f);
                float bx = PadX + LeftW + Gap;
                float bwTotal = Mathf.Max(40f, s.W - bx - RightPad);
                float bw = AvFlowMath.ColumnWidth(bwTotal, buttons.Length, BtnGap);
                float by = (s.H - BtnH) * 0.5f;
                for (int i = 0; i < buttons.Length; i++)
                    AvLay.Place(buttons[i].Rect, bx + i * (bw + BtnGap), by, bw, BtnH);
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), Color.clear);
                eyebrow.color = AvInk.Dim;
                amount.color = AvInk.Ink;
                foreach (AvControl b in buttons) b.Restyle();
            }
        }

        private sealed class ConvoyDeckPart : AvPart
        {
            private const float RowH = 52f, PadX = 12f, RightPad = 10f, PlateSize = 28f, PlateGap = 10f, StatusW = 74f, BtnW = 64f, BtnH = 32f;

            private sealed class RowSlot
            {
                public RectTransform Rect;
                public AvFrame IconPlate;
                public TMP_Text Icon, Title, Detail, Cost, Status;
                public AvControl Buy;
                public Image Rule;
                public bool Ready;
            }

            private readonly AvFrame frame;
            private readonly RowSlot[] rows = new RowSlot[StrViewModel.MaxConvoys];
            private int shownCount;

            public ConvoyDeckPart(RectTransform parent, Action<int> onBuy)
            {
                Rect = AvLay.Child(parent, "ConvoyDeck");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 0f;
                AvLay.Fill(frame.rectTransform);
                for (int i = 0; i < rows.Length; i++)
                {
                    int idx = i;
                    var r = new RowSlot { Rect = AvLay.Child(Rect, "Convoy " + i) };
                    r.IconPlate = AvFrame.Add(r.Rect, "IconPlate", default);
                    r.IconPlate.Radius = 0f; r.IconPlate.Stroke = 1f; r.IconPlate.Bracket = 0f;
                    r.IconPlate.raycastTarget = false;
                    r.Icon = AvIcons.Make(r.Rect, AvIcon.Truck, 18f, Color.white);
                    r.Title = AvText.Make(r.Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
                    r.Detail = AvText.Make(r.Rect, "Detail", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
                    r.Cost = AvText.Make(r.Rect, "Cost", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                    r.Status = AvText.Make(r.Rect, "Status", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
                    AvText.Fit(r.Title, false);
                    AvText.Fit(r.Cost, false);
                    AvText.Fit(r.Status, false);
                    r.Buy = AvControl.Make(r.Rect, new AvControl.Spec(MfdStrings.Faction.Buy, () => onBuy?.Invoke(idx), AvButtonStyle.Default, AvIcon.Plus));
                    r.Buy.SingleLine();
                    AvTip.Set(r.Buy.Rect, "Spend faction funds on this convoy.");
                    if (r.Buy.Glyph != null)
                    {
                        r.Buy.Glyph.rectTransform.anchoredPosition = new Vector2(6f, 0f);
                        r.Buy.SetLabelInsets(21f, 0f, 6f, 0f);
                    }
                    r.Rule = AvLay.Solid(r.Rect, "Rule", Color.clear);
                    AvLay.Show(r.Rect, false);
                    rows[i] = r;
                }
                Restyle();
            }

            public void Bind(StrSupplyView s, StrViewModel vm)
            {
                int nextCount = Mathf.Min(rows.Length, s.RowCount);
                bool layoutChanged = nextCount != shownCount;
                shownCount = nextCount;
                for (int i = 0; i < rows.Length; i++)
                {
                    RowSlot row = rows[i];
                    bool show = i < shownCount && s.Rows[i] != null;
                    AvLay.Show(row.Rect, show);
                    if (!show) continue;
                    StrSupplyRow r = s.Rows[i];
                    AvIcons.Set(row.Icon, ConvoyIconOf(r.Name), 18f);
                    AvText.Set(row.Title, r.Name);
                    layoutChanged |= AvText.Set(row.Detail, r.Detail);
                    AvText.Set(row.Cost, r.CostText);
                    layoutChanged |= string.IsNullOrEmpty(row.Status.text) != string.IsNullOrEmpty(r.StateText);
                    AvText.Set(row.Status, r.StateText);
                    row.Ready = r.Ready;
                    row.Rule.enabled = i < shownCount - 1;
                    StrAct gate = StrGate.Check(vm, StrActionKind.BuyConvoy, StrItemId.None, i);
                    row.Buy.Interactable = gate.Allowed;
                }
                Restyle();
                if (layoutChanged) Changed();
            }

            private static float TextW(float width) => Mathf.Max(60f, width - (PadX + PlateSize + PlateGap) - StatusW - BtnW - RightPad - 20f);

            private float HeightOf(int i, float textW) =>
                Mathf.Max(RowH, 36f + AvText.Height(rows[i].Detail, textW));

            public override float Measure(float width)
            {
                float textW = TextW(width), h = 0f;
                for (int i = 0; i < shownCount; i++) h += HeightOf(i, textW);
                return h;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float textX = PadX + PlateSize + PlateGap;
                float textW = TextW(s.W);
                float statusX = textX + textW + 8f;
                float btnX = s.W - RightPad - BtnW;
                float y = 0f;
                for (int i = 0; i < shownCount; i++)
                {
                    RowSlot r = rows[i];
                    float h = HeightOf(i, textW);
                    AvLay.Place(r.Rect, 0f, y, s.W, h);
                    AvLay.Place(r.IconPlate.rectTransform, PadX, (h - PlateSize) * 0.5f, PlateSize, PlateSize);
                    AvLay.Place(r.Icon.rectTransform, PadX, (h - PlateSize) * 0.5f, PlateSize, PlateSize);
                    AvLay.Place(r.Title.rectTransform, textX, 8f, textW, 18f);
                    AvLay.Place(r.Detail.rectTransform, textX, 27f, textW, h - 36f);
                    bool hasStatus = !string.IsNullOrEmpty(r.Status.text);
                    AvLay.Place(r.Cost.rectTransform, statusX, (h - (hasStatus ? 36f : 20f)) * .5f, StatusW, 20f);
                    AvLay.Place(r.Status.rectTransform, statusX, h * .5f + 2f, StatusW, 16f);
                    AvLay.Place(r.Buy.Rect, btnX, (h - BtnH) * 0.5f, BtnW, BtnH);
                    AvLay.Place(r.Rule.rectTransform, 0f, h - 1f, s.W, 1f);
                    y += h;
                }
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), Color.clear);
                Color hairline = GlassKit.Hairline().WithAlpha(.55f);
                Color sunken = GlassKit.Sunken();
                for (int i = 0; i < rows.Length; i++)
                {
                    RowSlot r = rows[i];
                    r.IconPlate.Paint(sunken, Color.clear);
                    r.Icon.color = r.Ready ? AvInk.State(AvState.Info) : AvInk.Dim;
                    r.Title.color = AvInk.Ink;
                    r.Detail.color = AvInk.Dim;
                    r.Cost.color = AvInk.Ink;
                    r.Status.color = r.Ready ? AvInk.State(AvState.Ready) : AvInk.State(AvState.Caution);
                    r.Rule.color = hairline;
                    r.Buy.Restyle();
                }
            }

            private static AvIcon ConvoyIconOf(string name)
            {
                if (string.IsNullOrEmpty(name)) return AvIcon.Truck;
                if (name.IndexOf("TANK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("ARMOR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("ARMOUR", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Tank;
                if (name.IndexOf("INFANTRY", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("MECH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("IFV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("APC", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Shield;
                if (name.IndexOf("AIR DEF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("SAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("AAA", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Sam;
                return AvIcon.Truck;
            }
        }

        private sealed class ReserveStockTable : AvPart
        {
            private const float HeaderH = 22f, RowH = 34f, PadX = 8f, ColGap = 6f, IconW = 16f, IconGap = 6f;
            private const float ClassW = 74f, StockW = 52f, LiveW = 52f;

            private readonly Func<UnitDefinition, string> typeTextFn, classTextFn, stockTextFn, liveTextFn;
            private readonly Func<UnitDefinition, AvState> liveStateFn;
            private readonly List<UnitDefinition> items = new List<UnitDefinition>(32);
            private readonly RectTransform headerRect;
            private readonly TMP_Text[] headerLabels = new TMP_Text[4];
            private readonly Image headerRule;
            private readonly AvPagedStack<StockRow> stack;
            private readonly AvNote emptyNote;
            private string emptyText = MfdStrings.Faction.NothingInReserve;

            public ReserveStockTable(
                RectTransform parent,
                AvTicker ticker,
                Func<UnitDefinition, string> typeText,
                Func<UnitDefinition, string> classText,
                Func<UnitDefinition, string> stockText,
                Func<UnitDefinition, string> liveText,
                Func<UnitDefinition, AvState> liveState)
            {
                typeTextFn = typeText;
                classTextFn = classText;
                stockTextFn = stockText;
                liveTextFn = liveText;
                liveStateFn = liveState;

                Rect = AvLay.Child(parent, "ReserveStockTable");
                headerRect = AvLay.Child(Rect, "Header");
                string[] headers = { MfdStrings.Faction.Type, MfdStrings.Faction.Class, MfdStrings.Faction.StockLabel, MfdStrings.Faction.Live };
                TextAlignmentOptions[] aligns =
                {
                    TextAlignmentOptions.MidlineLeft,
                    TextAlignmentOptions.MidlineLeft,
                    TextAlignmentOptions.MidlineRight,
                    TextAlignmentOptions.MidlineRight,
                };
                for (int i = 0; i < 4; i++)
                {
                    headerLabels[i] = AvText.Make(headerRect, "H" + i, AvTextRole.Label, headers[i], aligns[i]);
                    AvText.Fit(headerLabels[i], false);
                }
                headerRule = AvLay.Solid(headerRect, "Rule", Color.clear);

                stack = new AvPagedStack<StockRow>(
                    Rect, ticker, 8, 0f,
                    (p, slot) => new StockRow(this, p, slot),
                    (index, part) => part.Bind(items[index]),
                    "Rows", AvList.MaxPageSize, pagerLead: 4f, startHidden: true, trailingGap: false);
                stack.Parent = this;

                emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 20f };
                emptyNote.Parent = this;
                emptyNote.Set(emptyText);
                emptyNote.SetShown(true);
                Restyle();
            }

            public string EmptyText
            {
                get => emptyText;
                set
                {
                    emptyText = value ?? "";
                    emptyNote.Set(emptyText);
                    emptyNote.SetShown(items.Count == 0 && !string.IsNullOrEmpty(emptyText));
                }
            }

            public void SetItems(IReadOnlyList<UnitDefinition> rows)
            {
                items.Clear();
                if (rows != null)
                    for (int i = 0; i < rows.Count; i++) items.Add(rows[i]);
                bool empty = items.Count == 0;
                emptyNote.SetShown(empty && !string.IsNullOrEmpty(emptyText));
                stack.SetCount(items.Count);
                Changed();
            }

            public override float Measure(float width)
            {
                float h = HeaderH;
                if (items.Count == 0)
                    h += !string.IsNullOrEmpty(emptyText) ? emptyNote.Measure(width) + 4f : 0f;
                else
                    h += stack.Measure(width);
                return h;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                AvLay.Place(headerRect, 0f, 0f, s.W, HeaderH);
                ColumnBounds(s.W, out float xType, out float wType, out float xClass, out float xStock, out float xLive);
                AvLay.Place(headerLabels[0].rectTransform, xType, 0f, wType, HeaderH - 3f);
                AvLay.Place(headerLabels[1].rectTransform, xClass, 0f, ClassW, HeaderH - 3f);
                AvLay.Place(headerLabels[2].rectTransform, xStock, 0f, StockW, HeaderH - 3f);
                AvLay.Place(headerLabels[3].rectTransform, xLive, 0f, LiveW, HeaderH - 3f);
                AvLay.Place(headerRule.rectTransform, 0f, HeaderH - 1f, s.W, 1f);

                if (items.Count == 0)
                {
                    stack.Place(new AvSlot(0f, HeaderH, s.W, 0f));
                    if (emptyNote.Shown) emptyNote.Place(new AvSlot(0f, HeaderH + 4f, s.W, emptyNote.Measure(s.W)));
                }
                else
                {
                    stack.Place(new AvSlot(0f, HeaderH, s.W, stack.Measure(s.W)));
                }
            }

            public override void Restyle()
            {
                Color cap = AvStyleHost.FuiInk("page-index", AvTheme.Disabled);
                for (int i = 0; i < headerLabels.Length; i++) headerLabels[i].color = cap;
                headerRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
                stack.Restyle();
                emptyNote.Restyle();
            }

            private static void ColumnBounds(float rowWidth, out float xType, out float wType, out float xClass, out float xStock, out float xLive)
            {
                float avail = Mathf.Max(0f, rowWidth - 2f * PadX - 4f - 3f * ColGap);
                float fixedSum = ClassW + StockW + LiveW;
                wType = Mathf.Max(40f, avail - fixedSum);
                xType = PadX + 4f;
                xClass = xType + wType + ColGap;
                xStock = xClass + ClassW + ColGap;
                xLive = xStock + StockW + ColGap;
            }

            private static AvIcon VehicleOrbatIcon(UnitDefinition d)
            {
                if (d == null) return AvIcon.Square;
                if (d is ShipDefinition) return AvIcon.Ship;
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
                            return ContainsText(d.unitName, "SAM") || ContainsText(d.unitName, "SPAAG") ? AvIcon.Sam : AvIcon.Tank;
                        default:
                            return AvIcon.Truck;
                    }
                }
                if (d is AircraftDefinition ad)
                {
                    if (IsRotary(ad))
                        return AvIcon.Helicopter;
                    if (ContainsText(ad.unitName, "drone") || ContainsText(ad.unitName, "uav") ||
                        ContainsText(ad.unitName, "vanguard") || ContainsText(ad.code, "uav") ||
                        ContainsText(ad.jsonKey, "drone") || ContainsText(ad.jsonKey, "uav"))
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
                return MatchesRotary(ad.unitName) || MatchesRotary(ad.code) || MatchesRotary(ad.jsonKey);
            }

            private static bool MatchesRotary(string text) =>
                ContainsText(text, "UH-") || ContainsText(text, "SAH-") || ContainsText(text, "AH-") ||
                ContainsText(text, "CHICANE") || ContainsText(text, "IBIS") || ContainsText(text, "VL-49") ||
                ContainsText(text, "TARANTULA") || ContainsText(text, "HELI") || ContainsText(text, "ROTOR");

            private static bool ContainsText(string hay, string needle) =>
                !string.IsNullOrEmpty(hay) && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

            private sealed class StockRow : AvPart
            {
                private readonly ReserveStockTable owner;
                private readonly AvFrame frame;
                private readonly Image bottomRule;
                private readonly TMP_Text icon, typeText, classText, stockText, liveText;
                private readonly AvHit hit;
                private UnitDefinition rowData;
                private bool hover;

                public StockRow(ReserveStockTable owner, RectTransform parent, int slot)
                {
                    this.owner = owner;
                    Rect = AvLay.Child(parent, "StockRow " + slot);
                    frame = AvFrame.Add(Rect, "Frame", default);
                    frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
                    AvLay.Fill(frame.rectTransform);
                    bottomRule = AvLay.Solid(Rect, "Rule", Color.clear);

                    icon = AvIcons.Make(Rect, AvIcon.Plane, 14f, Color.white);
                    typeText = AvText.Make(Rect, "Type", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    classText = AvText.Make(Rect, "Class", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
                    stockText = AvText.Make(Rect, "Stock", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    liveText = AvText.Make(Rect, "Live", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    AvText.Fit(typeText, false);
                    AvText.Fit(classText, false);
                    AvText.Fit(stockText, false);
                    AvText.Fit(liveText, false);

                    hit = AvHit.On(frame);
                    hit.Hover = h => { hover = h; Restyle(); };
                }

                public void Bind(UnitDefinition d)
                {
                    rowData = d;
                    AvIcons.Set(icon, VehicleOrbatIcon(d), 14f);
                    AvText.Set(typeText, owner.typeTextFn(d));
                    AvText.Set(classText, owner.classTextFn(d));
                    AvText.Set(stockText, owner.stockTextFn(d));
                    AvText.Set(liveText, owner.liveTextFn(d));


                    Restyle();
                }

                public override float Measure(float width) => RowH;

                public override void Place(AvSlot s)
                {
                    base.Place(s);
                    AvLay.Place(bottomRule.rectTransform, 0f, s.H - 1f, s.W, 1f);
                    ColumnBounds(s.W, out float xType, out float wType, out float xClass, out float xStock, out float xLive);
                    AvLay.Place(icon.rectTransform, xType, (s.H - 1f - 16f) * 0.5f, IconW, 16f);
                    AvLay.Place(typeText.rectTransform, xType + IconW + IconGap, 0f, Mathf.Max(20f, wType - IconW - IconGap), s.H - 1f);
                    AvLay.Place(classText.rectTransform, xClass, 0f, ClassW, s.H - 1f);
                    AvLay.Place(stockText.rectTransform, xStock, 0f, StockW, s.H - 1f);
                    AvLay.Place(liveText.rectTransform, xLive, 0f, LiveW, s.H - 1f);
                }

                public override void Restyle()
                {
                    AvStyle r = AvStyleHost.FuiStyle("row", AvState.Info, hover ? "hover" : null);
                    Color fill = hover
                        ? AvStyleHost.FuiColor("surface", AvTheme.Surface)
                        : r.Background.HasValue ? AvStyleHost.Resolve(r.Background, Color.clear) : Color.clear;
                    frame.Paint(fill, Color.clear);
                    bottomRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
                    icon.color = AvInk.State(AvState.Info);
                    typeText.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
                    classText.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
                    stockText.color = AvStyleHost.FuiInk("row-value", AvState.Info, AvTheme.TextPrimary);
                    AvState liveSt = rowData != null ? owner.liveStateFn(rowData) : AvState.Inert;
                    liveText.color = AvStyleHost.FuiInk("row-value", liveSt, AvTheme.TextPrimary);
                }
            }
        }
    }
}
