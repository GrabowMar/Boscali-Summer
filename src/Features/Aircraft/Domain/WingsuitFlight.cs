using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

// The way down without the Palaglider: its pilot's wingsuit, then the small canopy off the pilot's back. One point of mass that
// posture and toggles steer. Numbers from the blueprint's spec.json (wingsuit, canopy, drop). World axes, SI units, radians.
internal sealed class WingsuitFlight
{
    internal const float Mass = 89.7f, WarnHeight = 350f, SpreadTime = 1.6f, OpenTime = 3f;
    internal const float BestLift = .7072f, MostLift = 1.25f, DiveLift = .12f; // stick let go, pulled, pushed
    internal const float SuitLean = 55f * Mathf.Deg2Rad, CanopyLean = 35f * Mathf.Deg2Rad;

    private const float SuitArea = 1.481f, ZeroDrag = .1179f, LiftDrag = .2357f, Tumbling = .55f; // Tumbling: arms in, suit not spread yet
    private const float LiftSlope = 2.25f; // per rad: at best glide the body lies level
    private const float CanopyArea = 22.3f, CanopyLift = .70f, BrakedLift = 1.5f, CanopyZeroDrag = .12f, CanopyLiftDrag = .1894f, BrakeDrag = .06f;
    private const float Posture = .35f, ToggleTime = .7f, TurnToggle = .5f, OpeningLoad = 4.5f; // s, s, share of a full pull, g

    private float leanRate;

    internal float Airborne { get; private set; } // s
    internal float Lift { get; private set; } = BestLift;
    internal float Lean => lean; // right wing down is positive
    internal float Heading { get; private set; } // degrees, where the head (suit) or the canopy points
    internal float Open { get; private set; }
    internal float Left { get; private set; } // toggles, 0 to 1
    internal float Right { get; private set; }
    internal bool Pulled { get; private set; }
    internal float Spread => Mathf.Clamp01(Airborne / SpreadTime) * (1f - Smooth(0f, .3f, Open)); // how much of the suit is flying
    private float lean;

    internal WingsuitFlight(float heading) => Heading = heading;

    internal void Pull() => Pulled = true;

    internal static float Smooth(float from, float to, float x)
    {
        float t = Mathf.Clamp01((x - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    private static float SuitDrag(float lift) => ZeroDrag + LiftDrag * lift * lift;

    // air: velocity through the air; pitch: pulled is negative, as in the Palaglider.
    internal void Step(Vector3 air, float pitch, float roll, float dt)
    {
        Airborne += dt;
        if (Pulled) Open = Mathf.MoveTowards(Open, 1f, dt / OpenTime);
        float flat = Mathf.Sqrt(air.x * air.x + air.z * air.z), descent = Mathf.Atan2(-air.y, flat);

        // Whoever lets go of the stick flies the best glide, and takes the long swing out of it as a trained jumper would.
        float want = pitch < 0f ? Mathf.Lerp(BestLift, MostLift, -pitch) : Mathf.Lerp(BestLift, DiveLift, pitch);
        float steady = Mathf.Atan2(SuitDrag(want), want * Mathf.Cos(lean));
        want = Mathf.Min(want * (1f + Mathf.Clamp((descent - steady) * 1.27f, -.1f, .1f)), MostLift);
        Lift += (want - Lift) * Mathf.Min(dt / Posture, 1f);

        float hands = Smooth(.7f, .9f, Open), both = Mathf.Clamp01(-pitch); // on the toggles once the canopy is up
        Left = Mathf.MoveTowards(Left, Mathf.Clamp01(both + Mathf.Max(-roll, 0f) * TurnToggle) * hands, dt / ToggleTime);
        Right = Mathf.MoveTowards(Right, Mathf.Clamp01(both + Mathf.Max(roll, 0f) * TurnToggle) * hands, dt / ToggleTime);
        float under = Mathf.Clamp((Right - Left) / TurnToggle, -1f, 1f) * CanopyLean;
        PalagliderMotion.Swing(ref lean, ref leanRate, Open > 0f ? under : roll * SuitLean * Spread, 3.2f, .8f, dt);

        if (flat < 1f) return; // falling straight down it keeps pointing where it did
        float off = Mathf.DeltaAngle(Heading, Mathf.Atan2(air.x, air.z) * Mathf.Rad2Deg);
        Heading += Mathf.Clamp(off, -180f * dt, 180f * dt);
    }

    internal Vector3 Force(Vector3 air, float density)
    {
        float speed = air.magnitude;
        if (speed < .1f) return Vector3.zero;
        Vector3 ahead = air / speed, up = Up(ahead);
        float push = .5f * density * speed * speed, spread = Spread, lift = Lift * spread, drag = Mathf.Lerp(Tumbling, SuitDrag(lift), spread);
        Vector3 force = (up * lift - ahead * (drag * (1f - Smooth(.5f, 1f, Open)))) * (push * SuitArea);
        if (Open <= 0f) return force;

        // The canopy: at first a bundle that only drags, then the cells fill and it starts to fly. The slider keeps the shock down.
        float brakes = (Left + Right) * .5f, cl = Mathf.Lerp(CanopyLift, BrakedLift, brakes), cd = CanopyZeroDrag + CanopyLiftDrag * cl * cl + BrakeDrag * brakes;
        float filled = .02f * Smooth(0f, .15f, Open) + .98f * Open * Open * Mathf.Sqrt(Open), flying = Mathf.Atan2(cl, cd) * Smooth(.45f, 1f, Open);
        float pull = Mathf.Min(push * CanopyArea * Mathf.Sqrt(cl * cl + cd * cd) * filled, OpeningLoad * 9.81f * Mass);
        return force + (up * Mathf.Sin(flying) - ahead * Mathf.Cos(flying)) * pull;
    }

    // Which way the lift points: square to the way through the air, leant over by the bank.
    private Vector3 Up(Vector3 ahead)
    {
        float h = Heading * Mathf.Deg2Rad;
        Vector3 up = Vector3.Cross(ahead, new Vector3(Mathf.Cos(h), 0f, -Mathf.Sin(h))).normalized;
        return up * Mathf.Cos(lean) + Vector3.Cross(up, ahead) * Mathf.Sin(lean);
    }

    // Where the nose settles with this much lift, whatever the body still has to swing through.
    internal float Trim => Lift / LiftSlope - Mathf.Atan2(SuitDrag(Lift), Lift);

    // How far the spread body's head points above the horizon.
    internal float Nose(Vector3 air) => Lift * Spread / LiftSlope - Mathf.Atan2(-air.y, Mathf.Sqrt(air.x * air.x + air.z * air.z));

    // The last height to pull at: three seconds to do it, 60 m to open, and a little to steer the landing.
    internal static float PullHeight(float sink) => 94f + 3f * Mathf.Max(sink, 0f);

    // 0: high enough. 1: open soon. 2: now.
    internal static int Alarm(float height, float sink) => height > WarnHeight ? 0 : height > PullHeight(sink) ? 1 : 2;
}
