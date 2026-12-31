using BoscaliSummer.Core.Math;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

// The Palaglider's numbers and air forces. Sizes come from the blueprint's spec.json. Axes: x right, y up, z forward;
// origin midway between the hang points. Forces and torques are in the body frame, torques about the centre of mass.
internal static class PalagliderDomain
{
    internal const string Subsystem = "palaglider";
    internal const string JsonKey = "BS_Palaglider";
    internal const string DonorKey = "COIN";
    internal const string UnitName = "Palaglider";
    internal const int PrefabHash = 0x42535047;

    // Its two liveries. Without a name that is known the pilot's side decides, and whoever is neither flies BDF.
    internal static readonly string[] Liveries = { "BDF", "PALA" };

    internal static int LiveryIndex(string faction, string livery)
    {
        int named = livery == null ? -1 : System.Array.IndexOf(Liveries, livery);
        if (named >= 0) return named;
        return faction != null && (faction.IndexOf("PALA", System.StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Primeva", System.StringComparison.OrdinalIgnoreCase) >= 0) ? 1 : 0;
    }

    internal const float Mass = 140.5f, HangHeight = 1.32f, SpanM = 9.4f, HeightM = 8.54f, LengthM = 2.57f;
    internal const float TrimSpeed = 11.3f, FastSpeed = 14.8f, StallSpeed = 8f;
    internal const float FuelMass = 7.5f; // 10 litres, in Mass
    internal static readonly Vector3 CenterOfMass = new Vector3(0f, -.51f, -.094f);

    // Pitch, yaw, roll about the centre of mass. The wing counts with the air it holds and drags along (about 14 kg, 6.5 m up).
    internal static readonly Vector3 Inertia = new Vector3(670f, 140f, 775f);

    internal const float StaticThrust = 706f, ThrustFade = 16.6f; // N, N per m/s: 518 N at trim speed
    private static readonly Vector3 ThrustPoint = new Vector3(0f, -.19f, -.66f);
    private static readonly Vector3 LinePoint = new Vector3(0f, 3.2f, 0f);
    private const float RigDrag = .6f, LineDrag = .22f; // m2: pilot, cage, net, engine and wheels; lines

    // kg/s: a 200 cc two-stroke drinks 2 to 7 litres an hour.
    internal static float FuelFlow(float throttle) => Mathf.Lerp(.0004f, .0015f, throttle);

    internal const float WheelRadius = .2f, WheelTravel = .12f, SteerLock = 32f;
    internal static readonly Vector3[] Wheels =
        { new Vector3(-.78f, WheelRadius - HangHeight, -.46f), new Vector3(.78f, WheelRadius - HangHeight, -.46f), new Vector3(0f, WheelRadius - HangHeight, .84f) };
    internal const int NoseWheel = 2; // it steers, the rear pair brakes

    // The corners it can come to rest on when it tips over: cage, rear hubs, pegs, boots and the front of the nose wheel. The wheels'
    // own rays start inside this shape and so do not see it; it stays further off the ground than the wheels give.
    internal static Vector3[] Outline()
    {
        const int Ring = 16;
        const float Hub = WheelRadius - HangHeight;
        var at = new Vector3[Ring * 2 + 14];
        int n = 0;
        for (int i = 0; i < Ring; i++)
        {
            float a = i * 2f * Mathf.PI / Ring;
            at[n++] = new Vector3(.77f * Mathf.Cos(a), ThrustPoint.y + .77f * Mathf.Sin(a), -.46f);
            at[n++] = new Vector3(.77f * Mathf.Cos(a), ThrustPoint.y + .77f * Mathf.Sin(a), -.69f);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            at[n++] = new Vector3(.84f * side, Hub - .05f, -.61f);
            at[n++] = new Vector3(.84f * side, Hub - .05f, -.31f);
            at[n++] = new Vector3(.84f * side, Hub + .15f, -.58f);
            at[n++] = new Vector3(.84f * side, Hub + .15f, -.34f);
            at[n++] = new Vector3(.25f * side, Hub - .04f, .84f);
            at[n++] = new Vector3(.25f * side, Hub + .42f, .84f);
        }
        at[n++] = new Vector3(0f, Hub - .05f, 1.03f);
        at[n] = new Vector3(0f, Hub + .05f, 1.03f);
        return at;
    }

    private const int Strips = 12;
    private const float Span = 11.8f, Chord = 2.57f, TipK = .97f, ArcRadius = 5.17f, ArcHalf = 65.4f * Mathf.Deg2Rad, ArcCenter = 6.97f - ArcRadius;
    private const float LiftSlope = 4.3f, ZeroLift = -4f * Mathf.Deg2Rad, Rigging = 3.4f * Mathf.Deg2Rad, SpeedBar = -5.6f * Mathf.Deg2Rad;
    private const float WingDrag = .015f, InducedDrag = .045f;

    private static readonly Vector3[] stripPoint = new Vector3[Strips], stripNormal = new Vector3[Strips];
    private static readonly float[] stripArea = new float[Strips], stripBrake = new float[Strips];

    static PalagliderDomain()
    {
        for (int i = 0; i < Strips; i++)
        {
            float eta = -1f + (2f * i + 1f) / Strips, phi = ArcHalf * eta;
            float chord = Chord * Mathf.Sqrt(1f - TipK * eta * eta);
            stripNormal[i] = new Vector3(Mathf.Sin(phi), Mathf.Cos(phi), 0f);
            stripPoint[i] = stripNormal[i] * ArcRadius + new Vector3(0f, ArcCenter, .07f * chord - .02f * Chord);
            stripArea[i] = chord * Span / Strips;
            stripBrake[i] = Mathf.Abs(eta) > .2f ? 1f : .3f;
        }
    }

    internal readonly struct Load
    {
        internal readonly Vector3 Force, Torque;
        internal Load(Vector3 force, Vector3 torque) { Force = force; Torque = torque; }
    }

    // Where the pilot really looks, degrees down, for the game's own view tilt (65 either way) and pan: a little down when
    // looking ahead, so the land fills the view, and straight up at the end of the travel, or the wing could never be seen.
    internal static float HeadTilt(float tilt, float pan)
    {
        float up = Mathf.Clamp01(-tilt / 65f);
        return tilt + 12f * (1f - up) * Mathf.Max(0f, Mathf.Cos(pan * Mathf.Deg2Rad)) - 25f * up;
    }

    // How hard a turn may be: gentler when slow (the inner half would stall) and on the speed bar (the wing would roll over).
    internal static float Turning(float pitch, float roll) => Mathf.Clamp(roll, -1f, 1f) * (1f - EaseTurn * Mathf.Min(Mathf.Abs(pitch), 1f));

    private const float EaseTurn = .55f;

    // Stick to brake lines: pull brakes both sides, push lets the speed bar out, sideways brakes that side.
    internal static void Controls(float pitch, float roll, out float left, out float right, out float bar)
    {
        float both = Mathf.Clamp01(-pitch);
        left = Mathf.Clamp01(both + Mathf.Max(-roll, 0f) * TurnBrake);
        right = Mathf.Clamp01(both + Mathf.Max(roll, 0f) * TurnBrake);
        bar = Mathf.Clamp01(pitch);
    }

    internal const float TurnBrake = .4f;

    // Stands in for a trained pilot's hands on the brakes: they fly the lean the stick asks for (level when centred) and take the swing out of
    // power changes. MaxLean at full stick; PowerNose is how far full power swings the pilot forward under the wing.
    internal const float MaxLean = 48f * Mathf.Deg2Rad, PowerNose = 20f * Mathf.Deg2Rad;
    private static readonly Vector3 SwingDamping = new Vector3(1200f, 400f, 1200f); // N m per rad/s
    private const float LeanSpring = 1450f, NoseSpring = 2200f; // N m per rad

    // up: the world's up in the body frame; speed: through the air.
    internal static Vector3 Servos(Vector3 spin, Vector3 up, float speed, float roll, float throttle, float wing)
    {
        float lean = Mathf.Atan2(-up.x, up.y), nose = Mathf.Atan2(up.z, Mathf.Sqrt(up.x * up.x + up.y * up.y));
        float turn = Scalar.Pull * Mathf.Clamp(-up.x / Mathf.Max(up.y, .3f), -1.2f, 1.2f) / Mathf.Max(speed, 6f);
        float hold = up.y > 0f ? up.y * up.y * up.y * up.y : 0f; // a leaning wing has to dip its nose; holding it up stalls the inner half
        Vector3 off = spin - up * turn; // a steady turn is not a swing
        return new Vector3(-off.x * SwingDamping.x + (nose - PowerNose * throttle) * NoseSpring * hold, -off.y * SwingDamping.y,
            -off.z * SwingDamping.z - (roll * MaxLean - lean) * LeanSpring) * wing;
    }

    internal static void Coefficients(float alpha, float brake, out float lift, out float drag)
    {
        float top = 1.45f + .5f * brake; // gentler than a real wing: snapping the stick across must never stall one half
        float linear = LiftSlope * (alpha - ZeroLift) + .6f * brake;
        float stall = Mathf.Clamp01((linear - top) / 1.6f);
        float plate = 2f * Mathf.Sin(alpha);
        lift = Mathf.Lerp(Mathf.Clamp(linear, -.6f, top), plate * Mathf.Cos(alpha), stall);
        drag = WingDrag + InducedDrag * lift * lift + .03f * brake * brake + stall * plate * Mathf.Sin(alpha);
    }

    // air: velocity through the air; spin: turn rate; wing: 0 packed .. 1 overhead and full; rolling: 1 on the wheels, where the
    // wing swings on its hang points and leaves the frame upright, 0 in flight.
    internal static Load Forces(Vector3 air, Vector3 spin, float density, float throttle, float left, float right, float bar, float wing, float rolling)
    {
        Vector3 force = Vector3.zero, torque = Vector3.zero;
        float half = .5f * density;
        void Add(Vector3 f, Vector3 at) { force += f; torque += Vector3.Cross(at - CenterOfMass, f); }

        for (int i = 0; i < Strips && wing > 0f; i++)
        {
            Vector3 n = stripNormal[i];
            Vector3 u = air + Vector3.Cross(spin, stripPoint[i] - CenterOfMass);
            float across = Vector3.Dot(u, n), speed = Mathf.Sqrt(across * across + u.z * u.z);
            if (speed < .1f) continue;
            float alpha = Mathf.Atan2(-across, u.z) + Rigging + SpeedBar * bar + rolling * GlideAngle;
            Coefficients(alpha, stripBrake[i] * (i < Strips / 2 ? left : right), out float cl, out float cd);
            Vector3 f = (n * u.z - new Vector3(0f, 0f, across)) * cl - (n * across + new Vector3(0f, 0f, u.z)) * cd;
            Add(f * (half * speed * stripArea[i] * wing * wing), Vector3.Lerp(stripPoint[i], new Vector3(stripPoint[i].x * .05f, 0f, 0f), rolling));
        }
        float v = air.magnitude;
        Add(air * (-half * v * RigDrag), CenterOfMass);
        Add(air * (-half * v * LineDrag * wing), Vector3.Lerp(LinePoint, Vector3.zero, rolling));
        Add(new Vector3(0f, 0f, throttle * Mathf.Max(StaticThrust - ThrustFade * Mathf.Max(air.z, 0f), 0f)), ThrustPoint);
        return new Load(force, torque);
    }

    private const float GlideAngle = 6.5f * Mathf.Deg2Rad; // on the wheels the wing trims itself to its own angle of attack

    private const float WheelSpring = 16000f, WheelDamping = 900f, WheelGrip = 1200f, Friction = .8f, RollingDrag = .05f;

    // One wheel on the ground, all in the body frame. depth: how far the tyre is pressed in; velocity: of the contact point.
    internal static Vector3 WheelForce(float depth, Vector3 velocity, Vector3 normal, float steer, float brake)
    {
        float load = Mathf.Clamp(depth * WheelSpring - Vector3.Dot(velocity, normal) * WheelDamping, 0f, 9000f);
        var side = new Vector3(Mathf.Cos(steer), 0f, -Mathf.Sin(steer));
        side = (side - normal * Vector3.Dot(side, normal)).normalized;
        Vector3 ahead = Vector3.Cross(side, normal);
        // shortcut: grip is a damper, so a parked frame creeps a few cm/s on a slope; add a held anchor point if that shows
        float along = -Vector3.Dot(velocity, ahead) * WheelGrip, across = -Vector3.Dot(velocity, side) * WheelGrip;
        float hold = load * Mathf.Lerp(RollingDrag, Friction, brake);
        Vector3 grip = ahead * Mathf.Clamp(along, -hold, hold) + side * Mathf.Clamp(across, -load * Friction, load * Friction);
        return normal * load + Vector3.ClampMagnitude(grip, load * Friction);
    }

    // Full lock when slow; faster, only as much as turns at .35 g, since a trike with one wheel in front tips at .6 g.
    internal static float Steer(float yaw, float speed) =>
        Mathf.Clamp(yaw, -1f, 1f) * Mathf.Min(SteerLock * Mathf.Deg2Rad, Mathf.Atan2(.35f * Scalar.Pull * 1.3f, speed * speed));

    // The wing lies behind the frame, comes up and fills once the roll starts, and falls back when the frame stops.
    internal static float Inflate(float wing, float speed, bool rolling, float dt) =>
        !rolling ? Mathf.MoveTowards(wing, 1f, dt / .8f) : Mathf.MoveTowards(wing, speed > 1.5f ? 1f : 0f, dt * (speed > 1.5f ? .5f : .35f));
}
