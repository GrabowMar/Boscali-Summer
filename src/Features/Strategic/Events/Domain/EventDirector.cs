using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Events.Domain
{
    internal readonly struct TheaterBalance
    {
        public static readonly TheaterBalance Unknown = new TheaterBalance(0, 0, 0, 0, 0, 0);

        public int FactionCount { get; }
        public int LeaderBases { get; }
        public int LoserBases { get; }
        public int LeaderHash { get; }
        public int LoserHash { get; }
        public int NeutralBases { get; }

        public TheaterBalance(int factionCount, int leaderBases, int loserBases,
            int leaderHash, int loserHash, int neutralBases)
        {
            FactionCount = factionCount;
            LeaderBases = leaderBases;
            LoserBases = loserBases;
            LeaderHash = leaderHash;
            LoserHash = loserHash;
            NeutralBases = neutralBases;
        }

        public bool Known => FactionCount > 0;

        public int Deficit => LeaderBases > LoserBases ? LeaderBases - LoserBases : 0;

        public bool Contested => FactionCount >= 2 && Deficit > 0;

        public int HashFor(EventTarget target)
        {
            switch (target)
            {
                case EventTarget.Losing: return LoserHash;
                case EventTarget.Leading: return LeaderHash;
                default: return 0;
            }
        }
    }

    internal readonly struct DirectorState
    {
        public float MissionTime { get; }
        public int SupersFired { get; }
        public float LastSuperAtMissionTime { get; }
        public TheaterBalance Balance { get; }

        public bool OpeningRoll { get; }

        public DirectorState(float missionTime, int supersFired, float lastSuperAtMissionTime,
            TheaterBalance balance, bool openingRoll = false)
        {
            MissionTime = missionTime;
            SupersFired = supersFired;
            LastSuperAtMissionTime = lastSuperAtMissionTime;
            Balance = balance;
            OpeningRoll = openingRoll;
        }
    }

    internal static class EventDirector
    {
        public const int MaximumSupers = 3;

        public const float SuperMinimumMissionTime = 180f;

        public const float SuperCooldownSeconds = 300f;

        public const int AidDeficitThreshold = 2;

        public const float BaseSuperChance = 0.3f;

        public const float EscalatedSuperChance = 0.55f;

        public const float MinorChance = 0.45f;

        public static bool SuperEligible(in DirectorState state) =>
            state.SupersFired < MaximumSupers &&
            state.MissionTime >= SuperMinimumMissionTime &&
            state.MissionTime - state.LastSuperAtMissionTime >= SuperCooldownSeconds;

        public static bool Fits(EventDefinition definition, in TheaterBalance balance)
        {
            if (definition == null) return false;
            if (definition.Target == EventTarget.All) return true;
            return balance.Contested && balance.Deficit >= AidDeficitThreshold;
        }

        public static int Select(uint seed, EventDefinition[] catalog, IReadOnlyList<int> recent,
            ISet<int> usedSupers, bool allowSupers, in DirectorState state)
        {
            if (catalog == null || catalog.Length == 0) return 0;

            if (allowSupers && !state.OpeningRoll && SuperEligible(state))
            {
                float chance = state.Balance.Contested && state.Balance.Deficit >= AidDeficitThreshold
                    ? EscalatedSuperChance
                    : BaseSuperChance;
                float roll = Deterministic.UnitFloat(Deterministic.Hash(unchecked((int)seed), 0x4557, 0x5375));
                if (roll < chance)
                {
                    int superIndex = DrawWithinTier(
                        seed, catalog, EventTier.Super, recent, usedSupers, state.Balance,
                        allowRepeat: false);
                    if (superIndex >= 0) return superIndex;
                }
            }

            float tierRoll = Deterministic.UnitFloat(
                Deterministic.Hash(unchecked((int)seed), 0x7A31, 0x4556));
            EventTier tier = state.OpeningRoll || tierRoll >= MinorChance
                ? EventTier.Medium
                : EventTier.Minor;
            int index = DrawWithinTier(seed, catalog, tier, recent, null, state.Balance, allowRepeat: true);
            if (index < 0) index = DrawWithinTier(seed, catalog, EventTier.Medium, recent, null, state.Balance, allowRepeat: true);
            if (index < 0) index = DrawWithinTier(seed, catalog, EventTier.Minor, recent, null, state.Balance, allowRepeat: true);
            if (index < 0) index = EventSelector.SelectIndex(seed, catalog.Length, recent);
            return index;
        }

        private static int DrawWithinTier(uint seed, EventDefinition[] catalog, EventTier tier,
            IReadOnlyList<int> recent, ISet<int> excluded, in TheaterBalance balance,
            bool allowRepeat)
        {
            uint hash = Deterministic.Hash(
                unchecked((int)seed), (int)tier * 131 + 0x4556, 0x5375);

            int fresh = Count(catalog, tier, excluded, recent, balance);
            if (fresh > 0)
                return Ordinal(catalog, tier, excluded, recent, balance, (int)(hash % (uint)fresh));
            if (!allowRepeat) return -1;

            int any = Count(catalog, tier, excluded, null, balance);
            if (any == 0) return -1;
            return Ordinal(catalog, tier, excluded, null, balance, (int)(hash % (uint)any));
        }

        private static int Count(EventDefinition[] catalog, EventTier tier, ISet<int> excluded,
            IReadOnlyList<int> skip, in TheaterBalance balance)
        {
            int count = 0;
            for (int i = 0; i < catalog.Length; i++)
            {
                if (!Usable(catalog[i], tier, excluded, skip, i, balance)) continue;
                count++;
            }
            return count;
        }

        private static int Ordinal(EventDefinition[] catalog, EventTier tier, ISet<int> excluded,
            IReadOnlyList<int> skip, in TheaterBalance balance, int ordinal)
        {
            int seen = 0;
            for (int i = 0; i < catalog.Length; i++)
            {
                if (!Usable(catalog[i], tier, excluded, skip, i, balance)) continue;
                if (seen == ordinal) return i;
                seen++;
            }
            return -1;
        }

        private static bool Usable(EventDefinition definition, EventTier tier, ISet<int> excluded,
            IReadOnlyList<int> skip, int index, in TheaterBalance balance)
        {
            if (definition == null || definition.Tier != tier) return false;
            if (!Fits(definition, balance)) return false;
            if (excluded != null && excluded.Contains(index)) return false;
            if (skip == null) return true;
            for (int i = 0; i < skip.Count; i++)
                if (skip[i] == index) return false;
            return true;
        }
    }
}
