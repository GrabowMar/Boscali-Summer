using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IActiveEventsView
    {
        event Action<int, float> MoraleAwarded;

        event Action<ActiveEventView> EventStarted;

        bool Available { get; }

        ActiveEventView Current { get; }

        float SupportCostMultiplierFor(ulong playerId);

        float SupportCooldownMultiplierFor(ulong playerId);

        bool AffectsFaction(string factionName);

        string PriceSummaryForFaction(string factionName);
    }

    internal sealed class ActiveEventStep
    {
        public string Label { get; }

        public int AtSeconds { get; }

        public ActiveEventStep(string label, int atSeconds)
        {
            Label = label ?? "";
            AtSeconds = atSeconds;
        }
    }

    internal sealed class ActiveEventView
    {
        private static readonly IReadOnlyList<ActiveEventStep> NoSteps = new ActiveEventStep[0];

        public string Id { get; }
        public string Title { get; }
        public string FlavorText { get; }
        public string Category { get; }
        public string IconKey { get; }

        public string Tier { get; }

        public string Target { get; }

        public bool TargetResolved { get; }

        public bool IsSuper { get; }

        public string EffectSummary { get; }

        public string TempoSummary { get; }

        public IReadOnlyList<ActiveEventStep> Steps { get; }

        public float StartedAtMissionTime { get; }
        public float EndsAtMissionTime { get; }

        public ActiveEventView(string id, string title, string flavorText, string category,
            string tier, string target, bool isSuper, string iconKey, string effectSummary,
            IReadOnlyList<ActiveEventStep> steps, float startedAtMissionTime, float endsAtMissionTime,
            bool targetResolved = true, string tempoSummary = "")
        {
            Id = id;
            Title = title;
            FlavorText = flavorText;
            Category = category;
            Tier = tier;
            Target = target;
            TargetResolved = targetResolved;
            IsSuper = isSuper;
            IconKey = iconKey;
            EffectSummary = effectSummary;
            TempoSummary = tempoSummary ?? "";
            Steps = steps ?? NoSteps;
            StartedAtMissionTime = startedAtMissionTime;
            EndsAtMissionTime = endsAtMissionTime;
        }
    }
}
