using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal struct CallQuote
    {
        public bool Allowed;
        public float Charge;
        public bool TakeStock;
        public string Reason;
    }

    internal struct RefundPlan
    {
        public bool Allocation, ReturnAircraft;
        public int StockByHand;
    }

    internal enum LaunchAirframe { Missing, Owned, Transferred, Lost, Returned }

    internal sealed class LaunchCancellation
    {
        private bool cancelled;
        private bool heldStock;
        public bool WaitingForHangar { get; private set; }

        public RefundPlan Cancel(LaunchAirframe state, bool mayStillSpawn, bool tookStock)
        {
            if (cancelled) return default;
            cancelled = true;
            WaitingForHangar = state == LaunchAirframe.Missing && mayStillSpawn;
            heldStock = WaitingForHangar && tookStock;
            return new RefundPlan
            {
                Allocation = true,
                ReturnAircraft = state == LaunchAirframe.Owned,
                StockByHand = state == LaunchAirframe.Missing && !WaitingForHangar && tookStock ? 1 : 0,
            };
        }

        public RefundPlan ArrivedAfterCancellation(LaunchAirframe state)
        {
            if (!WaitingForHangar || state == LaunchAirframe.Missing) return default;
            WaitingForHangar = false;
            heldStock = false;
            return new RefundPlan { ReturnAircraft = state == LaunchAirframe.Owned };
        }

        public RefundPlan ClosedWithoutDelivery()
        {
            if (!WaitingForHangar) return default;
            WaitingForHangar = false;
            return new RefundPlan { StockByHand = heldStock ? 1 : 0 };
        }
    }

    internal static class CallCost
    {
        public static CallQuote Quote(float price, float allocation, int stock, bool sandbox, bool viaHangar)
        {
            if (sandbox) return new CallQuote { Allowed = true };
            if (stock <= 0) return new CallQuote { Reason = "none of that type in the faction's stock" };
            if (allocation < price)
                return new CallQuote { Reason = $"needs {Money(price)}, the allocation holds {Money(allocation)}" };
            return new CallQuote { Allowed = true, Charge = price, TakeStock = !viaHangar };
        }

        public static CallQuote Recruit(float value, float rate, float allocation, bool sandbox, bool paid)
        {
            float price = sandbox || paid ? 0f : value * Scalar.Clamp01(rate);
            if (allocation < price)
                return new CallQuote { Reason = $"needs {Money(price)}, the allocation holds {Money(allocation)}" };
            return new CallQuote { Allowed = true, Charge = price };
        }

        public static string Money(float value) => Credits.Text(value);
    }
}
