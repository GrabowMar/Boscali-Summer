using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal enum NativeExit : byte { None, Landing, Transport }

    internal struct CombatSituation
    {
        public float AnchorDistance;

        public float Ammo;
        public bool Bingo, AnchorPresent;
        public NativeExit Exit;

        public float NoTargetSeconds;

        public float LeashMetres;
    }

    internal static class CombatSupervisor
    {
        public static float LeashMetres = 20000f, NoTargetSeconds = 15f;

        public static bool TakeBack(in CombatSituation s, out TransitionReason reason)
        {
            reason = s.Bingo ? TransitionReason.Fuel
                : s.Exit != NativeExit.None || s.NoTargetSeconds > NoTargetSeconds ? TransitionReason.NoTarget
                : s.Ammo <= 0f ? TransitionReason.Winchester
                : s.AnchorPresent && s.AnchorDistance > (s.LeashMetres > 0f ? s.LeashMetres : LeashMetres) ? TransitionReason.Leash
                : TransitionReason.None;
            return reason != TransitionReason.None;
        }
    }
}
