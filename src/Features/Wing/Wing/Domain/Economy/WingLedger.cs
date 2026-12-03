using System.Collections.Generic;
using NuclearOption.Networking;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class WingLedger
    {
        private static readonly Dictionary<PersistentID, Charge> paid = new Dictionary<PersistentID, Charge>();

        public static float Charged { get; private set; }
        public static float Refunded { get; private set; }

        internal sealed class Charge
        {
            public CallQuote Quote;
            public FactionHQ Hq;
            public AircraftDefinition Definition;
            public Player Payer;
            public readonly LaunchCancellation Cancellation = new LaunchCancellation();
            public bool ViaHangar;

            public bool Sandbox;
        }

        public static void Reset()
        {
            paid.Clear();
            Charged = Refunded = 0f;
        }

        public static CallQuote Quote(AircraftDefinition definition, FactionHQ hq, bool viaHangar, bool sandbox, float price = -1f)
        {
            GameManager.GetLocalPlayer(out Player player);
            return CallCost.Quote((price >= 0f ? price : definition != null ? definition.value : 0f), player != null ? player.Allocation : 0f,
                hq != null && definition != null ? hq.GetUnitSupply(definition) : 0, sandbox, viaHangar);
        }

        public static Charge Take(CallQuote quote, FactionHQ hq, AircraftDefinition definition, bool viaHangar, bool sandbox = false)
        {
            var charge = new Charge { Quote = quote, Hq = hq, Definition = definition, ViaHangar = viaHangar, Sandbox = sandbox };
            if (quote.Charge > 0f && GameManager.GetLocalPlayer(out Player player) && player != null)
            {
                player.AddAllocation(-quote.Charge);
                charge.Payer = player;
                Charged += quote.Charge;
            }
            if (quote.TakeStock && hq != null) hq.ModifyUnitSupply(definition, -1);
            return charge;
        }

        public static LaunchAirframe StateOf(Charge charge, Aircraft aircraft)
        {
            if (ReferenceEquals(aircraft, null)) return LaunchAirframe.Missing;
            if (aircraft == null) return LaunchAirframe.Lost;
            if (charge.Hq == null || aircraft.NetworkHQ != charge.Hq || aircraft.definition != charge.Definition ||
                !aircraft.IsServer || aircraft.Player != null) return LaunchAirframe.Transferred;
            if (aircraft.unitState == Unit.UnitState.Returned) return LaunchAirframe.Returned;
            if (aircraft.disabled || aircraft.HasEjected()) return LaunchAirframe.Lost;
            Pilot p = AircraftReadout.PrimaryPilot(aircraft);
            return !aircraft.LocalSim || WingService.Instance?.IsMember(aircraft) == true ||
                (p != null && (p.playerControlled || p.playerState != null && ReferenceEquals(p.currentState, p.playerState)))
                ? LaunchAirframe.Transferred : LaunchAirframe.Owned;
        }

        public static void Refund(Charge charge, Aircraft aircraft, bool mayStillSpawn)
        {
            if (!GameAccess.IsServer()) return;
            LaunchAirframe state = StateOf(charge, aircraft);
            RefundPlan plan = charge.Cancellation.Cancel(state, mayStillSpawn, !charge.Sandbox && (charge.ViaHangar || charge.Quote.TakeStock));
            ApplyRefund(charge, aircraft, plan);
        }

        public static void LateDelivery(Charge charge, Aircraft aircraft)
        {
            if (!GameAccess.IsServer()) return;
            ApplyRefund(charge, aircraft, charge.Cancellation.ArrivedAfterCancellation(StateOf(charge, aircraft)));
        }

        internal static void HangarClosed(Charge charge)
        {
            if (charge != null && GameAccess.IsServer()) ApplyRefund(charge, null, charge.Cancellation.ClosedWithoutDelivery());
        }

        private static void ApplyRefund(Charge charge, Aircraft aircraft, RefundPlan plan)
        {
            if (plan.Allocation) RefundAllocation(charge);
            if (plan.StockByHand != 0 && charge.Hq != null) charge.Hq.ModifyUnitSupply(charge.Definition, plan.StockByHand);
            if (!plan.ReturnAircraft) return;
            MarkSandbox(aircraft, charge);
            aircraft.ReturnToInventory();
        }

        private static void RefundAllocation(Charge charge)
        {
            if (charge.Payer == null || !charge.Payer.IsServer) return;
            charge.Payer.AddAllocation(charge.Quote.Charge);
            charge.Payer = null;
            Refunded += charge.Quote.Charge;
        }

        public static void Joined(Aircraft aircraft, Charge charge)
        {
            if (aircraft != null && charge.Payer != null) paid[aircraft.persistentID] = charge;
            MarkSandbox(aircraft, charge);
        }

        public static void MarkSandbox(Aircraft aircraft, Charge charge)
        {
            if (charge.Sandbox && aircraft != null && aircraft.NetworkHQ == charge.Hq && aircraft.definition == charge.Definition)
                SandboxAirframe.Mark(aircraft);
        }

        public static void Returned(Aircraft aircraft)
        {
            if (aircraft == null) return;
            if (!paid.TryGetValue(aircraft.persistentID, out Charge charge)) return;
            paid.Remove(aircraft.persistentID);
            RefundAllocation(charge);
            WingLog.Logger.LogInfo($"[Economy] {aircraft.definition.unitName} home: {CallCost.Money(charge.Quote.Charge)} back");
        }

        public static void Forget(Aircraft aircraft)
        {
            if (aircraft == null) return;
            Forget(aircraft.persistentID);
        }

        public static void Forget(PersistentID id)
        {
            paid.Remove(id);
        }
    }
}
