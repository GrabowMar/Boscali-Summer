using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;
namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal struct MindInput
    {
        public float Sigma, SlotError, Spacing;

        public Role Role;
        public bool LeaderFlying, LeaderLost;
    }

    internal sealed class PilotMind
    {
        public static float DecisionPeriod = 0.2f, MinDwell = 2f;
        public static float CaptureSigma = 0.99f, CaptureSeconds = 3f;
        public static float LostSlotSpacings = 2.5f, LostSlotSeconds = 2f;

        private Persistence captured, lostSlot;
        private float sinceDecision;

        public BehaviourId Current { get; private set; } = BehaviourId.Rejoin;
        public float Dwell { get; private set; }

        public bool Tick(in MindInput m, float dt, out BehaviourId from, out TransitionReason reason)
        {
            from = Current;
            reason = TransitionReason.None;
            Dwell += dt;
            sinceDecision += dt;
            bool isCaptured = captured.Update(m.Sigma >= CaptureSigma, CaptureSeconds, dt);
            bool isLost = lostSlot.Update(m.SlotError > LostSlotSpacings * m.Spacing, LostSlotSeconds, dt);

            if (Current == BehaviourId.Defend || Current == BehaviourId.React) return false;
            if (m.LeaderLost)
                return Current != BehaviourId.HoldOverhead && Switch(BehaviourId.HoldOverhead, TransitionReason.LeaderLost, out reason);
            if (sinceDecision < DecisionPeriod - 1e-6f) return false;
            sinceDecision = 0f;
            if (Dwell < MinDwell - 1e-6f) return false;

            switch (Current)
            {
                case BehaviourId.HoldOverhead:
                    if (!m.LeaderFlying) return false;
                    if (m.Role == Role.Trail) return Switch(BehaviourId.Trail, TransitionReason.LeaderFast, out reason);
                    return m.Role == Role.Slot && Switch(BehaviourId.Rejoin, TransitionReason.LeaderRecovered, out reason);
                case BehaviourId.Trail:
                    if (!m.LeaderFlying) return Switch(BehaviourId.HoldOverhead, TransitionReason.LeaderNotFlying, out reason);
                    if (m.Role == Role.HighCover) return Switch(BehaviourId.HoldOverhead, TransitionReason.LeaderSlow, out reason);
                    return m.Role == Role.Slot && Switch(BehaviourId.Rejoin, TransitionReason.LeaderRecovered, out reason);
                default:
                    if (!m.LeaderFlying) return Switch(BehaviourId.HoldOverhead, TransitionReason.LeaderNotFlying, out reason);
                    if (m.Role == Role.HighCover) return Switch(BehaviourId.HoldOverhead, TransitionReason.LeaderSlow, out reason);
                    if (m.Role == Role.Trail) return Switch(BehaviourId.Trail, TransitionReason.LeaderFast, out reason);
                    if (Current == BehaviourId.Rejoin && isCaptured)
                        return Switch(BehaviourId.StationKeep, TransitionReason.Captured, out reason);
                    if (Current == BehaviourId.StationKeep && isLost)
                        return Switch(BehaviourId.Rejoin, TransitionReason.LostSlot, out reason);
                    return false;
            }
        }

        public bool Force(BehaviourId to)
        {
            if (Current == to) return false;
            Current = to;
            Dwell = to == BehaviourId.Rejoin ? MinDwell : 0f;
            captured = default;
            lostSlot = default;
            return true;
        }

        private bool Switch(BehaviourId to, TransitionReason why, out TransitionReason reason)
        {
            reason = why;
            Current = to;
            Dwell = 0f;
            return true;
        }
    }
}
