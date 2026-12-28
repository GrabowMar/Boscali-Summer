using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// What a walking machine has to know of the world to place its feet, the same on every peer: how its hull moves, and the ground.
internal struct GroundWalk
{
    private const float MeasureS = 0.12f, JumpM = 4f;
    private const float RayUpM = 1.4f, RayDownM = 1.6f; // over and under the hull's own plane: further than a leg can do anything with

    public Vector3 Velocity;
    public float Turning; // radians a second, clockwise from above
    private GlobalPosition lastAt;
    private float lastHeading;
    private bool seen;

    public void Pause() => seen = false;

    // Where the hull is simulated its body knows how fast it is. On every other peer the network moves it, and only the way it
    // makes from frame to frame tells. False in the first frame after a pause: the feet stand anywhere then.
    public bool Follow(Transform root, Rigidbody body, float dt)
    {
        GlobalPosition at = root.position.ToGlobalPosition();
        Vector3 forward = root.forward;
        float heading = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        bool known = seen;
        if (!known)
        {
            Velocity = Vector3.zero;
            Turning = 0f;
        }
        if (!body.isKinematic)
        {
            Velocity = body.linearVelocity;
            Turning = body.angularVelocity.y;
        }
        else if (known)
        {
            Vector3 moved = at - lastAt;
            float k = 1f - Mathf.Exp(-dt / MeasureS);
            if (moved.sqrMagnitude < JumpM * JumpM) Velocity += (moved / dt - Velocity) * k;
            Turning += (Mathf.DeltaAngle(lastHeading, heading) * Mathf.Deg2Rad / dt - Turning) * k;
        }
        lastAt = at;
        lastHeading = heading;
        seen = true;
        return known;
    }

    public static bool Ground(Vec3 place, out Vec3 point, out Vec3 normal)
    {
        Vector3 from = new Vector3(place.X, place.Y + RayUpM, place.Z);
        bool hit = Physics.Raycast(from, Vector3.down, out RaycastHit found, RayUpM + RayDownM, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        point = hit ? found.point.ToVec3() : Vec3.Zero;
        normal = hit ? found.normal.ToVec3() : Vec3.Up;
        return hit;
    }
}
