using BoscaliSummer.Core.Game;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Height over the ground the flight path crosses in the next seconds, for the helicopters' terrain follow.</summary>
internal static class TerrainAhead
{
    private const float ClimbAllowanceMs = 15f; // ground further ahead counts less: there is still time to climb over it

    public static float Clearance(Aircraft aircraft, Vector3 pos)
    {
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        Vector3 flat = Vector3.ProjectOnPlane(velocity.sqrMagnitude > 25f ? velocity : aircraft.transform.forward, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) return aircraft.radarAlt;
        flat.Normalize();
        float speed = Mathf.Max(aircraft.speed, 60f), clearance = float.MaxValue;
        for (int step = 0; step <= 5; step++)
        {
            float seconds = 1f + 0.8f * step;
            Vector3 top = pos + flat * (speed * seconds) + Vector3.up * 3000f;
            float groundY = Datum.LocalSeaY;
            if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, 3400f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                groundY = Mathf.Max(groundY, hit.point.y);
            clearance = Mathf.Min(clearance, pos.y - groundY + ClimbAllowanceMs * (seconds - 1f));
        }
        return clearance;
    }
}
