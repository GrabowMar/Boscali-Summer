namespace BoscaliSummer.Core.Contracts
{
    internal interface IFactionMoraleView
    {
        bool TryGetContractMultiplier(int factionId, out float multiplier);

        bool TryGetMorale(int factionId, out float morale);

        bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier);

        void Award(int factionId, float delta);
    }
}
