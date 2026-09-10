using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal readonly struct StrikeWaypoint
    {
        public readonly float X;
        public readonly float Z;

        public StrikeWaypoint(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    internal static class StrikeBallistics
    {
        public const int MaxWaypoints = 8;

        public const int MaxLegs = 6;

        public static float TimeOfFlight(float distanceMeters, float topSpeed)
        {
            if (distanceMeters <= 0f || topSpeed <= 0f) return -1f;
            if (!float.IsFinite(distanceMeters) || !float.IsFinite(topSpeed)) return -1f;
            return distanceMeters / topSpeed;
        }

        public static float MultiLegTimeOfFlight(IReadOnlyList<StrikeWaypoint> points, float topSpeed)
        {
            if (points == null || points.Count < 2 || points.Count > MaxWaypoints) return -1f;
            if (topSpeed <= 0f || !float.IsFinite(topSpeed)) return -1f;
            float length = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                float dx = points[i].X - points[i - 1].X;
                float dz = points[i].Z - points[i - 1].Z;
                length += (float)System.Math.Sqrt(dx * dx + dz * dz);
            }
            return TimeOfFlight(length, topSpeed);
        }

        public static bool LegRefusedBySeeker(float missileToWaypoint, float missileToTarget, float terminalRange)
        {
            if (terminalRange <= 0f || !float.IsFinite(terminalRange)) return true;
            float rim = terminalRange * 0.5f;
            return missileToWaypoint <= rim || missileToTarget <= rim;
        }
    }
}
