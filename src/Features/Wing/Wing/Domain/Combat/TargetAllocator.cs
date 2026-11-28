using System;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal static class TargetAllocator
    {
        public const int MaxTargets = 16;
        public static int PerTarget = 2;
        public static float KeepSeconds = 5f;
        private static readonly int[] count = new int[MaxTargets];

        public static void Assign(int members, int targets, bool[] canAttack, float[] distance, bool[] alive, int[] current, float[] lost, float dt, int[] result,
            float[] keepScale = null)
        {
            int n = Math.Min(targets, MaxTargets);
            for (int t = 0; t < n; t++) count[t] = 0;
            for (int m = 0; m < members; m++)
            {
                result[m] = -1;
                int c = current[m];
                lost[m] = c < 0 || c >= n || !alive[c] ? 0f : canAttack[m * targets + c] ? 0f : lost[m] + dt;
            }
            for (int t = 0; t < n; t++)
            {
                if (!alive[t]) continue;
                while (count[t] < PerTarget)
                {
                    int best = -1;
                    for (int m = 0; m < members; m++)
                    {
                        if (result[m] >= 0 || current[m] != t || lost[m] >= KeepSeconds * (keepScale != null ? keepScale[m] : 1f)) continue;
                        if (best < 0 || distance[m * targets + t] < distance[best * targets + t]) best = m;
                    }
                    if (best < 0) break;
                    result[best] = t;
                    count[t]++;
                }
            }
            for (int t = 0; t < n; t++)
            {
                if (!alive[t]) continue;
                while (count[t] < PerTarget)
                {
                    int best = Nearest(members, targets, t, canAttack, distance, result);
                    if (best < 0) break;
                    result[best] = t;
                    count[t]++;
                }
            }
            for (int m = 0; m < members; m++)
            {
                if (result[m] >= 0) continue;
                int best = -1;
                for (int t = 0; t < n; t++)
                {
                    if (!alive[t] || !canAttack[m * targets + t]) continue;
                    if (best < 0 || count[t] < count[best] ||
                        (count[t] == count[best] && distance[m * targets + t] < distance[m * targets + best])) best = t;
                }
                if (best < 0) continue;
                result[m] = best;
                count[best]++;
            }
            for (int m = 0; m < members; m++)
                if (result[m] != current[m]) lost[m] = 0f;
        }

        private static int Nearest(int members, int targets, int t, bool[] canAttack, float[] distance, int[] result)
        {
            int best = -1;
            for (int m = 0; m < members; m++)
            {
                if (result[m] >= 0 || !canAttack[m * targets + t]) continue;
                if (best < 0 || distance[m * targets + t] < distance[best * targets + t]) best = m;
            }
            return best;
        }
    }
}
