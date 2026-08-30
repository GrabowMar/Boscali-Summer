namespace BoscaliSummer.Core.Contracts
{
    internal interface ITheaterCensusSource
    {
        bool TryMeasure(FactionHQ hq, out TheaterCensus census);

        bool TryGetLatest(out TheaterCensus census, out float appliedAtUnscaled);
    }
}
