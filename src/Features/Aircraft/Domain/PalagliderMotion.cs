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

    // From the wrist to the middle of the fist: along the fingers and out of the palm. The glove closes round a grip of 28 mm.
    internal const float PalmAlong = .071f, PalmOut = .030f;

    internal static Vector3 Wrist(Vector3 fist, Vector3 fingers) => fist - fingers * PalmAlong - new Vector3(0f, -fingers.z, fingers.y) * PalmOut;

    // The elbows stay outside the swan-neck arms: out to the side over the lap, lower with the hands at the brakes.
    private static readonly Vector3 ElbowLap = new Vector3(1f, -.05f, -.12f), ElbowUp = new Vector3(1f, -1.2f, -.2f);

    internal static Vector3 ElbowPole(bool right, float reach)
    {
        Vector3 pole = Vector3.Lerp(ElbowLap, ElbowUp, Mathf.SmoothStep(0f, 1f, reach));
        return new Vector3(right ? pole.x : -pole.x, pole.y, pole.z);
    }

    // How far the upper arm is raised, for the shapes that open the sleeve's armpit: 1 with the hands at the brakes, 0 in the lap or with the brakes pulled.
    internal static float Raised(Vector3 shoulder, Vector3 elbow) => Mathf.Clamp01(((elbow - shoulder).normalized.y + .60f) / .56f);

    // The flight computer, strapped to the left thigh: it moves with the leg, on a cushion that tips it to the eye. face: out of its glass.
    private const float OnThigh = .64f, Lift = .134f, TipBack = .15838f, TipIn = .05241f; // the last two: tangents of 9 and 3 degrees

    internal static Vector3 Instrument(Vector3 hip, Vector3 knee, out Vector3 face)
    {
        Vector3 way = (knee - hip).normalized, up = Vector3.Cross(way, Vector3.Cross(Vector3.up, way)).normalized;
        face = (up - way * TipBack + new Vector3(TipIn, 0f, 0f)).normalized;
        return hip + (knee - hip) * OnThigh + up * Lift;
    }

    // Where the throttle cable reaches the frame, and its bends on the way there from the lower end of the grip: outside the forearm,
    // round behind the elbow. grip: the axis of the hand, thumb end up; fingers as above.
    internal static readonly Vector3 CableEnd = new Vector3(.212f, -.43f, -.4275f);

    internal static void Cable(Vector3[] bends, Vector3 fist, Vector3 fingers, Vector3 grip, Vector3 wrist, Vector3 elbow)
    {
        Vector3 way = (elbow - wrist).normalized, away = new Vector3(1f, -.75f, -.1f);
        away = (away - way * Vector3.Dot(away, way)).normalized;
        bends[0] = fist - grip * .060f;
        bends[1] = bends[0] - grip * .045f - fingers * .040f;
        bends[2] = wrist + (elbow - wrist) * .50f + away * .080f;
        bends[3] = elbow + away * .072f + way * .045f;
        bends[4] = CableEnd + new Vector3(.085f, -.030f, .120f);
        bends[5] = CableEnd + new Vector3(.030f, -.022f, .030f);
        bends[6] = CableEnd;
    }

    // A place on the smooth line through some points (Catmull and Rom's), t from 0 to 1.
    internal static Vector3 Spline(Vector3[] p, float t)
    {
        int last = p.Length - 1;
        float s = Mathf.Clamp(t * last, 0f, last - 1e-5f);
        int j = (int)s;
        s -= j;
        Vector3 a = p[Mathf.Max(j - 1, 0)], b = p[j], c = p[j + 1], d = p[Mathf.Min(j + 2, last)];
        return (b * 2f + (c - a) * s + (a * 2f - b * 5f + c * 4f - d) * (s * s) + (b * 3f - a - c * 3f + d) * (s * s * s)) * .5f;
    }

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
