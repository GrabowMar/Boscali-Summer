using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;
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
        public static float SlowFactor = 1.15f, RecoverFactor = 1.3f, SlowSeconds = 3f;
        public static float FastSeconds = 5f, BackFactor = 0.85f, MinDwell = 2f;

        private Persistence slow, recovered, fast, back;
        private float dwell = MinDwell;

        public Role Current { get; private set; } = Role.Slot;

        public bool Tick(in RoleInput m, float dt, out RoleReason reason)
        {
            reason = RoleReason.None;
            dwell += dt;
            bool isSlow = slow.Update(m.MinSpeed > 0f && m.AnchorSpeed < SlowFactor * m.MinSpeed, SlowSeconds, dt);
            bool isRecovered = recovered.Update(m.AnchorSpeed > RecoverFactor * m.MinSpeed, SlowSeconds, dt);
            bool isFast = fast.Update(m.TopSpeed > 0f && m.AnchorSpeed > m.TopSpeed, FastSeconds, dt);
            bool isBack = back.Update(m.AnchorSpeed < BackFactor * m.TopSpeed, FastSeconds, dt);
            if (dwell < MinDwell - 1e-6f) return false;
            switch (Current)
            {
                case Role.Slot:
                    if (isSlow) return Switch(Role.HighCover, RoleReason.AnchorSlow, out reason);
                    return isFast && Switch(Role.Trail, RoleReason.AnchorFast, out reason);
                case Role.HighCover:
                    return isRecovered && Switch(Role.Slot, RoleReason.AnchorRecovered, out reason);
                default:
                    return isBack && Switch(Role.Slot, RoleReason.AnchorRecovered, out reason);
            }
        }

        private bool Switch(Role to, RoleReason why, out RoleReason reason)
        {
            reason = why;
            Current = to;
            dwell = 0f;
            return true;
        }
    }
}
