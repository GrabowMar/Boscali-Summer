using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ai.Tactical;

/// <summary>
/// Shares out targets among attacking aircraft: keeps the current target, then the nearest able attacker, a limited number
/// per target first, and doubles up with whoever is left.
/// </summary>
internal static class TargetAllocator
{
    public const int MaxTargets = 16;
    public static int PerTarget = 2;
    public static float KeepSeconds = 5f;
    private static readonly int[] count = new int[MaxTargets];

    public static void Assign(int members, int targets, bool[] canAttack, float[] distance, bool[] alive, int[] current, float[] lost, float dt, int[] result,
        float[] keepScale = null)
    {
        int n = System.Math.Min(targets, MaxTargets);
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

internal static class TargetSpread
{
    public static float SaturationPenalty = 1.5f, PlayerTargetWeight = 2f, MinRange = 500f;

    public static int Capacity(float attacksNeeded) => System.Math.Max(1, System.Math.Min(4, (int)System.Math.Ceiling(attacksNeeded)));

    public static float Score(float opportunity, float threat, float range, float maxRange, int committed, bool playerTarget, int capacity)
    {
        float score = opportunity * (1f + threat) / System.Math.Max(range, MinRange);
        if (range > maxRange * 1.2f) score *= 0.5f;
        float load = committed + (playerTarget ? PlayerTargetWeight : 0f);
        return score / (1f + System.Math.Max(load - capacity + 1f, 0f) * SaturationPenalty);
    }
}

/// <summary>
/// Remembers which wingmen belong to which player attack order, so several orders run side by side; a new claim takes them
/// out of the old one and the oldest order gives way.
/// </summary>
internal sealed class AttackClaims
{
    public const int MaxSets = 4, MaxMembers = 32;
    private readonly uint[,] members = new uint[MaxSets, MaxMembers];
    private readonly int[] count = new int[MaxSets];
    private readonly long[] made = new long[MaxSets];
    private long clock;

    public bool Active(int set) => set >= 0 && set < MaxSets && count[set] > 0;

    public int SetOf(uint id)
    {
        for (int s = 0; s < MaxSets; s++)
            for (int i = 0; i < count[s]; i++)
                if (members[s, i] == id) return s;
        return -1;
    }

    public int Claim(IReadOnlyList<uint> ids)
    {
        if (ids == null || ids.Count == 0) return -1;
        Release(ids);
        int set = -1;
        for (int s = 0; s < MaxSets && set < 0; s++)
            if (count[s] == 0) set = s;
        if (set < 0)
        {
            set = 0;
            for (int s = 1; s < MaxSets; s++)
                if (made[s] < made[set]) set = s;
            count[set] = 0;
        }
        for (int i = 0; i < ids.Count; i++)
            if (count[set] < MaxMembers) members[set, count[set]++] = ids[i];
        made[set] = ++clock;
        return set;
    }

    public void Release(IReadOnlyList<uint> ids)
    {
        if (ids == null) return;
        for (int i = 0; i < ids.Count; i++) Release(ids[i]);
    }

    public void Release(uint id)
    {
        for (int s = 0; s < MaxSets; s++)
            for (int i = 0; i < count[s]; i++)
                if (members[s, i] == id)
                {
                    members[s, i] = members[s, --count[s]];
                    break;
                }
    }

    public void End(int set)
    {
        if (set >= 0 && set < MaxSets) count[set] = 0;
    }

    public void ClearAll() => Array.Clear(count, 0, count.Length);
}
