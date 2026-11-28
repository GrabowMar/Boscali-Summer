using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal readonly struct GroupRead
    {
        internal readonly bool Eligible;
        internal readonly float Cost, Cooldown;

        internal GroupRead(bool eligible, float cost, float cooldown)
        {
            Eligible = eligible; Cost = cost; Cooldown = cooldown;
        }
    }

    internal readonly struct WaveInputs
    {
        internal readonly bool SwitchedOff, SortiesAvailable, MissionAllows, OperationLive, DepotStanding, HasGroup;
        internal readonly float Cooldown, Pool, Cost, PoolFactor;

        internal WaveInputs(bool switchedOff, bool sortiesAvailable, bool missionAllows, bool operationLive, bool depotStanding,
            bool hasGroup, float cooldown, float pool, float cost, float poolFactor)
        {
            SwitchedOff = switchedOff; SortiesAvailable = sortiesAvailable; MissionAllows = missionAllows;
            OperationLive = operationLive; DepotStanding = depotStanding; HasGroup = hasGroup;
            Cooldown = cooldown; Pool = pool; Cost = cost; PoolFactor = poolFactor;
        }
    }

    internal static class WavePolicy
    {
        internal static WaveBlock Evaluate(in WaveInputs i)
        {
            if (i.SwitchedOff) return WaveBlock.SwitchedOff;
            if (!i.SortiesAvailable) return WaveBlock.NoSorties;
            if (!i.MissionAllows) return WaveBlock.MissionForbids;
            if (!i.OperationLive) return WaveBlock.NoOperation;
            if (!i.DepotStanding) return WaveBlock.NoDepot;
            if (!i.HasGroup) return WaveBlock.NoGroup;
            if (!Elapsed(i.Cooldown)) return WaveBlock.Cooling;
            return Affordable(i.Pool, i.Cost, i.PoolFactor) ? WaveBlock.None : WaveBlock.PoolShort;
        }

        internal static bool Choose(GroupRead[] groups, int count, int start, float pool, float poolFactor, out int index)
        {
            index = -1;
            if (groups == null) return false;
            if (count > groups.Length) count = groups.Length;
            if (count <= 0) return false;
            start = (start % count + count) % count;
            int firstEligible = -1;
            for (int step = 0; step < count; step++)
            {
                int at = (start + step) % count;
                GroupRead group = groups[at];
                if (!group.Eligible) continue;
                if (Elapsed(group.Cooldown) && Affordable(pool, group.Cost, poolFactor))
                {
                    index = at;
                    return true;
                }
                if (firstEligible < 0) firstEligible = at;
            }
            index = firstEligible;
            return firstEligible >= 0;
        }

        internal static bool AiTimerDue(bool switchedOn, bool operationLive, float now, float nextAt) =>
            switchedOn && operationLive && now >= nextAt;

        private static bool Elapsed(float cooldown) => cooldown <= 0f;

        private static bool Affordable(float pool, float cost, float factor) =>
            float.IsFinite(cost) && cost >= 0f && pool >= cost * (factor >= 1f ? factor : 1f);
    }
}
