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
                // Orbital launch vehicles and air-ASAT missiles carry their own networked visuals.
                if (flight.Kind != OpsFlightKind.GroundAsat || flight.Id <= lastPlayed) continue;
                lastPlayed = flight.Id;
                float remaining = flight.EndsAt - now;
                if (remaining < 3f || !SupportTargeting.TryMapPoint(new GlobalPosition(flight.X, 0f, flight.Z), out Vector3 ground)) continue;
                SatelliteLaunchVisuals.Play(ground, remaining, flight.Kind);
            }
        }
    }
}
