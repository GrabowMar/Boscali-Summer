using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Tasks
{
    internal static class AreaGuard
    {
        public static float MinRadius = 2000f, MaxRadius = 40000f, CapRadius = 8000f, SweepRadius = 12000f, MinLeash = 10000f;
        public static float LeashFactor = 1.5f;

        public static float ReEngageSeconds = 20f;

        public const int SweepPoints = 6;
        public static float SweepCircuit = 0.6f;

        public static float Clamp(float radius) =>
            float.IsNaN(radius) ? CapRadius : radius < MinRadius ? MinRadius : radius > MaxRadius ? MaxRadius : radius;

        public static string Word(WingTask t) =>
            t == null || t.GuardRadius <= 0f ? null : t.Kind == TaskKind.Patrol ? "SWEEP" : "CAP";

        public static bool Inside(WingTask t, Vec3 p)
        {
            if (t == null || t.GuardRadius <= 0f) return false;
            float dx = p.X - t.Center.X, dz = p.Z - t.Center.Z;
            return dx * dx + dz * dz <= t.GuardRadius * t.GuardRadius;
        }

        public static float Leash(WingTask t) =>
            t == null || t.GuardRadius <= 0f ? 0f : Math.Max(MinLeash, LeashFactor * t.GuardRadius);

        public static bool MayEngage(WingTask t, float fromCentre, float sinceTakeBack) =>
            t != null && t.GuardRadius > 0f && fromCentre <= Leash(t) && !(sinceTakeBack < ReEngageSeconds);

        public static Waypoint[] Circuit(Waypoint center, float radius)
        {
            var points = new Waypoint[SweepPoints];
            float r = SweepCircuit * radius;
            for (int i = 0; i < SweepPoints; i++)
            {
                double a = 2.0 * Math.PI * i / SweepPoints;
                points[i] = new Waypoint
                {
                    X = center.X + (float)(Math.Sin(a) * r), Z = center.Z + (float)(Math.Cos(a) * r),
                    Altitude = center.Altitude, Speed = center.Speed,
                };
            }
            return points;
        }
    }
}
