using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;

namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal sealed class AttackClaims
    {
        public const int MaxSets = WingScope.MaxElements, MaxMembers = 32;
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
            foreach (uint id in ids)
                if (count[set] < MaxMembers) members[set, count[set]++] = id;
            made[set] = ++clock;
            return set;
        }

        public void Release(IReadOnlyList<uint> ids)
        {
            if (ids == null) return;
            foreach (uint id in ids) Release(id);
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
}
