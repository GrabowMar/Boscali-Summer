using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Calls
{
    internal readonly struct PriceInputs
    {
        public readonly bool Degraded;
        public readonly string DegradedReason;
        public readonly bool Exploit;
        public readonly float EventMultiplier;
        public readonly float Scale;

        public PriceInputs(bool degraded, string degradedReason, bool exploit, float eventMultiplier, float scale)
        {
            Degraded = degraded;
            DegradedReason = degradedReason;
            Exploit = exploit;
            EventMultiplier = eventMultiplier;
            Scale = scale;
        }
    }

    internal readonly struct CallQuote
    {
        public readonly int Cost;
        public readonly string Reason;

        public CallQuote(int cost, string reason)
        {
            Cost = cost;
            Reason = reason;
        }
    }

    internal static class CallPricing
    {
        public const float DegradedFactor = 0.40f, ExploitFactor = -0.25f;

        public static CallQuote Quote(int rung, in PriceInputs p)
        {
            float ev = FrontRules.Sane(p.EventMultiplier);
            float price = CallSheet.BasePrice(rung)
                * (p.Degraded ? 1f + DegradedFactor : 1f)
                * (p.Exploit ? 1f + ExploitFactor : 1f)
                * ev * FrontRules.Sane(p.Scale);
            int cost = Math.Max(1, (int)Math.Round(price, MidpointRounding.AwayFromZero));

            string reason = "";
            float best = 0.005f;
            if (p.Degraded) Consider(DegradedFactor, string.IsNullOrEmpty(p.DegradedReason) ? "DEGRADED" : p.DegradedReason, ref best, ref reason);
            if (p.Exploit) Consider(ExploitFactor, "EXPLOIT", ref best, ref reason);
            Consider(ev - 1f, "EVENT", ref best, ref reason);
            return new CallQuote(cost, reason);
        }

        private static void Consider(float modifier, string label, ref float best, ref string reason)
        {
            float size = Math.Abs(modifier);
            if (size < best) return;
            best = size;
            int percent = (int)Math.Round(size * 100f, MidpointRounding.AwayFromZero);
            reason = (modifier > 0f ? "+" : "-") + percent + " % " + label;
        }
    }
}
