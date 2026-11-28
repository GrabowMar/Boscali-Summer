using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcPilots
    {
        public static PilotStatus StatusOf(WingPilot p, WingService wing, out int number)
        {
            WingMember m = MemberOf(p, wing);
            number = m != null ? m.Number : 0;
            if (p == null) return PilotStatus.Free;
            bool down = p.RecoveryStatus == PilotRecoveryStatus.Downed || p.RecoveryStatus == PilotRecoveryStatus.Missing;
            bool local = down && WingSearchAndRescue.LocalRecoveryRemaining(p) >= 0f;
            int rescuer = p.RecoveryStatus == PilotRecoveryStatus.Downed && wing != null ? wing.RescuerNumber(p) : 0;
            PilotStatus s = PilotStatuses.Of(p.Lost, p.RecoveryStatus, WingPilotRoster.IsFlying(p), WingPilotRoster.IsReserved(p), local, rescuer > 0);
            if (s == PilotStatus.Rescue) number = rescuer;
            return s;
        }

        public static WingMember MemberOf(WingPilot p, WingService wing)
        {
            if (wing == null || p == null) return null;
            foreach (WingMember m in wing.Members)
                if (!m.Released && m.Aircraft != null && ReferenceEquals(WingPilotRoster.Of(m.Aircraft), p)) return m;
            return null;
        }
    }
}
