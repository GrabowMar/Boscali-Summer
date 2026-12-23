using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// The TW-7's procedural gait. Lengths in metres in the vehicle frame (x right, y up, z forward, origin at the hip centre
// of the art's pose = the vehicle root); angles in degrees, joint angles positive toward the nose.
//
// Walk, fast walk and run differ in how long a foot stays down, how far ahead it lands and how high it lifts; the number
// of steps per second barely grows (under 2 at top speed) while the stride does (15 m per cycle at 13.9 m/s).
// A planted foot is a spot in the vehicle frame that the hull's own motion carries backwards, so it stays where it was put
// on the ground whatever the hull does; only a swinging foot moves relative to the hull.

// The rig (nomodkit mods/boscalisummer/vehicles/tw7/art/SPEC.md).
internal static class Tw7Rig
{
    public const float HipHeight = 3.40f;   // hip joints above the ground at rest (= the ride height)
    public const float HalfSpan = 1.05f;    // the legs stand in the planes x = -+HalfSpan
    public const float Thigh = 1.354f, Shin = 0.979f, Tarsus = 1.362f; // hip-knee, knee-rear ankle, rear ankle-foot pivot
    public const float PivotHeight = 0.56f; // foot pivot (the toe plate hangs on it) above the sole
    public const float RestReach = 0.54f;   // foot pivot ahead of its hip in the art's pose
    public const float WaistUp = 0.6f;      // torso mount above the hip centre; the pelvis tilts about it
    public const float ThighRest = 37.8f, ShinRest = -57.93f, TarsusRest = 23.36f; // from straight down

    // What the model takes before its own parts cut into each other (Blender sweep, SPEC.md), degrees from rest.
    public const float HipMin = -52f, HipMax = 55f, KneeMin = -30f, KneeMax = 50f;
    public const float AnkleMin = -50f, AnkleMax = 34f, ToeMin = -30f, ToeMax = 65f;
    public const float KneeReachMin = 1.085f, KneeReachMax = 2.15f; // hip to rear ankle at KneeMin and KneeMax
}

internal readonly struct Tw7Leg
{
    public readonly float Splay;              // thigh leaning out toward +x
    public readonly float Hip, Knee, Ankle;   // from the art's rest pose
    public readonly float Toe;                // toe plate against the lower leg, from rest
    public readonly float ToePitch, ToeYaw;   // toe plate in the vehicle frame: nose up, heading to the right
    public readonly float X, Y, Z;            // foot pivot
    public readonly bool Planted;
    public readonly bool Reached;             // false: the spot is out of the leg's reach and the leg stops short

    // Every joint inside what the model takes.
    public bool Within => Reached && Hip >= Tw7Rig.HipMin && Hip <= Tw7Rig.HipMax && Knee >= Tw7Rig.KneeMin &&
        Knee <= Tw7Rig.KneeMax && Ankle >= Tw7Rig.AnkleMin && Ankle <= Tw7Rig.AnkleMax && Toe >= Tw7Rig.ToeMin &&
        Toe <= Tw7Rig.ToeMax;

    public Tw7Leg(float splay, float hip, float knee, float ankle, float toe, float toePitch, float toeYaw, float x, float y,
        float z, bool planted, bool reached)
    {
        Splay = splay;
        Hip = hip;
        Knee = knee;
        Ankle = ankle;
        Toe = toe;
        ToePitch = toePitch;
        ToeYaw = toeYaw;
        X = x;
        Y = y;
        Z = z;
        Planted = planted;
        Reached = reached;
    }
}

