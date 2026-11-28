using NuclearOption.Networking;
using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal CyberResult RunCyberVerb(Player player, CyberVerb verb, int target) =>
            cyber == null ? new CyberResult(CyberOutcome.Unavailable) : cyber.Verb(player, verb, target);
    }
}
