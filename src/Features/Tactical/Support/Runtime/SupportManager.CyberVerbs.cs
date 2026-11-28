using BoscaliSummer.Modules.Support.Domain.Cyber;
using NuclearOption.Networking;

namespace BoscaliSummer.Modules.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal CyberResult RunCyberVerb(Player player, CyberVerb verb, int target) =>
            cyber == null ? new CyberResult(CyberOutcome.Unavailable) : cyber.Verb(player, verb, target);
    }
}
