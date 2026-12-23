using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Height over the ground the flight path crosses in the next seconds, for the helicopters' terrain follow.</summary>
internal static class TerrainAhead
{
    private const float ClimbAllowanceMs = 5f; // ground further ahead counts less: there is still time to climb over it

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

    /// <summary>Flies the height through the stick, ahead of the fly-by-wire: behind it, the fly-by-wire holds the nose still against the pull-up.</summary>
    public static void Fly(Aircraft aircraft, ControlInputs inputs, float targetAgl, float clearanceAhead)
    {
        ControlsFilter filter = aircraft.GetControlsFilter();
        ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
        if (fbw == null || !fbw.Enabled || aircraft.rb == null || aircraft.gearDeployed ||
            CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged) return;
        float speed = Mathf.Max(aircraft.speed, 1f);
        float pull = TerrainFollowDomain.Pull(aircraft.radarAlt, clearanceAhead, aircraft.rb.linearVelocity.y, targetAgl, aircraft.transform.up.y);
        // The turn rate a full stick asks for; without flight assist it is several times higher.
        float full = Mathf.Lerp(fbw.maxPitchAngularVel, fbw.gLimitPositive * 9.81f / Mathf.Max(speed, fbw.cornerSpeed * 0.75f), fbw.limitFactorSmoothed);
        inputs.pitch = Mathf.Clamp(-pull * 9.81f / speed / full, -0.9f, 0.35f); // positive is nose down
    }
}
