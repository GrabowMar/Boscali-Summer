using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class SortieFocusRules
    {
        internal const float DefaultRadius = 8000f, MinimumRadius = 3000f, MaximumRadius = 15000f, MaximumAnchorMetres = 60000f;

        internal static float ClampRadius(float radius) =>
            !(radius > 0f) ? DefaultRadius : Math.Clamp(radius, MinimumRadius, MaximumRadius);

        internal static bool Allows(FocusRole role, OperationKind kind)
        {
            switch (kind)
            {
                case OperationKind.Capture:
                case OperationKind.SupplyInterdict:
                case OperationKind.ElectronicWarfare:
                    return role == FocusRole.Assault;
                case OperationKind.Interdict:
                case OperationKind.Intercept:
                case OperationKind.StrikePost:
                    return role == FocusRole.Assault || role == FocusRole.Defend;
                case OperationKind.Jam:
                    return role == FocusRole.Assault || role == FocusRole.Recon;
                case OperationKind.Defend:
                case OperationKind.Patrol:
                case OperationKind.RepairCover:
                case OperationKind.SupplyEscort:
                case OperationKind.Rescue:
                    return role == FocusRole.Defend;
                case OperationKind.BattlefieldSurvey:
                    return role == FocusRole.Defend || role == FocusRole.Recon;
                case OperationKind.Recon:
                case OperationKind.DamageAssessment:
                case OperationKind.SortieReport:
                    return role == FocusRole.Recon;
                default:
                    return false;
            }
        }

        internal static string ThinBoardStatus(string place)
        {
            string name = string.IsNullOrWhiteSpace(place) ? "THE OPERATION" : place.Trim();
            if (name.Length > SortieLink.MaximumPlace) name = name.Substring(0, SortieLink.MaximumPlace);
            return "No known targets near " + name + " yet. General sorties shown; scout or wait for contact.";
        }
    }
}
