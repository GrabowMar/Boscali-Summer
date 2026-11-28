namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal static class MemberLoss
    {
        public static TransitionReason Of(bool released, bool home, bool disabled, bool dead, bool ejected) =>
            released || home ? TransitionReason.Released
            : ejected ? TransitionReason.Ejected
            : dead || disabled ? TransitionReason.Killed
            : TransitionReason.Gone;

        public static bool IsLoss(TransitionReason r) =>
            r == TransitionReason.Killed || r == TransitionReason.Ejected || r == TransitionReason.Gone;
    }
}
