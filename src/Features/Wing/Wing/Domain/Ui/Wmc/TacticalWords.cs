using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Networking;
namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class MemberLine
    {
        public static string Task(in SnapshotMember m, string targetCode)
        {
            var duty = (MemberDuty)m.Duty;
            if (duty == MemberDuty.Engaged && !string.IsNullOrEmpty(targetCode)) return "ATK " + targetCode;
            string state = WingRows.State(m);
            return duty == MemberDuty.Formation ? "FORM · " + state : state;
        }

        public static string FuelRail(byte flags)
        {
            var f = (SnapshotFlags)flags;
            return (f & SnapshotFlags.Bingo) != 0 ? "danger" : (f & SnapshotFlags.Joker) != 0 ? "armed" : "ready";
        }
    }
}
