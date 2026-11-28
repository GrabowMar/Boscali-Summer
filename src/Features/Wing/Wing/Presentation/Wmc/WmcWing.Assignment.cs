using NuclearOption.Networking;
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
    internal sealed partial class WmcWing
    {
        private WingAssignLine assign;
        private AvControl assignAir, assignLocal;
        private readonly ConfirmGate localGate = new ConfirmGate();
        private readonly InboundRow[] inboundRows = new InboundRow[8];
        private int barKey = int.MinValue, iconFor = int.MinValue;
        private string airWhy, localWhy;

        private void BuildAssignment(AvFlow f)
        {
            assign = f.Add(new WingAssignLine(f.Content));
        }

        private void RefreshAssignment()
        {
            WingPilot p = inspected;
            int at = IndexOf(p);
            PilotStatus s = at >= 0 ? status[at] : PilotStatus.Free;
            WingMember m = s == PilotStatus.Flying ? WmcPilots.MemberOf(p, wing) : null;
            int row = m != null ? WingRows.IndexOf(last.Rows, last.Count, m.Aircraft.persistentID.Id) : -1;
            InboundRow launch = default;
            bool isInbound = (s == PilotStatus.Flying || s == PilotStatus.Inbound) && FindLaunch(p, out launch);
            float left = at >= 0 ? localLeft[at] : -1f;
            float cost = s == PilotStatus.Downed || s == PilotStatus.Missing ? WingSearchAndRescue.LocalCost(p) : -1f;
            float funds = cost > 0f && GameManager.GetLocalPlayer(out Player player) && player != null ? player.Allocation : 0f;
            bool asking = localGate.IsArmed(p.Callsign, Time.unscaledTime);

            string air = null;
            PilotDismounted survivor = s == PilotStatus.Downed ? WingSearchAndRescue.SurvivorOf(p) : null;
            bool airCan = survivor != null && wing != null && wing.CanRescue(survivor, out air);
            if (s == PilotStatus.Downed && survivor == null) air = SquadronWords.LocalGone;
            int key;
            unchecked
            {
                key = scanVersion * 31 + at * 7 + (asking ? 5 : 0) + (int)(funds * 10f) * 13 + (int)(cost * 10f) * 17
                    + (left >= 0f ? (int)left + 1 : 0) * 19 + (airCan ? 23 : 0) + (air != null ? air.GetHashCode() : 0)
                    + (row >= 0 ? last.Rows[row].Duty * 29 + last.Rows[row].Behaviour * 37 + last.Rows[row].Flags * 41 + last.Rows[row].Element * 43 : 0)
                    + (isInbound ? (int)launch.Phase * 47 + 1 : 0);
            }
            if (key == barKey) return;
            barKey = key;
            relayout = true;
            bool next = ReferenceEquals(p, upcoming);
            assign.SetRail(SquadronWords.Rail(s, next));
            AircraftDefinition current = m != null ? m.Aircraft.definition : isInbound ? launch.Type : null;
            assign.SetText(WmcText.Cut(SquadronWords.Airframe(current?.unitName, p.LastAircraft), 44),
                Slot(p, s, next, m, row, isInbound, launch, left, cost, airCan));
            SetIcon(current ?? LastFlown(p));

            int rescuer = s == PilotStatus.Rescue ? number[at] : 0;
            airWhy = SquadronWords.AirWhy(s, false) ?? (airCan ? null : "AIR SAR · " + air);
            SetSar(assignAir, SquadronWords.AirLabel(rescuer), airWhy == null, rescuer > 0, airWhy ?? SquadronWords.AirTip);

            string countdown = left >= 0f ? WmcText.Clock(left) : null;
            if (SquadronWords.LocalWhy(s, false) is string stateWhy) localWhy = stateWhy;
            else localWhy = WingSearchAndRescue.CanOrganizeLocalRecovery(p, out string why) ? null : why;
            SetSar(assignLocal, SquadronWords.LocalLabel(asking, countdown), localWhy == null, asking || countdown != null,
                localWhy ?? SquadronWords.LocalTip(Credits.Price(cost)));
        }

        private string Slot(WingPilot p, PilotStatus s, bool next, WingMember m, int row, bool isInbound, in InboundRow launch, float left,
            float cost, bool airCan)
        {
            switch (s)
            {
                case PilotStatus.Flying:
                    if (isInbound) return "#" + AvNum.Fixed(m != null ? m.Number : 0, 0) + " · "
                        + SquadronWords.InboundSlot(InboundWords.Phase(launch.Phase), FieldName(launch.Field));
                    if (m == null || row < 0) return SquadronWords.Row(s, false, 0);
                    return SquadronWords.FlyingSlot(m.Number, "ELEMENT " + WmcText.Cut(wing.Roster.Name(last.Rows[row].Element), 12),
                        WingRows.State(last.Rows[row]));
                case PilotStatus.Inbound:
                    return isInbound ? SquadronWords.InboundSlot(InboundWords.Phase(launch.Phase), FieldName(launch.Field))
                        : SquadronWords.InboundSlot(InboundWords.Phase(InboundPhase.Queued), null);
                case PilotStatus.Downed: return SquadronWords.DownedSlot(Credits.Price(cost), airCan);
                case PilotStatus.Rescue: return SquadronWords.RescueSlot(number[IndexOf(p)]);
                case PilotStatus.Missing: return SquadronWords.MissingSlot(Credits.Price(cost), WmcText.Clock(WingSearchAndRescue.LocalRecoveryDuration));
                case PilotStatus.LocalSar: return SquadronWords.LocalSarSlot(WmcText.Clock(left));
                case PilotStatus.Captured: return SquadronWords.CapturedSlot;
                case PilotStatus.Kia: return SquadronWords.KiaSlot(p.LossCause, p.KilledBy);
                default: return SquadronWords.FreeSlot(next);
            }
        }

        private static string FieldName(Airbase field) => field != null ? BaseName.Short(WingRequisition.NameOf(field)).ToUpperInvariant() : null;

        private bool FindLaunch(WingPilot p, out InboundRow launch)
        {
            launch = default;
            if (p == null || SpawnService.Instance == null) return false;
            int n = SpawnService.Instance.Inbound(inboundRows);
            for (int i = 0; i < n && i < inboundRows.Length; i++)
                if (ReferenceEquals(inboundRows[i].Pilot, p))
                {
                    launch = inboundRows[i];
                    return true;
                }
            return false;
        }

        private static AircraftDefinition LastFlown(WingPilot p)
        {
            Encyclopedia enc = Encyclopedia.i;
            if (p == null || string.IsNullOrEmpty(p.LastAircraft) || enc == null || enc.aircraft == null) return null;
            foreach (AircraftDefinition d in enc.aircraft)
                if (d != null && d.unitName == p.LastAircraft) return d;
            return null;
        }

        private void SetIcon(AircraftDefinition d)
        {
            int k = d != null ? d.GetHashCode() : 0;
            if (k == iconFor) return;
            iconFor = k;
            assign.SetIcon(d != null ? IconFactory.Aircraft(d) : null);
        }

        private static void SetSar(AvControl b, string label, bool on, bool latched, string tip)
        {
            b.Label = label;
            b.Latched = latched;
            b.Interactable = on;
            b.Help = tip;
        }

        private void AirSar()
        {
            WingPilot p = inspected;
            if (last == null || p == null || client || airWhy != null) return;
            WmcUi.Order(last, () =>
            {
                PilotDismounted survivor = WingSearchAndRescue.SurvivorOf(p);
                if (survivor == null) return;
                WingOrders.Run(new WingOrder { Kind = OrderKind.Rescue, Units = new[] { survivor.persistentID.Id } });
                barKey = int.MinValue;
                WmcPanel.Instance?.Refresh();
            });
        }

        private void LocalSar()
        {
            WingPilot p = inspected;
            if (p == null || client || localWhy != null) return;
            if (!localGate.Press(p.Callsign, Time.unscaledTime))
            {
                WingToast.Show(SquadronWords.LocalAsk(WmcText.Cut(p.Callsign, PilotPick.CallsignChars), Credits.Price(WingSearchAndRescue.LocalCost(p)),
                    WmcText.Clock(WingSearchAndRescue.LocalRecoveryDuration)));
            }
            else WingSearchAndRescue.OrganizeLocalRecovery(p);
            barKey = int.MinValue;
            WmcPanel.Instance?.Refresh();
        }
    }
}
