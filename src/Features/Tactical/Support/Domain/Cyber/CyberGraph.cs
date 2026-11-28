using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain.Cyber
{
    internal readonly struct EwSource
    {
        public readonly int Index;
        public readonly float X, Z, Reach;
        public EwSource(int index, float x, float z, float reach) { Index = index; X = x; Z = z; Reach = reach; }
    }

    internal static class CyberGraph
    {
        public const float ChainReach = 12000f;
        public const int MaxNodes = 16;

        public static bool InReach(float ax, float az, float bx, float bz, float reach)
        {
            if (!float.IsFinite(reach) || reach <= 0f) return false;
            double dx = (double)ax - bx, dz = (double)az - bz;
            if (double.IsNaN(dx) || double.IsNaN(dz)) return false;
            return dx * dx + dz * dz <= (double)reach * reach;
        }

        public static bool Reachable(in CyberNode node, IReadOnlyList<EwSource> trucks, IReadOnlyList<CyberNode> held, out int viaTruck, out int viaNode)
        {
            viaTruck = -1; viaNode = 0;
            double bestTruck = double.MaxValue, bestNode = double.MaxValue;
            for (int i = 0; trucks != null && i < trucks.Count; i++)
            {
                EwSource t = trucks[i];
                if (!InReach(t.X, t.Z, node.X, node.Z, t.Reach)) continue;
                double d = Dist2(t.X, t.Z, node.X, node.Z);
                if (d < bestTruck) { bestTruck = d; viaTruck = t.Index; }
            }
            for (int i = 0; held != null && i < held.Count; i++)
            {
                CyberNode h = held[i];
                if (h.Id == node.Id || !InReach(h.X, h.Z, node.X, node.Z, ChainReach)) continue;
                double d = Dist2(h.X, h.Z, node.X, node.Z);
                if (d < bestNode) { bestNode = d; viaNode = h.Id; }
            }
            return viaTruck >= 0 || viaNode != 0;
        }

        public static void Hops(IReadOnlyList<CyberNode> nodes, IReadOnlyList<EwSource> trucks, IReadOnlyList<CyberNode> held, bool[] busy, int maxHops, int[] into)
        {
            int n = nodes.Count;
            for (int i = 0; i < n; i++) into[i] = !busy[i] && Reachable(nodes[i], trucks, held, out _, out _) ? 1 : 0;
            for (int d = 1; d < maxHops; d++)
                for (int i = 0; i < n; i++)
                {
                    if (into[i] != d) continue;
                    for (int j = 0; j < n; j++)
                        if (into[j] == 0 && !busy[j] && InReach(nodes[i].X, nodes[i].Z, nodes[j].X, nodes[j].Z, ChainReach)) into[j] = d + 1;
                }
        }

        public static int Select(IReadOnlyList<CyberNode> candidates, HashSet<int> keep, int cap, List<CyberNode> into)
        {
            into.Clear();
            if (candidates == null || cap <= 0) return 0;
            var all = new List<CyberNode>(candidates);
            all.Sort((a, b) =>
            {
                bool ka = keep != null && keep.Contains(a.Id), kb = keep != null && keep.Contains(b.Id);
                if (ka != kb) return ka ? -1 : 1;
                int c = a.FrontDistance.CompareTo(b.FrontDistance);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < all.Count; i++)
            {
                bool kept = keep != null && keep.Contains(all[i].Id);
                if (!kept && into.Count >= cap) continue;
                into.Add(all[i]);
            }
            return into.Count;
        }

        private static double Dist2(float ax, float az, float bx, float bz)
        {
            double dx = (double)ax - bx, dz = (double)az - bz;
            return dx * dx + dz * dz;
        }
    }
}
