namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class OperationChains
    {
        internal const int MaximumDepth = 2;

        internal static OperationKind? FollowOn(OperationKind completed) => completed switch
        {
            OperationKind.Capture => OperationKind.Defend,
            OperationKind.Recon or OperationKind.SortieReport => OperationKind.Interdict,
            OperationKind.DamageAssessment => OperationKind.Interdict,
            OperationKind.SupplyEscort => OperationKind.SupplyInterdict,
            OperationKind.Jam or OperationKind.ElectronicWarfare => OperationKind.Intercept,
            _ => null
        };

        internal static bool CanSeed(OperationKind completed, int chainDepth) =>
            chainDepth < MaximumDepth && FollowOn(completed) != null;
    }
}