internal readonly struct Tw7Pose
{
    public readonly float X, Y, Z;               // pelvis from its place in the art's pose
    public readonly float Pitch, Yaw, Roll;      // pelvis, as Unity Euler angles: nose down, right, right side up
    public readonly float WaistRise, WaistSurge; // the torso mount, which follows gently and never tilts
    public readonly float Lean;                  // nose-down lean of the torso shell
    public readonly Tw7Leg Left, Right;

    public Tw7Pose(float x, float y, float z, float pitch, float yaw, float roll, float waistRise, float waistSurge,
        float lean, Tw7Leg left, Tw7Leg right)
    {
        X = x;
        Y = y;
        Z = z;
        Pitch = pitch;
        Yaw = yaw;
        Roll = roll;
        WaistRise = waistRise;
        WaistSurge = waistSurge;
        Lean = lean;
        Left = left;
        Right = right;
    }
}

// One walker's gait state. Feed it the hull's speed and turn rate plus what the hull moved since the last call; it keeps
// the feet and returns the pose. No allocations after construction.
internal sealed class Tw7Walker
{
    private struct Foot
    {
        public float X, Z, Yaw;             // planted spot, or where the swinging foot is now
        public float FromX, FromZ, FromYaw; // where the swing left the ground
        public float U, Span;               // swing progress 0..1 and its length in gait cycles
        public bool Swinging;
    }

    private const float Rad = (float)(Math.PI / 180.0);
    private const float PaceLag = 0.12f, AccelLag = 0.2f, LeanLag = 0.25f; // s
    private const float StartPace = 0.15f, RestPace = 0.05f; // m/s of foot travel
    private const float SettleRate = 0.75f, MaxRate = 2.2f;  // gait cycles per second
    private const float StanceTurn = 50f;                    // deg a planted foot may turn under the hull
    private const float HomeSlack = 0.15f, HomeTurnSlack = 8f;
    private const float Front = 1.85f, Back = -1.55f, Side = 0.35f, Turned = 35f; // where a planted foot must have lifted
    private const float PelvisLean = 0.4f;                   // share of the torso's lean the pelvis takes
    private const float WaistBob = 0.06f;                    // the torso (guns, sight) bobs no more than this

    // Foot speed (m/s) and value, linear between the points. A foot stays down for Duty of a cycle: below half from
    // about 4 m/s on, both feet are then off the ground between steps.
    private static readonly float[] Duty = { 0f, 0.68f, 2f, 0.62f, 3.5f, 0.54f, 4.5f, 0.47f, 6f, 0.38f, 8f, 0.29f, 12.5f, 0.22f, 14f, 0.2f };
    private static readonly float[] StepHeight = { 0f, 0.2f, 2f, 0.3f, 3.5f, 0.45f, 5f, 0.65f, 8f, 0.85f, 12.5f, 1f };
    private static readonly float[] Centre = { 0f, Tw7Rig.RestReach, 2f, 0.42f, 5f, 0.3f, 8f, 0.2f, 12.5f, 0.15f };
    // Rises over the stance leg walking, sinks onto it running.
    private static readonly float[] Bob = { 0f, 0f, 1f, 0.03f, 2f, 0.06f, 3.5f, 0.06f, 4.5f, -0.02f, 6f, -0.08f, 8f, -0.1f, 12.5f, -0.12f };
    private static readonly float[] Sway = { 0f, 0f, 1f, 0.05f, 2f, 0.06f, 5f, 0.03f, 12.5f, 0.02f };
    private static readonly float[] Twist = { 0f, 0f, 2f, 5f, 12.5f, 6f };
    private static readonly float[] Roll = { 0f, 0f, 2f, 3f, 5f, 2f, 12.5f, 1.5f };
    // small: hit boxes and launch points stay where the torso stands, and lean leaves them behind
    private static readonly float[] RunLean = { 0f, 0f, 3.5f, 0.5f, 6f, 2f, 12.5f, 5f, 14f, 5.5f };

    private Foot left, right;
    private float phase, pace, lean, accel, lastSpeed;
    private bool stepping;

    public Tw7Walker() => Reset();

    public float Phase => phase;
    public float Pace => pace; // smoothed foot speed the gait is sized from, m/s
    public bool Stepping => stepping;

