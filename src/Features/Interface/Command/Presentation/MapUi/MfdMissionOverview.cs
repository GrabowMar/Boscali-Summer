using System;
using System.Globalization;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdMissionOverview
    {
        public static int Stage(float current, float tactical, float strategic) =>
            BoscaliSummer.Core.Math.EscalationStage.Of(current, tactical, strategic);

        public static string StageName(int stage) =>
            stage <= 0 ? "CONVENTIONAL" : stage == 1 ? "TACTICAL NUCLEAR" : "STRATEGIC NUCLEAR";

        public static string Threshold(int stage, float tactical, float strategic)
        {
            if (stage <= 0) return "BASELINE — ALWAYS ACTIVE";
            float value = stage == 1 ? tactical : strategic;
            return value > 0f ? "THRESHOLD " + Whole(value) : "NO THRESHOLD SET";
        }

        public static string StageState(int stage, int currentStage, bool thresholdSet) =>
            stage == currentStage ? "CURRENT"
            : stage < currentStage ? "CLEARED"
            : thresholdSet ? "PENDING" : "NOT SET";

        public static string Caption(float current, float tactical, float strategic)
        {
            current = Math.Max(0f, current);
            if (tactical <= 0f && strategic <= 0f) return "NO ESCALATION GATES";
            if (tactical > 0f && current < tactical)
                return "CUR " + Whole(current) + " · TAC IN " + Whole(tactical - current);
            if (strategic <= 0f) return "CUR " + Whole(current) + " · TAC ACTIVE";
            if (current < strategic)
                return "CUR " + Whole(current) + " · TAC ACTIVE · STR IN " + Whole(strategic - current);
            return "CUR " + Whole(current) + " · STR ACTIVE";
        }

        public static float NextGateProgress(float current, float tactical, float strategic)
        {
            if (!float.IsFinite(current) ||
                !float.IsFinite(tactical) ||
                !float.IsFinite(strategic)) return 0f;
            current = Math.Max(0f, current);
            if (tactical <= 0f && strategic <= 0f) return 0f;
            if (tactical > 0f && current < tactical) return Unit(current / tactical);
            if (strategic > tactical && current < strategic)
                return Unit((current - Math.Max(0f, tactical)) / (strategic - Math.Max(0f, tactical)));
            return 1f;
        }

        private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

        internal static string Whole(float value) =>
            Math.Round(value, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture);
    }
}
