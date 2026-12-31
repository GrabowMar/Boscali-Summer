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
    private GlobalPosition lastAt, lastGround;
    private Quaternion lastRotation;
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

    // Follow, and the hull's own way since the last frame in its axes then: how far the ground went by under its feet.
    public bool Follow(Transform root, Rigidbody body, float dt, float feetBelow, out Vector3 moved, out float turned)
    {
        bool known = Follow(root, body, dt);
        GlobalPosition ground = (root.position - root.up * feetBelow).ToGlobalPosition();
        moved = Vector3.zero;
        turned = 0f;
        if (known)
        {
            Quaternion back = Quaternion.Inverse(lastRotation);
            moved = back * (ground - lastGround);
            Vector3 heading = back * root.forward;
            turned = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
        }
        lastGround = ground;
        lastRotation = root.rotation;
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

// The ground under the two feet of a walking machine. The hull stands square to the ground under its middle; under its feet it
// may lie higher or lower. A foot that stands is on it at once. One in the air comes to it a little later, so that it does not
// jump at a step.
internal sealed class GroundFeet
{
    private const float MostRiseM = 0.5f, MostDropM = 0.45f, MostTiltDeg = 12f; // against the hull's plane

    private readonly Transform root;
    private readonly float hullHeight;
    private readonly float[] rise = new float[2];

    public readonly Vector3[] Slope = { Vector3.up, Vector3.up }; // of the ground under each foot, in the hull
    public float Step; // seconds since the last pose; after a pause a long one, for the feet stand on whatever is there now

    public GroundFeet(Transform root, float hullHeight)
    {
        this.root = root;
        this.hullHeight = hullHeight;
    }

    public float Under(bool right, float x, float z, bool stands)
    {
        int side = right ? 1 : 0;
        Vector3 at = root.TransformPoint(new Vector3(x, -hullHeight, z)), up = Vector3.up;
        float over = 0f;
        if (GroundWalk.Ground(at.ToVec3(), out Vec3 point, out Vec3 normal))
        {
            over = Mathf.Clamp((point.Y - at.y) * root.up.y, -MostDropM, MostRiseM);
            up = Vector3.RotateTowards(up, root.InverseTransformDirection(normal.ToUnity()), MostTiltDeg * Mathf.Deg2Rad, 0f);
        }
        float k = 1f - Mathf.Exp(-(stands ? 40f : 14f) * Step);
        rise[side] += (over - rise[side]) * k;
        Slope[side] = Vector3.Slerp(Slope[side], up, k);
        return rise[side];
    }
}
