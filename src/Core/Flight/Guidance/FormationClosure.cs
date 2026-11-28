using System;

namespace BoscaliSummer.Core.Flight.Guidance
{
    internal static class FormationClosure
    {
        internal readonly struct Controls
        {
            public readonly float Throttle;
            public readonly bool Airbrake;
            public Controls(float throttle, bool airbrake) { Throttle = throttle; Airbrake = airbrake; }
        }

        public static float SafeClosure(float distance, float braking, float responseSeconds)
        {
            double decel = System.Math.Max(0.1f, braking);
            double lag = decel * System.Math.Max(0f, responseSeconds);
            return (float)(System.Math.Sqrt(lag * lag + 2d * decel * System.Math.Max(0f, distance)) - lag);
        }
    }
}
