using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IAceWingRoster
    {
        void CopyAceAircraft(List<KeyValuePair<string, Aircraft>> destination);
    }
}
