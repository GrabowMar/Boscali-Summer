namespace BoscaliSummer.Core.Contracts
{
    internal interface ITheaterCensusSource { bool TryMeasure(FactionHQ hq, out TheaterCensus census); }
}
