using System;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal enum OperationTempoStage : byte { Conventional, Tactical, Strategic }

    internal static class OperationTempo
    {
        internal const float ConventionalInterval = 30f;
        internal const float TacticalInterval = 24f;
        internal const float StrategicInterval = 18f;
        internal const float MinimumInterval = 12f;
        internal const float MaximumInterval = 30f;
        internal const float ConventionalReward = 1f;
        internal const float TacticalReward = 1.15f;
        internal const float StrategicReward = 1.35f;
        internal const float MinimumReward = 0.5f;
        internal const float MaximumReward = 2f;

        internal static OperationTempoStage Stage(float current, float tactical, float strategic)
        {
            if (!float.IsFinite(current) || !float.IsFinite(tactical) || !float.IsFinite(strategic)) return OperationTempoStage.Conventional;
            return (OperationTempoStage)BoscaliSummer.Core.Math.EscalationStage.Of(current, tactical, strategic);
        }

        internal static float Interval(float current, float tactical, float strategic) =>
            IntervalFor(Stage(current, tactical, strategic));

        internal static float RewardScale(float current, float tactical, float strategic) =>
            RewardFor(Stage(current, tactical, strategic));

        internal static float IntervalFor(OperationTempoStage stage)
        {
            float interval = stage switch
            {
                OperationTempoStage.Strategic => StrategicInterval,
                OperationTempoStage.Tactical => TacticalInterval,
                _ => ConventionalInterval
            };
            return Math.Clamp(interval, MinimumInterval, MaximumInterval);
        }

        internal static float RewardFor(OperationTempoStage stage)
        {
            float scale = stage switch
            {
                OperationTempoStage.Strategic => StrategicReward,
                OperationTempoStage.Tactical => TacticalReward,
                _ => ConventionalReward
            };
            return Math.Clamp(scale, MinimumReward, MaximumReward);
        }

        internal static bool Finite(float current, float tactical, float strategic) =>
            float.IsFinite(current) && float.IsFinite(tactical) && float.IsFinite(strategic);

        internal static float Scale(float value) => Math.Clamp(float.IsFinite(value) ? value : 1f, MinimumReward, MaximumReward);
    }
}
