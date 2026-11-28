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

        public static RefundPlan Refund(bool spawned, bool destroyed, bool viaHangar, bool tookStock, bool sandbox = false) => new RefundPlan
        {
            Allocation = true,
            StockByHand = sandbox ? (spawned && !destroyed ? -1 : 0) : !spawned && (viaHangar || tookStock) ? 1 : 0,
            ReturnAircraft = spawned && !destroyed,
        };

        public static int HomeStock(bool sandbox) => sandbox ? -1 : 0;

        public static string Money(float value) => Credits.Text(value);
    }
}
