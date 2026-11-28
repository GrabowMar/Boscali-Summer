using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class OperationWing
    {
        internal const string NoTask = "No wing task fits this sortie: fly it yourself.";

        private const string JamWhy = "A wing cannot hold a jammer on an emitter for you: fly this one yourself.";
        private const string InsertionWhy = "Needs your Ibis and its troops: the wing cannot fast-rope for you.";
        private const string RescueWhy = "The rescue and the landing are yours: the card counts only your aircraft.";

        public static WingSortieIntent IntentFor(OperationKind kind, out string why)
        {
            why = "";
            switch (kind)
            {
                case OperationKind.Interdict:
                case OperationKind.Intercept:
                case OperationKind.SupplyInterdict:
                case OperationKind.ElectronicWarfare:
                case OperationKind.StrikePost:
                    return WingSortieIntent.Destroy;
                case OperationKind.Capture:
                case OperationKind.Defend:
                case OperationKind.Patrol:
                case OperationKind.SupplyEscort:
                case OperationKind.RepairCover:
                    return WingSortieIntent.Cover;
                case OperationKind.Recon:
                case OperationKind.DamageAssessment:
                case OperationKind.SortieReport:
                case OperationKind.BattlefieldSurvey:
                    return WingSortieIntent.Observe;
                case OperationKind.Jam: why = JamWhy; return WingSortieIntent.None;
                case OperationKind.Rappel:
                case OperationKind.Rooftop: why = InsertionWhy; return WingSortieIntent.None;
                case OperationKind.Rescue: why = RescueWhy; return WingSortieIntent.None;
                default: why = NoTask; return WingSortieIntent.None;
            }
        }
    }
}
