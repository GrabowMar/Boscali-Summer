using System;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal readonly struct RodSchedule
    {
        public readonly float WarnAt, LaunchAt, ImpactAt;
        public RodSchedule(float warnAt, float launchAt, float impactAt) { WarnAt = warnAt; LaunchAt = launchAt; ImpactAt = impactAt; }
        public float LeadSeconds => ImpactAt - WarnAt;
        public bool Valid => SpaceRules.MissionTime(WarnAt) && float.IsFinite(LaunchAt) && float.IsFinite(ImpactAt);
    }

    internal static class RodTiming
    {
        public const float WarningSeconds = 15f;

        public const float ReleaseAltitude = 20000f, ReleaseSpeed = 2500f;

        public const float MinimumFlightSeconds = 5f;

        public const float FlightMarginSeconds = 1f;

        public static float Dwell(float flightSeconds) =>
            !float.IsFinite(flightSeconds) || flightSeconds <= 0f ? WarningSeconds : Math.Max(0f, WarningSeconds - flightSeconds);

        public static RodSchedule Plan(float now, float flightSeconds)
        {
            float estimate = !float.IsFinite(flightSeconds) || flightSeconds <= 0f ? 0f : flightSeconds;
            float flight = Math.Max(0f, estimate - FlightMarginSeconds);
            float launch = now + Dwell(flight);
            return new RodSchedule(now, launch, launch + flight);
        }
    }

    internal sealed class RodFlightEstimate
    {
        public const int Window = 4;
        public const float ShortestPlausible = 3f, LongestPlausible = 60f;
        private readonly float[] samples = new float[Window];
        private int next;

        public int Count { get; private set; }

        public float Seconds
        {
            get
            {
                if (Count == 0) return RodTiming.MinimumFlightSeconds;
                float shortest = float.MaxValue;
                for (int i = 0; i < Count; i++) shortest = Math.Min(shortest, samples[i]);
                return shortest;
            }
        }

        public void Reset() { Count = 0; next = 0; }

        public bool Record(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds < ShortestPlausible || seconds > LongestPlausible) return false;
            samples[next] = seconds;
            next = (next + 1) % Window;
            if (Count < Window) Count++;
            return true;
        }
    }
}
