using System;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class ContractShares
    {
        internal static bool MayCancel(OperationState state, ulong requester, ulong acceptor, bool acceptorPresent) =>
            state != OperationState.Active || acceptor == 0 || acceptor == requester || !acceptorPresent;

        internal static float Share(bool completer, int players, float teamShare)
        {
            if (completer || players <= 1) return 1f;
            return teamShare > 0f ? Math.Min(1f, teamShare) : 0f;
        }

        internal static int Scaled(int amount, float share) =>
            (int)Math.Round(amount * share, MidpointRounding.AwayFromZero);
    }
}
