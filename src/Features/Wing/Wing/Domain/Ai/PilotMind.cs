using System;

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
        internal const float CaptureSeconds = 0.6f;
        internal const float LostSlotSeconds = 0.35f;
        internal const float RecoverLeaderSeconds = 0.4f;

        public BehaviourId Current { get; private set; } = BehaviourId.Rejoin;
        private BehaviourId candidate = BehaviourId.Rejoin;
        private float confirmedFor;

        public bool Tick(in MindInput input, float dt, out BehaviourId from, out TransitionReason reason)
        {
            from = Current;
            reason = TransitionReason.None;
            if (Current == BehaviourId.Defend || Current == BehaviourId.React) return false;

            BehaviourId next = Choose(input, out TransitionReason cause, out float delay);
            if (candidate != next || next == Current) confirmedFor = 0f;
            candidate = next;
            if (next == Current) return false;

            confirmedFor += Math.Max(0f, dt);
            if (confirmedFor + 1e-6f < delay) return false;
            reason = cause;
            return Force(next);
        }

        private BehaviourId Choose(in MindInput input, out TransitionReason cause, out float delay)
        {
            delay = 0f;
            if (input.LeaderLost || !input.LeaderFlying || input.Role == Role.HighCover)
            {
                cause = input.LeaderLost ? TransitionReason.LeaderLost
                    : input.LeaderFlying ? TransitionReason.LeaderSlow : TransitionReason.LeaderNotFlying;
                return BehaviourId.HoldOverhead;
            }

            // Require a continuous airborne signal before leaving the hold. A single
            // airborne sample while the player is taxiing must not restart a rejoin.
            if (Current == BehaviourId.HoldOverhead) delay = RecoverLeaderSeconds;
            if (input.Role == Role.Trail)
            {
                cause = TransitionReason.LeaderFast;
                return BehaviourId.Trail;
            }
            if (Current == BehaviourId.HoldOverhead || Current == BehaviourId.Trail)
            {
                cause = TransitionReason.LeaderRecovered;
                return BehaviourId.Rejoin;
            }

            float spacing = Math.Max(1f, input.Spacing);
            if (Current == BehaviourId.StationKeep && input.SlotError > 2.5f * spacing)
            {
                cause = TransitionReason.LostSlot;
                delay = input.SlotError >= 5f * spacing ? 0f : LostSlotSeconds;
                return BehaviourId.Rejoin;
            }
            if (Current == BehaviourId.Rejoin && input.Sigma >= 0.95f && input.SlotError <= 0.45f * spacing)
            {
                cause = TransitionReason.Captured;
                delay = CaptureSeconds;
                return BehaviourId.StationKeep;
            }
            cause = TransitionReason.None;
            return Current;
        }

        public bool Force(BehaviourId next)
        {
            bool changed = Current != next;
            Current = candidate = next;
            confirmedFor = 0f;
            return changed;
        }
    }
}
