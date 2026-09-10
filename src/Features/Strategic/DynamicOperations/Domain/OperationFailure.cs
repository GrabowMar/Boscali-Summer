namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class OperationFailure
    {
        internal const float AbortMoralePenalty = -1f;

        internal static bool DeliberateAbort(OperationState state) => state == OperationState.Active;

        internal static bool DeliberateAbort(Operation operation) =>
            operation != null && DeliberateAbort(operation.State);

        internal static string DismissalMessage(bool penalised) => penalised
            ? "Contract aborted. Faction morale -1. No money or XP."
            : "Contract dismissed. No reward, no penalty.";
    }
}
