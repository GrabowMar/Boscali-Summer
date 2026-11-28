using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Networking;
namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class ElementGroups
    {
        public static int Order(SnapshotMember[] rows, int count, int[] into)
        {
            for (int i = 0; i < count; i++) into[i] = i;

            for (int i = 1; i < count; i++)
            {
                int k = into[i], j = i - 1;
                while (j >= 0 && Before(rows[k], rows[into[j]]))
                {
                    into[j + 1] = into[j];
                    j--;
                }
                into[j + 1] = k;
            }
            return count;
        }

        private static bool Before(in SnapshotMember a, in SnapshotMember b) =>
            a.Element != b.Element ? a.Element < b.Element : a.Slot < b.Slot;
    }
}
