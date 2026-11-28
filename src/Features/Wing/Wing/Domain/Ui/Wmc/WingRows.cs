using System.Globalization;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Networking;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class WingRows
    {
        public static string Number(int slot) => "#" + (slot + 2).ToString(CultureInfo.InvariantCulture);

        public static string State(in SnapshotMember m)
        {
            switch ((MemberDuty)m.Duty)
            {
                case MemberDuty.Engaged: return "FIGHT";
                case MemberDuty.Recovering: return "RTB";
                case MemberDuty.Defending: return "DEFEND";
                case MemberDuty.Grounded: return "GROUND";
                case MemberDuty.Settled: return "LANDED";
                default:
                    return WingHudText.Phase((BehaviourId)m.Behaviour, (m.Flags & (byte)SnapshotFlags.FallingBehind) != 0);
            }
        }

        public static float Fraction(byte b) => b / 255f;

        public static int IndexOf(SnapshotMember[] rows, int count, uint id)
        {
            if (id == 0u) return -1;
            for (int i = 0; i < count; i++)
                if (rows[i].Id == id) return i;
            return -1;
        }
    }
}
