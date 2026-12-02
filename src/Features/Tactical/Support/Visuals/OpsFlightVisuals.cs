using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal static class OpsFlightVisuals
    {
        private static int lastPlayed;

        public static void Reset() => lastPlayed = 0;

        public static void Tick(OpsMirror mirror, float now)
        {
            if (mirror == null || !mirror.Known || !mirror.State.Active) return;
            foreach (OpsFlightRow flight in mirror.State.Flights)
            {
                if (flight.Id <= lastPlayed) continue;
                lastPlayed = flight.Id;
                // Air-ASAT is a physical launched missile with its own zoom-climb trail and FX.
                if (flight.Kind == OpsFlightKind.AirAsat) continue;
                float remaining = flight.EndsAt - now;
                if (remaining < 3f || !SupportTargeting.TryMapPoint(new GlobalPosition(flight.X, 0f, flight.Z), out Vector3 ground)) continue;
                SatelliteLaunchVisuals.Play(ground, remaining, flight.Kind);
            }
        }
    }
}
