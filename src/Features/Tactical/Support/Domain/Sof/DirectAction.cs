using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Sof
{
    internal static class DirectAction
    {
        public const float Reach = 2000f, BaseSeconds = 45f;

        public static float Seconds(float power) => BaseSeconds / PerkPower.Sane(power);

        public static int OddsPercent(float power, int teamsAfield) =>
            (int)Math.Round(PerkPower.ClampOdds(0.55f * PerkPower.Sane(power) + 0.05f * Math.Max(0, teamsAfield)) * 100f, MidpointRounding.AwayFromZero);

        public static bool TryNearest(IReadOnlyList<SofTarget> revealed, Func<SofTarget, bool> highValue, float x, float z, out SofTarget best)
        {
            best = default;
            float bestD = float.MaxValue;
            bool found = false;
            for (int i = 0; revealed != null && i < revealed.Count; i++)
            {
                SofTarget t = revealed[i];
                if (t.Kind != TargetKind.Ground && t.Kind != TargetKind.Anchor) continue;
                if (highValue != null && !highValue(t)) continue;
                float d = SofRules.Distance(t.X, t.Z, x, z);
                if (d > Reach || d >= bestD) continue;
                bestD = d; best = t; found = true;
            }
            return found;
        }
    }
}
