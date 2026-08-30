namespace BoscaliSummer.Core.Game
{
    internal static class TreasuryCredit
    {
        public static void Add(FactionHQ hq, float amount)
        {
            if (hq == null || !(amount > 0f)) return;
            hq.excessFundsThreshold += amount;
            hq.AddFunds(amount);
        }
    }
}
