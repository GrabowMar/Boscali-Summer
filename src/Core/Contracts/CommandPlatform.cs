using System;
using NuclearOption.Networking;

namespace BoscaliSummer.Core.Contracts
{
    internal static class CommandPlatform
    {
        internal const float RangeFactor = 1.5f, CostFactor = .85f, CooldownFactor = .8f;

        internal static Func<Aircraft, bool> Provider;

        internal static bool Is(Aircraft aircraft) => aircraft != null && Provider != null && Provider(aircraft);

        internal static bool Is(Player player) => player != null && Is(player.Aircraft);
    }
}
