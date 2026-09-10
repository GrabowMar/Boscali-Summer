using System;

namespace BoscaliSummer.Features.Support.Domain.Calls
{
    internal static class AllocationRules
    {
        private const float Slack = 0.001f;

        public static bool CanAfford(float balance, float cost) =>
            float.IsFinite(balance) && float.IsFinite(cost) && cost >= 0f && balance + Slack >= cost;

        public static float AfterSpend(float balance, float cost) => Math.Max(0f, balance - cost);

        public static float AfterRefund(float balance, float amount) => balance + Math.Max(0f, amount);
    }
}
