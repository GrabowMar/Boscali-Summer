using System;

namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal struct PostCandidate
    {
        public int Id, Tier;

        public float Distance;

        public bool Claimed;
    }

    internal static class StrikePostRules
    {
        public static int Pick(PostCandidate[] candidates, int count, float maxMetres, Predicate<int> skip)
        {
            if (candidates == null) return -1;
            if (count > candidates.Length) count = candidates.Length;
            bool limited = maxMetres > 0f;
            int best = -1;
            float bestDistance = 0f;
            for (int i = 0; i < count; i++)
            {
                PostCandidate c = candidates[i];
                if (c.Claimed || (skip != null && skip(c.Id))) continue;
                float distance = float.IsNaN(c.Distance) ? float.PositiveInfinity : c.Distance;
                if (limited && distance > maxMetres) continue;
                if (best >= 0)
                {
                    PostCandidate b = candidates[best];
                    bool better = distance < bestDistance ||
                        distance == bestDistance && (c.Tier < b.Tier || c.Tier == b.Tier && c.Id < b.Id);
                    if (!better) continue;
                }
                best = i;
                bestDistance = distance;
            }
            return best;
        }
    }
}
