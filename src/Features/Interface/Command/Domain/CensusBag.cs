using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class CensusBag
    {
        internal static void Apply(TacticalTheaterState s, in TheaterCensus c)
        {
            s.ContestedAirbaseCount = c.BasesContested;
            s.ActiveClashesCount = c.SectorsContested;
            s.TerritoryControlRatio = TheaterReadout.AlliedShare(c.SectorsFriendly, c.SectorsHostile);

            int air = c.AirFriendly + c.AirHostileTracked;
            s.AirSuperiorityRatio = c.AirFriendly >= 0 && c.AirHostileTracked >= 0 && air > 0 ? c.AirFriendly / (float)air : float.NaN;

            s.DefconLevel = c.Threat;
            s.ActiveThreatWarning = c.Threat == 0 ? "" : TheaterWords.Threat(c.Threat, c.ThreatWhy);
        }
    }
}
