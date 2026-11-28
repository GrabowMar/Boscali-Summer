using System;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal enum MissionPhase { Offered, Active, Done, Closed }

    internal static class MfdMissionBoard
    {
        public static string Distance(float meters)
        {
            if (!float.IsFinite(meters) || meters < 0f) return "—";
            if (meters < 1000f) return AvNum.Fixed(Math.Round(meters / 10f) * 10f, 0) + " M";
            return AvNum.Fixed(meters / 1000f, meters < 100000f ? 1 : 0) + " KM";
        }

        public static string RungThreshold(int rung, float tactical, float strategic)
        {
            if (rung <= 0) return "BASELINE";
            float value = rung == 1 ? tactical : strategic;
            return value > 0f ? MfdMissionOverview.Whole(value) : "UNSET";
        }

        public static float LadderFill(int stage, float nextGateProgress)
        {
            if (stage >= 2) return 1f;
            float fill = (stage + Math.Max(0f, Math.Min(1f, nextGateProgress))) / 2f;
            return Math.Max(0f, Math.Min(1f, fill));
        }
    }
}
