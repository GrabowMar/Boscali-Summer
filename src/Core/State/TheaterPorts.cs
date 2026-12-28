using NuclearOption.Networking;

namespace BoscaliSummer.Core.State;

/// <summary>
/// What other features may ask of the theatre war by faction: force census, morale, contract pay multiplier, main effort,
/// high command and active events.
/// </summary>
internal interface ITheaterWarPort
{
    bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census);
    bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled);
    bool TryGetContractMultiplier(int factionId, out float multiplier);
    bool TryGetMorale(int factionId, out float morale);
    bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier);
    void AwardMorale(int factionId, float delta);
    bool TryGetMainEffort(string factionName, out string objectiveLabel);
    TheaterState.IHighCommandHandler HighCommand { get; }
    TheaterState.IActiveEventsHandler ActiveEvents { get; }
}

internal interface ITheaterUrbanPort
{
    TheaterState.IUrbanSiegeHandler UrbanSiege { get; }
    bool IsBaseUnderAttack { get; }
    bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells);
    bool TryFortifyAi(Airbase airbase, FactionHQ owner, int shells);
}

internal interface ITheaterZoneUrbanPort
{
    bool TryFortifyZone(int zoneId, byte side);
    bool QueryZoneUrban(int zoneId, out int tier, out int intactNests, out int initialNests);
}
