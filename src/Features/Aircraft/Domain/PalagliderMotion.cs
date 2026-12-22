using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

// How the Palaglider's loose parts move: the wing off the grass and the risers under it, the pilot's arms and legs, the propeller.
// Axes as in PalagliderDomain: x right, y up, z forward, origin midway between the hang points; metres and radians.
internal static class PalagliderMotion
{
    // The wing comes up middle first. PalagliderWing.hlsl places every corner of it by these same rules (PG_Up, PG_Turn).
    internal const float LeanBack = 97f * Mathf.Deg2Rad, RiserRest = 55f * Mathf.Deg2Rad, LastDelay = .75f;

    internal static float Rise(float wing, float delay)
    {
        float t = Mathf.Clamp01((wing * 1.55f - delay) / .55f);
        return t * t * (3f - 2f * t);
    }

    internal static float Lean(float wing) => LeanBack * (1f - Mathf.SmoothStep(0f, 1f, wing));

    // A point turned about the hang points: its top back over the tail, then to the right.
    internal static Vector3 Turn(Vector3 p, float back, float side)
    {
        float s = Mathf.Sin(back), c = Mathf.Cos(back);
        p = new Vector3(p.x, p.y * c + p.z * s, p.z * c - p.y * s);
        s = Mathf.Sin(side);
        c = Mathf.Cos(side);
        return new Vector3(p.x * c + p.y * s, p.y * c - p.x * s, p.z);
    }

    // Where a point at the top of the risers is: lying back over the cage, or pulled up by the wing.
    internal static Vector3 RiserTop(Vector3 flying, float wing, float back, float side) =>
        Vector3.Lerp(Turn(flying, RiserRest, 0f), Turn(flying, Lean(wing) + back, side), Rise(wing, 0f));

    // A swinging thing pulled towards `rest`: pace in radians per second, damping 1 = does not overshoot.
    internal static void Swing(ref float angle, ref float rate, float rest, float pace, float damping, float dt)
    {
        dt = Mathf.Min(dt, .05f);
        rate += ((rest - angle) * pace * pace - 2f * damping * pace * rate) * dt;
        angle += rate * dt;
    }

    // The pilot sits leaning back. Left and right are mirror images: x is given for the right side.
    internal const float Recline = 15.1f; // degrees
    private static readonly Vector3 LapLeft = new Vector3(.205f, -.545f, .085f), LapRight = new Vector3(.165f, -.545f, .185f);
    private static readonly Vector3 HandUp = new Vector3(.250f, .060f, .26f), HandPulled = new Vector3(.270f, -.360f, .16f);
    private static readonly Vector3 HandleParked = new Vector3(.270f, .255f, -.105f);
    internal const float Pickup = .6f; // of the way from the lap: here the hand takes the brake handle off the riser

    // The middle of the closed fist. reach: 0 on the lap, 1 at the brakes; pull: how far that brake is down, 0 to 1.
    internal static Vector3 Fist(bool right, float reach, float pull)
    {
        Vector3 at = reach < Pickup
            ? Vector3.Lerp(right ? LapRight : LapLeft, HandleParked, Mathf.SmoothStep(0f, 1f, reach / Pickup)) + new Vector3(.05f, 0f, .10f) * Mathf.Sin(reach / Pickup * Mathf.PI)
            : Vector3.Lerp(HandleParked, Vector3.Lerp(HandUp, HandPulled, pull), Mathf.SmoothStep(0f, 1f, (reach - Pickup) / (1f - Pickup)));
        return new Vector3(right ? at.x : -at.x, at.y, at.z);
    }

    // Which way the hand points, thumb inwards: away from the shoulder, so the palm looks down in the lap and forward up high.
    internal static Vector3 Fingers(Vector3 shoulder, Vector3 fist) => new Vector3(0f, fist.y - shoulder.y + .33f, fist.z - shoulder.z).normalized;

    internal static Vector3 Wrist(Vector3 fist, Vector3 fingers) => fist - fingers * .108f - new Vector3(0f, -fingers.z, fingers.y) * .007f;

    internal static Vector3 ElbowPole(bool right) => new Vector3(right ? 1f : -1f, -.45f, -.5f);

    // Legs off the pegs: thigh level, shin hanging a little forward and swinging about the knee. Ankle against the hip.
    internal static Vector3 LooseAnkle(bool right, float thigh, float shin, float swingAhead, float swingRight, out Vector3 toe)
    {
        float side = right ? 1f : -1f;
        toe = Turn(new Vector3(.08f * side, -.30f, 1f).normalized, swingAhead, -swingRight);
        return new Vector3(.10f * side, -.05f, 1f).normalized * thigh + Turn(new Vector3(.02f * side, -1f, .42f).normalized, swingAhead, -swingRight) * shin;
    }

    internal static Vector3 KneePole(bool right) => new Vector3(right ? .25f : -.25f, 1f, .3f);

    // The propeller turns 3.5 times slower than the engine, through a clutch that lets go at idle.
    internal const float FullRpm = 2350f, Gear = 3.5f, IdleRpm = 2000f;

    internal static float PropRpm(float power) => power > .02f ? FullRpm * Mathf.Sqrt(power) : 0f;

    // How much of the propeller is a blur: 0 = blades, 1 = disc.
    internal static float Blur(float rpm) => Mathf.Clamp01((rpm - 350f) / 550f);
}

// The two-stroke behind the seat: the starter turns it when the throttle opens, and it is cut after a few seconds with the
// throttle closed, so that a glide is silent.
internal struct PalagliderEngine
{
    internal const float CrankTime = .65f, CutAfter = 4f;
    private float crank, idle;

    internal bool Running { get; private set; }
    internal bool Cranking => crank > 0f && !Running;

    internal static PalagliderEngine Turning => new PalagliderEngine { Running = true };

    // The throttle the engine answers to.
    internal float Step(float asked, bool fuel, float dt)
    {
        bool open = asked > .02f && fuel;
        idle = open ? 0f : idle + dt;
        crank = open && !Running ? crank + dt : 0f;
        if (crank > CrankTime) Running = true;
        if (idle > CutAfter || !fuel) Running = false;
        return open && Running ? asked : 0f;
    }
}