    public void Reset()
    {
        left = Home(-1f);
        right = Home(1f);
        pace = lean = accel = lastSpeed = 0f;
        stepping = false;
    }

    // speed: along the nose; yawRate: deg/s, right positive; movedX/Z, turned: what the hull did since the last call, in
    // the vehicle frame of that call; idleSway/idleRise move a standing body.
    public Tw7Pose Step(float dt, float speed, float yawRate, float movedX = 0f, float movedZ = 0f, float turned = 0f,
        float idleSway = 0f, float idleRise = 0f)
    {
        float footSpeed = Math.Abs(speed) + Math.Abs(yawRate) * Rad * Tw7Rig.HalfSpan;
        if (movedX * movedX + movedZ * movedZ > 4f || Math.Abs(turned) > 45f)
        {
            // a jump (spawn, teleport, back inside 1 km, a long frame at speed): the feet start over, the gait carries on
            float tilt = lean;
            Reset();
            pace = footSpeed;
            lastSpeed = speed;
            lean = tilt;
        }
        else
        {
            Carry(ref left, movedX, movedZ, turned);
            Carry(ref right, movedX, movedZ, turned);
        }
        pace += (footSpeed - pace) * Math.Min(dt / PaceLag, 1f);
        accel += (Clamp((speed - lastSpeed) / dt, -8f, 8f) - accel) * Math.Min(dt / AccelLag, 1f);
        lastSpeed = speed;

        float duty = Curve(Duty, pace);
        // cycles per second: under one up to top speed; a fast turn on the spot steps sooner
        float cadence = Math.Max((float)Math.Sqrt(Math.Sqrt(pace)) / 2.14f, Math.Abs(yawRate) * duty / StanceTurn);

        if (!stepping && (pace > StartPace || !AtHome(left, -1f) || !AtHome(right, 1f))) Start(duty, speed);
        if (stepping)
        {
            float rate = cadence;
            if (pace < StartPace) rate = Math.Max(rate, SettleRate);
            rate = Math.Max(rate, Math.Min(Math.Max(Urgency(left, -1f, phase, duty, speed, yawRate),
                Urgency(right, 1f, Frac(phase + 0.5f), duty, speed, yawRate)), MaxRate));
            phase = Frac(phase + rate * dt);
            Move(ref left, -1f, phase, duty, cadence, rate * dt, speed, yawRate);
            Move(ref right, 1f, Frac(phase + 0.5f), duty, cadence, rate * dt, speed, yawRate);
            if (!left.Swinging && !right.Swinging && pace < RestPace && AtHome(left, -1f) && AtHome(right, 1f)) stepping = false;
        }

        // Pelvis: up and down twice a cycle, out over the foot that is down, twisting with the legs.
        float mid = (phase - duty * 0.5f) * 2f * (float)Math.PI;
        float bob = Curve(Bob, pace) * (float)Math.Cos(2f * mid);
        float sway = -Curve(Sway, pace) * (float)Math.Cos(mid);
        float dir = Clamp(speed, -1f, 1f); // full above 1 m/s either way
        float twist = Curve(Twist, pace) * (float)Math.Cos(phase * 2.0 * Math.PI) * dir;
        float roll = -Curve(Roll, pace) * (float)Math.Cos(mid);
        float leanTo = Clamp(Curve(RunLean, pace) * dir + Clamp(1.5f * accel, -6f, 6f), -8f, 9f);
        lean += (leanTo - lean) * Math.Min(dt / LeanLag, 1f);
        float pitch = lean * PelvisLean;

        // the pelvis tilts about the waist, so its top stays under the torso
        Rotate(0f, Tw7Rig.WaistUp, 0f, pitch, twist, roll, out float wx, out float wy, out float wz);
        float px = sway - wx, py = bob + idleRise + Tw7Rig.WaistUp - wy, pz = idleSway - wz;

        float swingHeight = Curve(StepHeight, pace);
        Tw7Leg l = Solve(left, -1f, px, py, pz, pitch, twist, roll, swingHeight);
        Tw7Leg r = Solve(right, 1f, px, py, pz, pitch, twist, roll, swingHeight);
        float waistRise = Clamp(bob, -WaistBob, WaistBob) + idleRise;
        return new Tw7Pose(px, py, pz, pitch, twist, roll, waistRise, idleSway, lean, l, r);
    }

