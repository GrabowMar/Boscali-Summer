using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Strategic.Domain
{
    internal static class ThreatLevelRules
    {
        internal static byte Level(in TheaterCensus c, out TheaterThreatWhy why)
        {
            why = TheaterThreatWhy.None;
            if (!c.Known) return 0;
            int bases = c.BasesContested, sectors = c.SectorsContested, ours = c.AirFriendly, theirs = c.AirHostileTracked;
            bool airKnown = ours >= 0 && theirs >= 0;
            bool outnumbered = airKnown && theirs > ours;

            if (bases >= 2) { why = TheaterThreatWhy.BasesContested; return 1; }
            if (bases == 1 && outnumbered) { why = TheaterThreatWhy.BaseContested; return 1; }
            if (bases == 1) { why = TheaterThreatWhy.BaseContested; return 2; }
            if (airKnown && theirs >= 4 && theirs > 2 * ours) { why = TheaterThreatWhy.AirOutnumbered; return 2; }
            if (sectors >= 8) { why = TheaterThreatWhy.GroundContact; return 3; }
            if (outnumbered) { why = TheaterThreatWhy.AirOutnumbered; return 3; }
            if (theirs > 0) { why = TheaterThreatWhy.AirContact; return 4; }
            if (sectors >= 1) { why = TheaterThreatWhy.GroundContact; return 4; }
            if (bases >= 0 && airKnown && sectors >= 0) { why = TheaterThreatWhy.Nominal; return 5; }
            return 0;
        }
    }
}
