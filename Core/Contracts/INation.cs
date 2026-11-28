namespace BoscaliSummer.Core.Contracts
{
    internal interface INationView
    {
        bool Active { get; }

        NationView Local { get; }

        NationOutcome Request(NationVerb verb, int a = 0, int b = 0);

        NationOutcome LastOutcome { get; }
        float LastOutcomeAt { get; }
    }

    internal interface INationModifiers
    {
        bool CanSupply(FactionHQ hq, Faction.ConvoyGroup group);
    }

    internal static class NationScale
    {
        public static bool CanConvoy(FactionHQ hq, Faction.ConvoyGroup group) =>
            !Services.ModuleServices.TryGet(out INationModifiers nation) || nation.CanSupply(hq, group);
    }

    internal struct WarPolicy
    {
        public TheaterWarPosture Floor, Ceiling;

        public float Defence;

        public int Jets;

        public float Skill;

        public static WarPolicy Vanilla => new WarPolicy { Floor = TheaterWarPosture.Cautious, Ceiling = TheaterWarPosture.Bold, Defence = 1f, Skill = 1f };
    }

    internal interface ITheaterWarPolicy
    {
        void Apply(FactionHQ hq, in WarPolicy policy);

        bool LaunchOffensive(FactionHQ hq, float x, float z, string by);

        bool TryMainEffort(FactionHQ hq, out string name);
    }
}
