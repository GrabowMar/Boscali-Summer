namespace BoscaliSummer.Core.Contracts
{
    internal interface IConvoyPurchase
    {
        bool TryBuyCheapest(int factionInstanceId, float subsidy, string source, out string group, out int cost, out string why);
    }
}
