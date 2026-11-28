using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal static class BoardRules
    {
        public const float OutOfSlotM = 60f;

        public static WingState State(bool defending, bool recovering, bool refit, bool engaged, bool dry, bool grounded, bool settled, bool behind, float slotErrorM)
        {
            if (defending) return WingState.Defend;
            if (engaged) return WingState.Engage;
            if (recovering) return refit ? WingState.Refit : WingState.Rtb;
            if (dry) return WingState.Winch;
            if (grounded) return WingState.Ground;
            if (settled) return WingState.Land;
            return behind || slotErrorM > OutOfSlotM ? WingState.Join : WingState.Form;
        }

        public static string AckText(bool accepted, string what, string reason)
        {
            if (accepted) return (string.IsNullOrWhiteSpace(what) ? "ORDER" : what.Trim().ToUpperInvariant()) + " - WILCO";
            return (string.IsNullOrWhiteSpace(reason) ? "REFUSED" : reason.Trim().ToUpperInvariant()) + " - UNABLE";
        }
    }
}