    // The foot of a standing walker: the art's pose.
    private static Foot Home(float side) => new Foot { X = side * Tw7Rig.HalfSpan, Z = Tw7Rig.RestReach };

    private bool AtHome(in Foot f, float side) => !f.Swinging && Math.Abs(f.X - side * Tw7Rig.HalfSpan) < HomeSlack &&
        Math.Abs(f.Z - Curve(Centre, pace)) < HomeSlack && Math.Abs(f.Yaw) < HomeTurnSlack;

    private static void Carry(ref Foot f, float movedX, float movedZ, float turned)
    {
        if (f.Swinging) return;
        float x = f.X - movedX, z = f.Z - movedZ;
        float c = (float)Math.Cos(turned * Rad), s = (float)Math.Sin(turned * Rad);
        f.X = x * c - z * s;
        f.Z = x * s + z * c;
        f.Yaw -= turned;
    }

    // Standing still: the foot that will trail, or that is farther from home, steps off right away.
    private void Start(float duty, float speed)
    {
        float centre = Curve(Centre, pace);
        float offL = Math.Abs(left.Z - centre) + Math.Abs(left.X + Tw7Rig.HalfSpan);
        float offR = Math.Abs(right.Z - centre) + Math.Abs(right.X - Tw7Rig.HalfSpan);
        bool useRight = Math.Abs(speed) > StartPace ? right.Z * speed < left.Z * speed - 0.05f : offR > offL;
        phase = Frac(useRight ? duty + 0.5f : duty);
        if (useRight) Lift(ref right, duty);
        else Lift(ref left, duty);
        stepping = true;
    }

    private static void Lift(ref Foot f, float duty)
    {
        f.Swinging = true;
        f.U = 0f;
        f.Span = Math.Max(1f - duty, 0.3f);
        f.FromX = f.X;
        f.FromZ = f.Z;
        f.FromYaw = f.Yaw;
    }

    // Cycles per second a planted foot needs so that it lifts before the hull carries it out of reach.
    private static float Urgency(in Foot f, float side, float p, float duty, float speed, float yawRate)
    {
        if (f.Swinging || p >= duty) return 0f;
        float omega = yawRate * Rad;
        float vx = -omega * f.Z, vz = omega * f.X - speed; // the planted spot against the hull
        float t = 10f;
        t = Math.Min(t, TimeToEdge(f.Z, vz, Back, Front));
        t = Math.Min(t, TimeToEdge(f.X, vx, side * Tw7Rig.HalfSpan - Side, side * Tw7Rig.HalfSpan + Side));
        t = Math.Min(t, TimeToEdge(f.Yaw, -yawRate, -Turned, Turned));
        return (duty - p) / Math.Max(t, 0.02f);
    }

    private static float TimeToEdge(float at, float velocity, float min, float max) =>
        velocity > 1e-3f ? Math.Max(max - at, 0f) / velocity : velocity < -1e-3f ? Math.Max(at - min, 0f) / -velocity : 10f;

    private static bool Overreached(in Foot f, float side) => f.Z > Front || f.Z < Back ||
        Math.Abs(f.X - side * Tw7Rig.HalfSpan) > Side || Math.Abs(f.Yaw) > Turned;

