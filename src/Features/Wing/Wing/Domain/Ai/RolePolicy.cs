using System;

namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal enum Role : byte { Slot, HighCover, Trail }
    internal enum RoleReason : byte { None, AnchorSlow, AnchorFast, AnchorRecovered }

    internal struct RoleInput
    {
        public float AnchorSpeed, MinSpeed, TopSpeed;
    }

    internal sealed class RolePolicy
    {
        internal const float RecoverFactor = 1.3f;
        internal const float ConfirmSeconds = 0.8f;

        public Role Current { get; private set; } = Role.Slot;
        private Role candidate;
        private float seconds;

        public void Reset()
        {
            Current = candidate = Role.Slot;
            seconds = 0f;
        }

        public bool Tick(in RoleInput input, float dt, out RoleReason reason)
        {
            Role next = FeasibleRole(input);
            reason = RoleReason.None;
            if (next == Current || next != candidate) seconds = 0f;
            candidate = next;
            if (next == Current) return false;
            seconds += Math.Max(0f, dt);
            if (seconds + 1e-6f < ConfirmSeconds) return false;

            Current = next;
            seconds = 0f;
            reason = next == Role.HighCover ? RoleReason.AnchorSlow
                : next == Role.Trail ? RoleReason.AnchorFast : RoleReason.AnchorRecovered;
            return true;
        }

        private Role FeasibleRole(in RoleInput input)
        {
            float lower = input.MinSpeed * (Current == Role.HighCover ? RecoverFactor : 1.15f);
            float upper = input.TopSpeed * (Current == Role.Trail ? 0.85f : 1f);
            if (input.MinSpeed > 0f && input.AnchorSpeed < lower) return Role.HighCover;
            if (input.TopSpeed > 0f && input.AnchorSpeed > upper) return Role.Trail;
            return Role.Slot;
        }
    }
}
