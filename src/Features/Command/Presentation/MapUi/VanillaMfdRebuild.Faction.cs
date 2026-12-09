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
    // FAC MFD: ECONOMY (treasury, production stock, donations, convoys), POLITICS (mandate, cabinet, doctrine),
    // WAR EFFORT (value, losses, order of battle, airbases and players). The header picks own faction or the opposition.
    private sealed class FactionPresenter : Presenter
    {
        private enum InfoMode { Airbases, Players }

        private const int PageEconomy = 0, PagePolitics = 1, PageWarEffort = 2;
        private const int CabinetChoices = 3;

        private static readonly string[] ClassLabels = { "BUILDINGS", "VEHICLES", "SHIPS", "AIRCRAFT" };
        private static readonly string[] BandNames =
            { "MOBILIZED HOME FRONT", "STEADFAST MANDATE", "WAR WEARY", "CABINET IN CRISIS" };
        private static readonly int[] DonateShares = { 10, 25, 50, 100 };
        private static readonly string[] DonateWords = { "10%", "25%", "50%", "ALL" };

        private readonly InfoPanel_Faction source, otherSource;
        private readonly List<UnitDefinition> definitions = new List<UnitDefinition>();
        private readonly List<UnitDefinition> shownDefinitions = new List<UnitDefinition>(48);
        private readonly List<UnitDefinition> stock = new List<UnitDefinition>(32);
        private readonly int[] shownLive = { -2, -2, -2, -2 };
        private readonly List<string> infoRows = new List<string>(), infoSubs = new List<string>();
        private readonly List<Sprite> infoIcons = new List<Sprite>();

        private AvButtons factionBar;

        private AvCard donateCard, convoyCard;
        private AvStatRow economyStats;
        private AvNote offNote;
        private IStrHub supplyHub;
        private StrViewModel supplyBound;
        private AvSection donateSection, convoySection;
        private AvRow donateBalance;
        private AvButtons donateBar;
        private readonly AvRow[] convoyRows = new AvRow[StrViewModel.MaxConvoys];
        private readonly AvControl[] convoyBuy = new AvControl[StrViewModel.MaxConvoys];
        private AvTable<UnitDefinition> stockTable;

        private MandateStrip mandateStrip;
        private AvCard cabinetCard, doctrineCard;
        private AvSection cabinetSection, doctrineSection;
        private StrCardBanner cabinetBanner;
        private readonly AvButtons[] cabinetChoices = new AvButtons[CabinetChoices];
        private AvNote cabinetNote;
        private AvRow doctrineRow;
        private AvControl doctrineChange;

        private FactionHeaderPart factionHeader;
        private AvStatRow effortStats;
        private AvControl[] definitionTabs;
        private AvNote definitionSummary, directorySummary;
        private AvTable<UnitDefinition> definitionTable;
        private AvSegmented infoTabs;
        private MfdPagingGrid infoGrid;

        private int selectedFaction, selectedPage, definitionGroup, definitionSignature, supplyRevision = -1, cabinetSerial;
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
            (AvIcon.BuildingFactory, "ECONOMY"),
            (AvIcon.Flag, "POLITICS"),
            (AvIcon.Swords, "WAR EFFORT"),
        };

        protected override string[] TabTips { get; } =
        {
            "Economy: funds, factories, warheads and the reserve stock the faction can still field, plus your donations and convoy purchases.",
            "Politics: the morale mandate and what it does to contract pay, the cabinet's pending decision, and the doctrine in force.",
            "War effort: what the faction has alive and has lost, its order of battle by class, and its airbases and players.",
        };

        protected override void BuildContent()
        {
            factionBar = new AvButtons(Console.Root, new[]
            {
                new AvControl.Spec("OWN FACTION", () => SelectFaction(0), AvButtonStyle.Tab, AvIcon.Shield),
                new AvControl.Spec("OPPOSITION", () => SelectFaction(1), AvButtonStyle.Tab, AvIcon.Target),
            });
            factionBar.Controls[0].Help = "Show your own faction.";
            factionBar.Controls[1].Help = "Show the opposing faction. Its numbers come from the last host sync.";
            Console.HeaderBand(factionBar);

            BuildEconomyPage(CreatePage());
            BuildPoliticsPage(CreatePage());
            BuildWarEffortPage(CreatePage());
            SelectDefinitions(0);
            Console.Orders(PageEconomy, "STOCK is what the faction can still field. Donations and convoys come out of your own allocation.");
            Console.Orders(PagePolitics, "The cabinet's first answer wins. Below 50 morale contracts pay less. Doctrine is enacted on THEATER › CHAIN OF COMMAND.");
            Console.Orders(PageWarEffort, "Types run busiest first and idle ones are left out. OPPOSITION shows the last host sync.");
        }

        protected override void OnPageChanged(int index)
        {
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
                observedHq = hq;
                definitionsDirty = true;
                slowNext = 0f;
                infoGrid.ResetPage();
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
            RefreshSupply(null);
            for (int i = 0; i < 4; i++) economyStats.Set(i, "—", null, AvState.Inert);
            stock.Clear();
            stockTable.SetItems(stock);

            mandateStrip.Headline.Set("REPORT UNAVAILABLE");
            mandateStrip.Effect.Set("CONTRACT EFFECT / UNAVAILABLE");
            mandateStrip.SetSeal(null);
            mandateStrip.Bar.Set(0f, "—", AvState.Inert);
            RefreshCabinet(0);
            RefreshDoctrine(0);

            factionHeader.Set("NO RETURN FROM FACTION HQ", "Standing by for the selected faction and its live mission data.");
            factionHeader.SetLogo(null);
            for (int i = 0; i < 3; i++) effortStats.Set(i, "—", null, AvState.Inert);
            shownDefinitions.Clear();
            definitionSummary.Set(ClassLabels[definitionGroup] + " · STATISTICS UNAVAILABLE");
            definitionTable.SetItems(shownDefinitions);
            SetForceTotals(null);
            directorySummary.Set("UNAVAILABLE");
            infoGrid.SetData(0, infoLabelFn, alwaysFalseFn, null);
            RefreshSegments();
        }

        protected override string AmbientStatus() => observedHq == null ? "STANDING BY FOR FACTION HQ"
            : selectedPage == PageEconomy ? "TREASURY · PRODUCTION · SUPPLY"
            : selectedPage == PagePolitics ? "MANDATE · CABINET · DOCTRINE"
            : "ORDER OF BATTLE · AIRBASES · PLAYERS";

        private void RefreshFactionSelector()
        {
            AvControl own = factionBar.Controls[0], other = factionBar.Controls[1];
            own.Label = FactionLabel(source, "OWN FACTION");
            own.Latched = selectedFaction == 0;
            other.Label = FactionLabel(otherSource, "OPPOSITION");
            other.Latched = selectedFaction == 1;
            other.Interactable = otherSource != null;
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
            economyStats = AvStatRow.AddTo(page, "FUNDS", "FACTORIES", "WARHEADS", "STOCK");
            economyStats.SetHelp(0, "The faction's funds. Reinforcement waves, convoys and support are paid from them.");
            economyStats.SetHelp(1, "Factory zones the faction holds, out of every factory on the map.");
            economyStats.SetHelp(2, "Nuclear warheads stored at the faction's airbases.");
            economyStats.SetHelp(3, "Aircraft and vehicles held in reserve, ready to be fielded.");

            supplyHub = StrViewHub.Active;
            offNote = page.Add(new AvNote(page.Content, ""));

            donateCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "TREASURY & DONATION"));
            AvFlow donateFlow = donateCard.Flow;
            donateSection = donateFlow.Section(AvIcon.Coins, "HELP THE COUNTRY", "FROM YOUR ALLOCATION · ONE DONATION A MINUTE");
            donateBalance = donateFlow.Add(new AvRow(donateFlow.Content));
            var donateSpecs = new AvControl.Spec[DonateShares.Length];
            for (int i = 0; i < DonateShares.Length; i++)
            {
                int share = DonateShares[i];
                donateSpecs[i] = new AvControl.Spec(DonateWords[i], () => DonateShare(share), AvButtonStyle.Default);
            }
            donateBar = donateFlow.Add(new AvButtons(donateFlow.Content, donateSpecs));

            convoyCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "LOGISTICS CONVOYS"));
            AvFlow convoyFlow = convoyCard.Flow;
            convoySection = convoyFlow.Section(AvIcon.Truck, "CONVOYS", "BOUGHT FROM YOUR ALLOCATION · A DEPOT DELIVERS");
            for (int i = 0; i < StrViewModel.MaxConvoys; i++)
            {
                int index = i;
                AvRow row = convoyFlow.Add(new AvRow(convoyFlow.Content));
                row.SetShown(false);
                convoyRows[i] = row;
                convoyBuy[i] = row.AddTrailing(new AvControl.Spec("BUY", () => BuyConvoy(index), AvButtonStyle.Primary));
            }

            AvCard stockCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "RESERVE INVENTORY"));
            AvFlow stockFlow = stockCard.Flow;
            stockFlow.Section(AvIcon.BuildingFactory, "RESERVE STOCK", "READY TO FIELD");
            stockTable = stockFlow.Add(new AvTable<UnitDefinition>(stockFlow.Content, stockFlow.Ticker, 8, new[]
            {
                new AvColumn<UnitDefinition>("TYPE", DefinitionLabel, weight: 2f),
                new AvColumn<UnitDefinition>("CLASS", d => d is AircraftDefinition ? "AIRCRAFT" : "VEHICLE", fixedWidth: 74f),
                new AvColumn<UnitDefinition>("STOCK", d => AvNum.Fixed(SupportedSupply(observedHq, d), 0), fixedWidth: 52f,
                    align: TextAlignmentOptions.MidlineRight, state: _ => AvState.Info),
                new AvColumn<UnitDefinition>("LIVE", DefinitionLiveText, fixedWidth: 52f,
                    align: TextAlignmentOptions.MidlineRight, state: DefinitionLiveState),
            }, rowHelp: DefinitionTooltipForObserved));
            stockTable.EmptyText = "NOTHING IN RESERVE";
        }

        private void RefreshEconomy(FactionHQ hq, bool slow)
        {
            RefreshSupply(hq);
            float funds = hq.factionFunds;
            economyStats.Set(0, AvNum.Money(funds), funds < 0f ? "OWED" : null, funds < 0f ? AvState.Caution : AvState.Ready);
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
            if (side == 0) economyStats.Set(1, "—", "OFF", AvState.Inert);
            else if (total == 0) economyStats.Set(1, "NONE", "ON MAP", AvState.Inert);
            else economyStats.Set(1, held + "/" + total, "HELD", held * 2 >= total ? AvState.Ready : AvState.Caution, held / (float)total);

            int warheads = hq.GetWarheadStockpile();
            economyStats.Set(2, AvNum.Fixed(warheads, 0), "STORED", warheads > 0 ? AvState.Info : AvState.Inert);

            int reserve = CollectStock(hq);
            economyStats.Set(3, AvNum.Fixed(reserve, 0), "UNITS", reserve > 0 ? AvState.Ready : AvState.Caution);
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
            if (own && !str) offNote.Set("STRATEGIC COMMAND OFF");
            donateCard.SetShown(str);
            donateSection.SetShown(str);
            donateBalance.SetShown(str);
            donateBar.SetShown(str);
            if (!str)
            {
                for (int i = 0; i < convoyRows.Length; i++) convoyRows[i].SetShown(false);
                convoyCard.SetShown(false);
                convoySection.SetShown(false);
                supplyBound = null;
                return;
            }
            StrViewModel vm = live.Current;
            bool hasConvoys = vm.Supply.RowCount > 0;
            convoyCard.SetShown(hasConvoys);
            convoySection.SetShown(hasConvoys);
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

        // POLITICS

        private void BuildPoliticsPage(AvFlow page)
        {
            mandateStrip = page.Add(new MandateStrip(page.Content));
            mandateStrip.Bar.Set(0f, "—", AvState.Inert);
            mandateStrip.Headline.Set("AWAITING HOST");
            mandateStrip.Effect.Set("—");
            mandateStrip.Bar.Help = "Morale: the host's 0-100 mandate. It starts at 50; captures, losses and contract results move it, " +
                                    "and it scales contract money and XP.";

            cabinetCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "CABINET DECISION"));
            AvFlow cabinetFlow = cabinetCard.Flow;
            cabinetSection = cabinetFlow.Section(AvIcon.BuildingBank, "CABINET", "QUIET");
            cabinetBanner = cabinetFlow.Add(new StrCardBanner(cabinetFlow.Content));
            for (int i = 0; i < CabinetChoices; i++)
            {
                int index = i;
                cabinetChoices[i] = cabinetFlow.Buttons(new AvControl.Spec("CHOICE", () => PickCabinet(index), AvButtonStyle.Primary, AvIcon.Check));
                cabinetChoices[i].MinHeight = 30f;
                cabinetChoices[i].Controls[0].SingleLine();
            }
            cabinetNote = cabinetFlow.Add(new AvNote(cabinetFlow.Content, AvTextRole.DataSmall, emphasize: true) { MinHeight = 20f });

            doctrineCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ACTIVE DOCTRINE"));
            AvFlow doctrineFlow = doctrineCard.Flow;
            doctrineSection = doctrineFlow.Section(AvIcon.Crest, "THEATER DOCTRINE");
            doctrineRow = doctrineFlow.Add(new AvRow(doctrineFlow.Content));
            doctrineRow.BadgeSlot = true;
            doctrineRow.Help = "The doctrine in force and what OPS actions cost under it.";
            doctrineChange = doctrineRow.AddTrailing(new AvControl.Spec("CHANGE", () => AvConsole.Open(MfdSlots.Str, "CHAIN OF COMMAND"),
                AvButtonStyle.Default, AvIcon.ArrowRight, iconRight: true));
            doctrineChange.SingleLine();
            doctrineChange.Help = "Open THEATER › CHAIN OF COMMAND to enact a doctrine.";
        }

        private static int BandOf(float morale) => morale >= 80f ? 0 : morale >= 50f ? 1 : morale >= 25f ? 2 : 3;

        private void RefreshPolitics(FactionHQ hq)
        {
            bool known = TheaterState.TryGetShownMorale(hq.GetInstanceID(), out float morale, out float multiplier);
            mandateStrip.SetSeal(hq.faction == null ? null : hq.faction.factionColorLogo);
            AvState state = !known ? AvState.Inert : morale >= 50f ? AvState.Ready : AvState.Caution;
            mandateStrip.Headline.Set(known ? BandNames[BandOf(morale)] : "REPORT UNAVAILABLE", state);
            int percent = known ? Mathf.RoundToInt((multiplier - 1f) * 100f) : 0;
            mandateStrip.Bar.Set(known ? Mathf.Clamp01(morale / 100f) : 0f, known ? AvNum.Fixed(morale, 1) + " / 100" : "—", state);
            mandateStrip.Effect.Set(known ? "CONTRACTS " + AvNum.Signed(percent, 0) + "% MONEY / XP" : "—");

            byte side = SelectedSide();
            RefreshCabinet(selectedFaction == 0 ? side : (byte)0);
            RefreshDoctrine(side);
        }

        // Only our own cabinet's business is shown; side 0 hides the block.
        private void RefreshCabinet(byte side)
        {
            bool show = side != 0;
            cabinetCard.SetShown(show);
            cabinetSection.SetShown(show);
            cabinetNote.SetShown(show);
            WarCabinetCardView card = show ? WarState.GetCabinetCard(side) : default;
            if (!card.Valid)
            {
                cabinetBanner.SetShown(false);
                for (int i = 0; i < CabinetChoices; i++) cabinetChoices[i].SetShown(false);
                if (!show) return;
                cabinetSection.SetCaption("QUIET");
                cabinetNote.Set("No decision before the cabinet.", AvState.Inert);
                return;
            }

            bool waiting = card.ChosenIndex < 0;
            string clock = AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, card.ExpiresAt - WarState.GameTime)));
            cabinetSerial = card.Serial;
            cabinetSection.SetCaption(waiting ? "DECIDE · " + clock : "DECIDED");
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
                c.Help = choice.Summary;
            }

            string fallback = card.Choices != null && card.DefaultChoice >= 0 && card.DefaultChoice < card.Choices.Length
                ? card.Choices[card.DefaultChoice].Label.ToUpperInvariant() : "THE DEFAULT";
            cabinetNote.Set(waiting ? "Unanswered, the staff picks " + fallback + " in " + clock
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
            doctrineCard.SetShown(show);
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
                "OPS COST " + AvNum.PercentWhole(WarState.GetOpsCostFactor(side)), doc == WarDoctrine.None ? AvState.Inert : AvState.Ready);
            doctrineChange.Interactable = selectedFaction == 0;
        }

        // WAR EFFORT

        private void BuildWarEffortPage(AvFlow page)
        {
            AvCard summaryCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STRENGTH SUMMARY"));
            AvFlow summaryFlow = summaryCard.Flow;
            factionHeader = summaryFlow.Add(new FactionHeaderPart(summaryFlow.Content));
            effortStats = AvStatRow.AddTo(summaryFlow, "VALUE", "LOSSES", "MANPOWER");
            effortStats.SetHelp(0, "Credit worth of everything the faction has alive.");
            effortStats.SetHelp(1, "Units destroyed so far, every class.");
            effortStats.SetHelp(2, "Personnel alive across every class.");

            AvCard oobCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ORDER OF BATTLE"));
            AvFlow oobFlow = oobCard.Flow;
            oobFlow.Section(AvIcon.Stack2, "ORDER OF BATTLE", "LIVE / LOST");
            var classSpecs = new ButtonSpec[ClassLabels.Length];
            for (int i = 0; i < classSpecs.Length; i++)
            {
                int index = i;
                classSpecs[i] = new ButtonSpec(ClassLabels[i], () => SelectDefinitions(index), AvButtonStyle.Tab,
                    help: "List every " + ClassLabels[i].ToLowerInvariant().TrimEnd('s') + " type with its live and lost counts, busiest first.");
            }
            definitionTabs = MakeButtons(oobFlow, classSpecs);
            definitionSummary = oobFlow.Add(new AvNote(oobFlow.Content, AvTextRole.Micro));
            definitionTable = oobFlow.Add(new AvTable<UnitDefinition>(oobFlow.Content, oobFlow.Ticker, 8, new[]
            {
                new AvColumn<UnitDefinition>("TYPE / DESIGNATION", DefinitionLabel, weight: 2.2f),
                new AvColumn<UnitDefinition>("LIVE", DefinitionLiveText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLiveState),
                new AvColumn<UnitDefinition>("LOST", DefinitionLostText, fixedWidth: 52f, align: TextAlignmentOptions.MidlineRight, state: DefinitionLostState),
            }, rowHelp: DefinitionTooltipForObserved));
            definitionTable.EmptyText = "NO UNITS RECORDED";

            AvCard dirCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FACTION DIRECTORY"));
            AvFlow dirFlow = dirCard.Flow;
            dirFlow.Section(AvIcon.Runway, "DIRECTORY");
            infoTabs = dirFlow.Add(AvSegmented.Strip(dirFlow.Content, new[] { "AIRBASES", "PLAYERS" },
                () => infoMode == InfoMode.Airbases ? 0 : 1, SelectInfo));
            infoTabs.Options[0].Help = "List the faction's airbases with their operational state and aircraft count.";
            infoTabs.Options[1].Help = "List the players on this faction with their craft and score.";
            directorySummary = dirFlow.Add(new AvNote(dirFlow.Content, AvTextRole.DataSmall));
            infoGrid = AddGrid(dirFlow, 1, 6, readOnly: true, rowHeight: 40f);
        }

        private void RefreshWarEffort(FactionHQ hq, bool slow)
        {
            string name = hq.faction == null ? "FACTION" : hq.faction.factionName;
            string extended = hq.faction == null ? null : hq.faction.factionExtendedName;
            factionHeader.Set(name ?? "FACTION", (string.IsNullOrEmpty(extended)
                ? "FACTION STAFF RETURN" : extended.ToUpperInvariant()) + "  ·  SCORE " + AvNum.Fixed(hq.factionScore, 1));
            factionHeader.SetLogo(hq.faction == null ? null : hq.faction.factionColorLogo);

            MissionStatsTracker t = hq.missionStatsTracker;
            if (t == null)
                for (int i = 0; i < 3; i++) effortStats.Set(i, "—", null, AvState.Inert);
            else
            {
                float lost = Lost(t.units);
                effortStats.Set(0, AvNum.Money(Current(t.value)), "ALIVE", AvState.Ready);
                effortStats.Set(1, AvNum.Fixed(lost, 0), "UNITS", lost > 0f ? AvState.Caution : AvState.Inert);
                effortStats.Set(2, AvNum.Fixed(Current(t.manpower), 0), "CREW", AvState.Ready);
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
            definitionSummary.Set(ClassLabels[definitionGroup] + " · " +
                (stats == null ? "STATISTICS UNAVAILABLE" : shownDefinitions.Count + " TYPES · " + live + " LIVE · " + lost + " LOST"));
            definitionTable.SetItems(shownDefinitions);
        }

        private string DefinitionLiveText(UnitDefinition d) =>
            observedHq == null || observedHq.missionStatsTracker == null ? "—" : AvNum.Fixed(observedHq.missionStatsTracker.GetCurrentUnits(d), 0);

        private string DefinitionLostText(UnitDefinition d) =>
            observedHq == null || observedHq.missionStatsTracker == null ? "—" : AvNum.Fixed(observedHq.missionStatsTracker.GetLostUnits(d), 0);

        private static AvState DefinitionLiveState(UnitDefinition _) => AvState.Ready;

        private AvState DefinitionLostState(UnitDefinition d) =>
            observedHq != null && observedHq.missionStatsTracker != null && observedHq.missionStatsTracker.GetLostUnits(d) > 0
                ? AvState.Caution : AvState.Inert;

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
            // Full name first: short codes repeat across types (two building types are both "FAC").
            string name = !string.IsNullOrEmpty(definition.unitName) ? definition.unitName : definition.code;
            return string.IsNullOrEmpty(name) ? "UNIT" : name.ToUpperInvariant();
        }

        private static string DefinitionTooltip(UnitDefinition definition, FactionHQ hq)
        {
            if (definition == null) return "UNIT";
            string full = !string.IsNullOrEmpty(definition.unitName) ? definition.unitName : definition.code;
            string detail = hq == null || hq.missionStatsTracker == null ? "—"
                : AvNum.Fixed(hq.missionStatsTracker.GetCurrentUnits(definition), 0) + " LIVE  ·  " +
                  AvNum.Fixed(hq.missionStatsTracker.GetLostUnits(definition), 0) + " LOST  ·  " +
                  AvNum.Fixed(SupportedSupply(hq, definition), 0) + " IN STOCK";
            return (full ?? "UNIT").ToUpperInvariant() + " · " + detail;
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