    private void Move(ref Foot f, float side, float p, float duty, float cadence, float cycles, float speed, float yawRate)
    {
        if (!f.Swinging)
        {
            bool due = p >= duty && p < duty + 0.25f && !(pace < StartPace && AtHome(f, side));
            if (due || Overreached(f, side)) Lift(ref f, duty);
            if (!f.Swinging) return;
        }
        // Lands ahead of its home by half of what the hull covers while it stays down, so it passes under it.
        float stance = duty / Math.Max(cadence, 0.05f);
        float omega = yawRate * Rad, homeX = side * Tw7Rig.HalfSpan, homeZ = Curve(Centre, pace);
        float vz = speed - omega * homeX;
        float toX = Clamp(homeX + omega * homeZ * stance * 0.5f, homeX - Side + 0.05f, homeX + Side - 0.05f);
        float toZ = Clamp(homeZ + vz * stance * 0.5f, Back + 0.1f, Front - 0.1f);
        float toYaw = Clamp(yawRate * stance * 0.5f, -Turned + 5f, Turned - 5f);
        f.U += cycles / f.Span;
        if (f.U >= 1f)
        {
            f.X = toX;
            f.Z = toZ;
            f.Yaw = toYaw;
            f.Swinging = false;
            return;
        }
        float u = f.U, s = u * u * (3f - 2f * u);
        float swing = f.Span / Math.Max(cadence, 0.05f);
        // leaves and meets the ground moving back with it, softened so the leg does not overreach
        float m0 = Clamp(-0.3f * vz * swing, -3.5f, 3.5f), m1 = Clamp(-0.15f * vz * swing, -2f, 2f);
        f.Z = (2f * u * u * u - 3f * u * u + 1f) * f.FromZ + (u * u * u - 2f * u * u + u) * m0 +
              (-2f * u * u * u + 3f * u * u) * toZ + (u * u * u - u * u) * m1;
        f.X = f.FromX + (toX - f.FromX) * s;
        f.Yaw = f.FromYaw + (toYaw - f.FromYaw) * s;
    }

    private static Tw7Leg Solve(in Foot f, float side, float px, float py, float pz, float pitch, float yaw, float roll,
        float swingHeight)
    {
        Rotate(side * Tw7Rig.HalfSpan, 0f, 0f, pitch, yaw, roll, out float hx, out float hy, out float hz);
        hx += px;
        hy += py;
        hz += pz;

        float lift = 0f, toePitch = 0f, tuck = 0f;
        if (f.Swinging)
        {
            float rise = (float)Math.Sin(Math.PI * Math.Pow(f.U, 0.7)), droop = (float)Math.Sin(Math.PI * f.U);
            lift = swingHeight * (f.U < 0.3715f ? rise * rise : rise); // eases off the ground, comes down firmly
            toePitch = -12f * droop * droop;
            tuck = 36f * Math.Max(swingHeight - 0.2f, 0f) * droop * droop; // the heel comes forward so the leg can pass under
        }
        Tw7Leg leg = Reach(f, hx, hy, hz, pitch, yaw, roll, lift, toePitch, tuck);
        if (!f.Swinging || leg.Within) return leg;
        // a leg tucked close under the hip or trailing far behind folds too far: lift only as high as the joints allow
        float low = 0f, high = lift;
        for (int i = 0; i < 7; i++)
        {
            float middle = (low + high) * 0.5f;
            if (Reach(f, hx, hy, hz, pitch, yaw, roll, middle, toePitch, tuck).Within) low = middle;
            else high = middle;
        }
        return Reach(f, hx, hy, hz, pitch, yaw, roll, low, toePitch, tuck);
    }

