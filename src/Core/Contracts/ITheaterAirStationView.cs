namespace BoscaliSummer.Core.Contracts
{
    internal interface ITheaterAirStationView
    {
        bool TryGetStation(string faction, out float x, out float z, out float radiusMeters);
    }
}
