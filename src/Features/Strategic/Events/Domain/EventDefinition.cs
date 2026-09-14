namespace BoscaliSummer.Features.Events.Domain
{
    internal enum EventCategory : byte
    {
        Economic = 0,
        Political = 1,
        Hazard = 2,
    }

    internal enum EventTier : byte
    {
        Minor = 0,
        Medium = 1,
        Super = 2,
    }

    internal enum EventTarget : byte
    {
        All = 0,

        Losing = 1,

        Leading = 2,
    }

    internal enum EventEffect : byte
    {
        None = 0,

        Funds = 1,

        Allocation = 2,

        Convoy = 3,

        Morale = 4,
    }

    internal sealed class EventStep
    {
        public int AtSeconds { get; }
        public EventEffect Effect { get; }
        public float Amount { get; }
        public string Label { get; }

        public EventStep(int atSeconds, EventEffect effect, float amount, string label)
        {
            AtSeconds = atSeconds < 0 ? 0 : atSeconds;
            Effect = effect;
            Amount = amount;
            Label = label ?? "";
        }
    }

    internal sealed class EventDefinition
    {
        private static readonly EventStep[] NoScript = System.Array.Empty<EventStep>();

        public string Id { get; }
        public string Title { get; }
        public string FlavorText { get; }
        public EventCategory Category { get; }
        public EventTier Tier { get; }
        public EventTarget Target { get; }
        public string IconKey { get; }

        public float SupportCostMultiplier { get; }

        public float SupportCooldownMultiplier { get; }

        public int DurationMinSeconds { get; }
        public int DurationMaxSeconds { get; }

        public EventStep[] Script { get; }

        public EventDefinition(string id, string title, string flavorText, EventCategory category,
            EventTier tier, EventTarget target, string iconKey, float supportCostMultiplier,
            int durationMinSeconds, int durationMaxSeconds, EventStep[] script = null,
            float supportCooldownMultiplier = 1f)
        {
            Id = id;
            Title = title;
            FlavorText = flavorText;
            Category = category;
            Tier = tier;
            Target = target;
            IconKey = iconKey;
            SupportCostMultiplier = supportCostMultiplier;
            SupportCooldownMultiplier = supportCooldownMultiplier;
            DurationMinSeconds = durationMinSeconds;
            DurationMaxSeconds = durationMaxSeconds;
            Script = script ?? NoScript;
        }

        public bool IsSuper => Tier == EventTier.Super;
    }
}
