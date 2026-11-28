using NuclearOption.Networking;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal SofResult RunSofVerb(Player player, in SpaceCommand command) =>
            sof == null ? new SofResult(SofOutcome.Unavailable) : sof.Verb(player, command);
    }
}
