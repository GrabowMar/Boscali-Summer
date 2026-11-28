using BoscaliSummer.Modules.Support.Domain.Sof;
using BoscaliSummer.Modules.Support.Domain.Space;
using NuclearOption.Networking;

namespace BoscaliSummer.Modules.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal SofResult RunSofVerb(Player player, in SpaceCommand command) =>
            sof == null ? new SofResult(SofOutcome.Unavailable) : sof.Verb(player, command);
    }
}
