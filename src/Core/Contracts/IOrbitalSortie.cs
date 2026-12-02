namespace BoscaliSummer.Core.Contracts
{
    /// <summary>Capability installed on aircraft that can fly the SPACE desk's airborne intercept.</summary>
    internal interface IOrbitalSortie
    {
        bool BoosterFitted { get; }
    }
}
