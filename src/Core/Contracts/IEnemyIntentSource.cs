namespace BoscaliSummer.Core.Contracts
{
    internal interface IEnemyIntentSource
    {
        bool TryGetMainEffort(string factionName, out string objectiveLabel);
    }
}
