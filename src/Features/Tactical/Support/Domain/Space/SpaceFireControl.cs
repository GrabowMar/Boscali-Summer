using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal readonly struct SpaceImpact
    {
        public readonly float X, Z;
        public SpaceImpact(float x, float z) { X = x; Z = z; }
    }

    internal static class SpaceFireControl
    {
        public const float StandardCep = 120f, OpticalRadius = 25f, SarRadius = 30f;

        public const float MarkSnapRadius = 300f;
        public const float UnguidedRodHitChance = .4f;
        private const float UnguidedHitRadius = 100f;
        // Keep a miss beyond the rod's 420 m blast radius, even with minor flight drift.
        private const float UnguidedMissMin = 550f, UnguidedMissMax = 800f;
        private const float LargestUnitSample = .99999994f;

        public static bool TrySample(float x, float z, bool confirmedMark, bool sarOnly,
            float angleSample, float radiusSample, out SpaceImpact impact)
        {
            impact = default;
            if (!SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) || !float.IsFinite(angleSample) || !float.IsFinite(radiusSample)) return false;
            double angle = UnitSample(angleSample) * 2d * Math.PI;
            double sample = UnitSample(radiusSample);
            double maximum = sarOnly ? SarRadius : OpticalRadius;
            double radius = confirmedMark ? maximum * Math.Sqrt(sample) :
                StandardCep * Math.Sqrt(-Math.Log(1d - sample) / Math.Log(2d));
            double dx = Math.Cos(angle) * radius, dz = Math.Sin(angle) * radius;
            impact = new SpaceImpact((float)(x + dx), (float)(z + dz));
            if (confirmedMark && DistanceSquared(impact, x, z) > maximum * maximum)
            {
                double lower = 0, upper = 1;
                SpaceImpact inside = new SpaceImpact(x, z);
                for (int i = 0; i < 24; i++)
                {
                    double scale = (lower + upper) * .5d;
                    var candidate = new SpaceImpact((float)(x + dx * scale), (float)(z + dz * scale));
                    if (DistanceSquared(candidate, x, z) <= maximum * maximum) { lower = scale; inside = candidate; }
                    else upper = scale;
                }
                impact = inside;
            }
            return true;
        }

        public static bool TrySampleAim(in TaskedAim aim, float angleSample, float radiusSample, out SpaceImpact impact) =>
            TrySample(aim.X, aim.Z, aim.ConfirmedMark, aim.SarOnly, angleSample, radiusSample, out impact);

        public static bool TrySampleUnguidedRod(in TaskedAim aim, float hitSample, float angleSample, float radiusSample, out SpaceImpact impact)
        {
            impact = default;
            if (!SpaceRules.Coordinate(aim.X) || !SpaceRules.Coordinate(aim.Z) ||
                !float.IsFinite(hitSample) || !float.IsFinite(angleSample) || !float.IsFinite(radiusSample)) return false;

            bool hit = hitSample < UnguidedRodHitChance;
            if (hit && aim.ConfirmedMark) return TrySampleAim(aim, angleSample, radiusSample, out impact);

            double angle = UnitSample(angleSample) * 2d * Math.PI;
            double spread = UnitSample(radiusSample);
            double radius = hit ? UnguidedHitRadius * Math.Sqrt(spread)
                : UnguidedMissMin + spread * (UnguidedMissMax - UnguidedMissMin);
            impact = new SpaceImpact((float)(aim.X + Math.Cos(angle) * radius), (float)(aim.Z + Math.Sin(angle) * radius));
            return true;
        }

        public static bool TryNearestMark(System.Collections.Generic.IReadOnlyList<SpaceMark> marks, float x, float z, float now, out SpaceMark nearest)
        {
            nearest = default;
            double best = (double)MarkSnapRadius * MarkSnapRadius;
            bool found = false;
            for (int i = 0; marks != null && i < marks.Count; i++)
            {
                if (now >= marks[i].ExpiresAt) continue;
                double dx = (double)marks[i].X - x, dz = (double)marks[i].Z - z, d = dx * dx + dz * dz;
                if (d > best) continue;
                best = d; nearest = marks[i]; found = true;
            }
            return found;
        }

        private static double DistanceSquared(in SpaceImpact impact, float x, float z)
        {
            double dx = (double)impact.X - x, dz = (double)impact.Z - z;
            return dx * dx + dz * dz;
        }

        private static float UnitSample(float value) => Math.Clamp(value, 0, LargestUnitSample);
    }
}
