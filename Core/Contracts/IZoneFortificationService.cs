using NuclearOption.Networking;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IZoneFortificationService
    {
        bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells);

        bool TryFortifyFor(Airbase airbase, FactionHQ owner, int shells);
    }
}