    // Three segments in the leg's plane: the foot pivot is where the foot is, the rear ankle's height follows from how far
    // the foot is behind or ahead of its hip (heel up behind, down ahead), and hip and knee reach that ankle.
    private static Tw7Leg Reach(in Foot f, float hx, float hy, float hz, float pitch, float yaw, float roll, float lift,
        float toePitch, float tuck)
    {
        float heel = Clamp(20f * (Tw7Rig.RestReach - (f.Z - hz)) + tuck, -18f, 55f);
        float third = Tw7Rig.TarsusRest - heel; // rear ankle to pivot, from straight down, in the vehicle frame
        float x = f.X, y = -Tw7Rig.HipHeight + Tw7Rig.PivotHeight + lift, z = f.Z;

        // into the pelvis frame
        Unrotate(x - hx, y - hy, z - hz, pitch, yaw, roll, out float rx, out float ry, out float rz);
        float splay = (float)Math.Atan2(rx, -ry) / Rad;
        float down = (float)Math.Sqrt(rx * rx + ry * ry);
        float local = third + pitch; // the same foot, seen from the tilted pelvis
        float ax = rz - Tw7Rig.Tarsus * Sin(local), ad = down - Tw7Rig.Tarsus * Cos(local); // rear ankle: ahead, below

        float wanted = (float)Math.Sqrt(ax * ax + ad * ad);
        float d = Clamp(wanted, Tw7Rig.KneeReachMin - 0.01f, Tw7Rig.KneeReachMax + 0.01f);
        float line = (float)Math.Atan2(ax, ad) / Rad;
        float atHip = Acos((Tw7Rig.Thigh * Tw7Rig.Thigh + d * d - Tw7Rig.Shin * Tw7Rig.Shin) / (2f * Tw7Rig.Thigh * d));
        float atKnee = Acos((Tw7Rig.Thigh * Tw7Rig.Thigh + Tw7Rig.Shin * Tw7Rig.Shin - d * d) / (2f * Tw7Rig.Thigh * Tw7Rig.Shin));
        float first = line + atHip, second = first - (180f - atKnee); // the knee points forward

        float hip = first - Tw7Rig.ThighRest;
        float knee = second - first - (Tw7Rig.ShinRest - Tw7Rig.ThighRest);
        float ankle = local - second - (Tw7Rig.TarsusRest - Tw7Rig.ShinRest);
        float toe = toePitch + pitch - local + Tw7Rig.TarsusRest;
        return new Tw7Leg(splay, hip, knee, ankle, toe, toePitch, f.Yaw, x, y, z, !f.Swinging, Math.Abs(wanted - d) < 0.005f);
    }

    // Unity's Euler order: roll about z, then pitch about x, then yaw about y.
    private static void Rotate(float x, float y, float z, float pitch, float yaw, float roll, out float ox, out float oy, out float oz)
    {
        float x1 = x * Cos(roll) - y * Sin(roll), y1 = x * Sin(roll) + y * Cos(roll);
        float y2 = y1 * Cos(pitch) - z * Sin(pitch), z2 = y1 * Sin(pitch) + z * Cos(pitch);
        ox = x1 * Cos(yaw) + z2 * Sin(yaw);
        oy = y2;
        oz = -x1 * Sin(yaw) + z2 * Cos(yaw);
    }

    private static void Unrotate(float x, float y, float z, float pitch, float yaw, float roll, out float ox, out float oy, out float oz)
    {
        float x1 = x * Cos(yaw) - z * Sin(yaw), z1 = x * Sin(yaw) + z * Cos(yaw);
        float y2 = y * Cos(pitch) + z1 * Sin(pitch);
        oz = -y * Sin(pitch) + z1 * Cos(pitch);
        ox = x1 * Cos(roll) + y2 * Sin(roll);
        oy = -x1 * Sin(roll) + y2 * Cos(roll);
    }

    private static float Curve(float[] points, float at)
    {
        if (at <= points[0]) return points[1];
        for (int i = 2; i < points.Length; i += 2)
            if (at < points[i])
                return points[i - 1] + (points[i + 1] - points[i - 1]) * (at - points[i - 2]) / (points[i] - points[i - 2]);
        return points[points.Length - 1];
    }

    private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    private static float Frac(float v) => v - (float)Math.Floor(v);
    private static float Sin(float degrees) => (float)Math.Sin(degrees * Rad);
    private static float Cos(float degrees) => (float)Math.Cos(degrees * Rad);
    private static float Acos(float cosine) => (float)Math.Acos(Clamp(cosine, -1f, 1f)) / Rad;
}
