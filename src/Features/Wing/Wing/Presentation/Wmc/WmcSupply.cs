using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcSupply : IWmcPage
    {
        private static readonly string ClientWhy = ShopRules.WingReason(WingBlock.Client, default);

        private AvFlow flow;
        private WmcSubPages sections;
        private const int Airframes = 0, CrewAndBase = 1, Equipment = 2;
        private readonly WmcLoadout loadout = new WmcLoadout();
        private bool relayout;

        private WmcContext last;
        private bool snapFresh;
        private Aircraft caller;
        private FactionHQ hq;
        private bool client;
        private ShopWing wing;
        private ShopAirframe air;
        private ShopQuote quote;
        private AircraftDefinition selected;
        private Airbase field;

        private string hint;
        private int hintKey = int.MinValue;

        public string Hint => hint;

        public string Alert => sections != null && sections.Current == Equipment ? loadout.Alert : null;

        public void Build(AvFlow pageFlow, AvTicker pageTicker, int index)
        {
            flow = pageFlow;
            BuildPin(flow);
            BuildInbound();
            BuildAdopt();
            sections = WmcSubPages.AddTabbed(flow,
                new[] { "AIRFRAMES", "CREW & BASE", "EQUIPMENT" },
                new[] { AvIcon.Plane, AvIcon.UsersGroup, AvIcon.Stack2 });
            BuildAirframe(sections.Flow(Airframes));
            BuildPilot(sections.Flow(CrewAndBase));
            BuildBase(sections.Flow(CrewAndBase));
            BuildFit(sections.Flow(Equipment));
            loadout.BuildEditor(sections.Flow(Equipment));
            WmcLoadout.BuildMine(sections.Flow(Equipment), index);
        }

        private static string StepCaption(string text, string cls) => AvStates.Glyph(WmcState.Of(cls)) + text;

        private void Snapshot(WmcContext c, bool force)
        {
            last = c;
            snapFresh = force;
            client = c.Client;
            WingService w = c.Wing;

            caller = WingRequisition.CallerOf(w, client);
            hq = WingRequisition.HqOf(caller);
            WingRequisition.RefreshLists(caller, force);
            WingRequisition.SelectDefault(caller);
            wing = WingRequisition.Wing(caller);
            if (client) wing.Host = false;
            selected = WingRequisition.Selected;
            air = selected != null ? WingRequisition.For(selected, hq) : default;
            quote = selected != null ? ShopRules.Quote(wing, air) : default;
            field = selected != null && !client ? WingRequisition.PickField(caller, selected) : null;
        }

        public void Refresh(WmcContext c)
        {
            if (!ReferenceEquals(last, c) || !snapFresh) Snapshot(c, false);
            snapFresh = false;
            RefreshInbound();
            RefreshAdopt(c);
            RefreshAirframe();
            RefreshPilot();
            RefreshFit();
            loadout.Refresh(c, selected);
            RefreshBase();
            RefreshPin();
            if (relayout)
            {
                relayout = false;
                flow.RequestRelayout();
            }
            int k = (client ? 1 : 0) + inboundCount * 2;
            if (k == hintKey) return;
            hintKey = k;
            hint = SupplyWords.Hint(client, inboundCount);
        }

        public void Shown(WmcContext c)
        {
            Snapshot(c, true);
            pinSet = false;
        }

        private WmcDispatchCard dispatch;
        private AvControl requisition;
        private int pinKey = int.MinValue;
        private bool pinSet;
        private AircraftDefinition pinSelected;
        private WingPilot pinPilot;
        private Airbase pinField;
        private string pinFit;
        private const float RequisitionQuiet = 0.6f;
        private float requisitionQuiet;

        private void BuildPin(AvFlow f)
        {
            dispatch = f.Add(new WmcDispatchCard(f.Content, SupplyWords.Requisition(0f), () => { WmcMotion.Punch(requisition); Requisition(); }));
            requisition = dispatch.Button;
        }

        private void RefreshPin()
        {
            WingPilot pilot = client ? null : WingPilotRoster.Upcoming;
            string fit = WingRequisition.FitOf(selected);
            int key;
            unchecked
            {
                key = (int)quote.Wing * 3 + (int)quote.Tile * 29 + (int)(quote.Price * 10f) * 7 + (quote.OverLimit ? 1013 : 0)
                    + WingRequisition.FuelPercent * 131 + inboundCount * 17 + wing.FactionAi * 37 + (int)(wing.FactionAiLimit * 10f) * 41
                    + wing.Members * 43 + wing.Pending * 47 + (int)wing.Mode * 53 + (client ? 59 : 0) + wing.PlayerRank * 61
                    + (wing.Sandbox ? 67 : 0) + (int)ShopRules.WingBlocker(wing) * 71 + Mathf.RoundToInt(wing.Funds * 10f) * 73 + air.FactionStock * 79;
            }
            if (pinSet && key == pinKey && ReferenceEquals(selected, pinSelected) && ReferenceEquals(pilot, pinPilot)
                && ReferenceEquals(field, pinField) && ReferenceEquals(fit, pinFit)) return;
            pinSet = true;
            pinKey = key;
            pinSelected = selected;
            pinPilot = pilot;
            pinField = field;
            pinFit = fit;

            string cls = "info", word = client ? "CLIENT" : ShopRules.State(quote, selected != null, inboundCount, out cls);
            string blocker;
            if (selected == null)
            {
                WingBlock b = client ? WingBlock.Client : ShopRules.WingBlocker(wing);
                blocker = b != WingBlock.None ? "BLOCKED · " + ShopRules.WingReason(b, wing) : null;
                dispatch.Set(word, WmcState.Of(cls), "NO AIRFRAME", null, "Choose an aircraft under AIRFRAMES.",
                    blocker, blocker != null ? "warn" : "");
                dispatch.SetMeta(client ? "THE HOST REQUISITIONS" : "");
            }
            else
            {
                string line = ShopRules.DispatchLine(pilot != null ? WmcText.Cut(pilot.Callsign, PilotPick.CallsignChars) : null, SupplyWords.Fit(fit),
                    WingRequisition.FuelPercent, field != null ? BaseName.Short(WingRequisition.NameOf(field)) : null);
                blocker = ShopRules.Blocker(quote, wing, air);

                string runway = field != null
                    ? SupplyWords.ShortRunway(selected.unitName, SupplyWords.Code(selected.code, selected.unitName), WingRequisition.RunwayOf(field),
                        WingRequisition.FuelPercent)
                    : null;
                string level = blocker != null || runway != null ? "warn" : quote.OverLimit ? "info" : "ok";
                dispatch.Set(word, WmcState.Of(cls), selected.unitName + " · " + Credits.Price(quote.Price), IconFactory.Aircraft(selected), line,
                    blocker ?? runway ?? (quote.OverLimit ? ShopRules.OverLimitNote(wing) : null), level);
                dispatch.SetMeta(client ? "THE HOST REQUISITIONS" : SupplyWords.FundsAfter(wing.Sandbox, quote.Price, wing.Funds, air.FactionStock));
            }

            bool go = !client && selected != null && quote.Allowed;
            requisition.Label = selected != null ? SupplyWords.Requisition(quote.Price) : "REQUISITION";
            requisition.Interactable = go;
            requisition.Help = client ? ClientWhy : selected == null ? "Pick an airframe first."
                : blocker ?? "Send the requisition: it is checked again as it goes, and answered in the same words.";
            relayout = true;
        }

        private void Requisition()
        {
            if (last == null || Time.unscaledTime < requisitionQuiet) return;
            WmcUi.Order(last, () =>
            {
                AircraftDefinition d = WingRequisition.Selected;
                if (d == null) return;
                if (!ReferenceEquals(pinSelected, d)) WmcPanel.Instance?.Refresh();
                OrderResult sent = WingOrders.Run(new WingOrder
                {
                    Kind = OrderKind.Call, Number = 1,
                    Call = new CallSpec
                    {
                        Airframe = d.jsonKey, Field = pinField != null ? WingRequisition.KeyOf(pinField) : null,
                        Pilot = pinPilot != null ? pinPilot.Callsign : null, Fit = pinFit, Fuel = WingRequisition.FuelPercent / 100f,
                    },
                });
                if (sent.Accepted) requisitionQuiet = Time.unscaledTime + RequisitionQuiet;
                WmcPanel.Instance?.Refresh();
            });
        }
    }
}
