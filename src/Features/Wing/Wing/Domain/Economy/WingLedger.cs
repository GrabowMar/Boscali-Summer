using System.Collections.Generic;
using NuclearOption.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class WingLedger
    {
        private static readonly Dictionary<PersistentID, float> paid = new Dictionary<PersistentID, float>();

        private static readonly HashSet<PersistentID> sandboxed = new HashSet<PersistentID>();

        public static float Charged { get; private set; }
        public static float Refunded { get; private set; }

        internal struct Charge
        {
            public CallQuote Quote;
            public FactionHQ Hq;
            public AircraftDefinition Definition;

            public bool ViaHangar;

            public bool Sandbox;
        }

        public static void Reset()
        {
            paid.Clear();
            sandboxed.Clear();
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
            if (quote.Charge > 0f && GameManager.GetLocalPlayer(out Player player) && player != null)
            {
                player.AddAllocation(-quote.Charge);
                Charged += quote.Charge;
            }
            if (quote.TakeStock && hq != null) hq.ModifyUnitSupply(definition, -1);
            return new Charge { Quote = quote, Hq = hq, Definition = definition, ViaHangar = viaHangar, Sandbox = sandbox };
        }

        public static void Refund(Charge charge, Aircraft aircraft)
        {
            bool spawned = (object)aircraft != null;
            RefundPlan plan = CallCost.Refund(spawned, spawned && (aircraft == null || aircraft.disabled), charge.ViaHangar, charge.Quote.TakeStock,
                charge.Sandbox);
            if (plan.Allocation && charge.Quote.Charge > 0f && GameManager.GetLocalPlayer(out Player player) && player != null)
            {
                player.AddAllocation(charge.Quote.Charge);
                Refunded += charge.Quote.Charge;
            }
            if (plan.StockByHand != 0 && charge.Hq != null) charge.Hq.ModifyUnitSupply(charge.Definition, plan.StockByHand);
            if (plan.ReturnAircraft) aircraft.ReturnToInventory();
        }

        public static void Joined(Aircraft aircraft, Charge charge)
        {
            if (aircraft != null && charge.Quote.Charge > 0f) paid[aircraft.persistentID] = charge.Quote.Charge;
            if (aircraft != null && charge.Sandbox) sandboxed.Add(aircraft.persistentID);
        }

        public static void Returned(Aircraft aircraft)
        {
            if (aircraft == null) return;
            if (sandboxed.Remove(aircraft.persistentID) && aircraft.NetworkHQ != null && aircraft.definition != null)
                aircraft.NetworkHQ.ModifyUnitSupply(aircraft.definition, CallCost.HomeStock(sandbox: true));
            if (!paid.TryGetValue(aircraft.persistentID, out float cost)) return;
            paid.Remove(aircraft.persistentID);
            if (GameManager.GetLocalPlayer(out Player player) && player != null)
            {
                player.AddAllocation(cost);
                Refunded += cost;
            }
            WingLog.Logger.LogInfo($"[Economy] {aircraft.definition.unitName} home: {CallCost.Money(cost)} back");
        }

        public static void Forget(Aircraft aircraft)
        {
            if (aircraft == null) return;
            paid.Remove(aircraft.persistentID);
            sandboxed.Remove(aircraft.persistentID);
        }
    }
}
