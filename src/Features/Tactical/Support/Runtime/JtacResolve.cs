using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal readonly struct MarkCandidate
    {
        public readonly float X;
        public readonly float Z;

        public MarkCandidate(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    internal static class JtacResolve
    {
        public const float MarkRadius = 500f;

        public const int MaxCandidates = 64;

        public static int SelectNearest(IReadOnlyList<MarkCandidate> candidates, float x, float z, float radius)
        {
            if (candidates == null || radius <= 0f) return -1;
            float best = radius * radius;
            int found = -1;
            int count = candidates.Count < MaxCandidates ? candidates.Count : MaxCandidates;
            for (int i = 0; i < count; i++)
            {
                float dx = candidates[i].X - x;
                float dz = candidates[i].Z - z;
                float squared = dx * dx + dz * dz;
                if (squared <= best)
                {
                    best = squared;
                    found = i;
                }
            }
            return found;
        }
    }
}
