namespace BoscaliSummer.Core.Contracts
{
    internal interface IPlayerPerks
    {
        int Grade(ulong playerId, string lane);
    }
}
