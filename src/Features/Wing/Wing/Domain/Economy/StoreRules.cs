namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal enum StoreVerdict : byte
    {
        Ok, Missing, NotOnStation, Disabled, EventOnly, Restricted, Blocked, NuclearNotYet, NuclearRank,
    }

    internal struct MountFacts
    {
        public bool Known, OnStation;
        public bool Disabled, EventContent, Restricted, Blocked, Nuclear, Strategic;
    }

    internal struct MissionFacts
    {
        public bool EventContent, TacticalOpen, StrategicOpen;
        public float TacticalMinRank, StrategicMinRank;
        public int Rank;
    }

    internal static class StoreRules
    {
        public static StoreVerdict Check(in MountFacts m, in MissionFacts mission)
        {
            if (!m.Known) return StoreVerdict.Missing;
            if (!m.OnStation) return StoreVerdict.NotOnStation;
            if (m.Disabled) return StoreVerdict.Disabled;
            if (m.EventContent && !mission.EventContent) return StoreVerdict.EventOnly;
            if (m.Restricted) return StoreVerdict.Restricted;
            if (m.Blocked) return StoreVerdict.Blocked;
            if (m.Nuclear)
            {
                if (!mission.TacticalOpen) return StoreVerdict.NuclearNotYet;
                if (mission.Rank < mission.TacticalMinRank) return StoreVerdict.NuclearRank;
                if (m.Strategic)
                {
                    if (!mission.StrategicOpen) return StoreVerdict.NuclearNotYet;
                    if (mission.Rank < mission.StrategicMinRank) return StoreVerdict.NuclearRank;
                }
            }
            return StoreVerdict.Ok;
        }

        public static bool Pickable(StoreVerdict v) =>
            v == StoreVerdict.Ok || v == StoreVerdict.NuclearNotYet || v == StoreVerdict.NuclearRank;

        public static bool Flies(StoreVerdict v) => v == StoreVerdict.Ok;
    }
}
