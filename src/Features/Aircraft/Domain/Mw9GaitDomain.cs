using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// MW-9 Zubr procedural biped gait. Lengths in metres in the vehicle frame (x right, y up, z forward, origin at the hip
// centre of the art's rest pose = the vehicle root); angles in degrees, joint angles positive toward the nose.
//
// Walk, fast walk and run differ in duty factor, forward landing lead and foot clearance; cadence stays under two steps
// per second per leg even at 52 km/h (14.44 m/s) while stride length scales up. Planted feet are carried backward in
// the vehicle frame by the hull's own motion so they stay locked to the ground without world-space slip.

internal static class Mw9Rig
{
    public const float HipHeight = 3.20f;    // hip joints above the ground at rest (= RideHeightM)
    public const float HalfSpan = 1.08f;     // legs stand in the planes x = -+HalfSpan
    public const float Thigh = 1.2801f, Shin = 0.9209f, Tarsus = 1.2386f; // hip-knee, knee-hock, hock-toe pivot
    public const float PivotHeight = 0.515f; // toe ankle pivot above the sole
    public const float RestReach = 0.480f;   // toe pivot ahead of its hip in the art's rest pose
    public const float WaistUp = 0.750f;     // pelvis (3.20) to casemate turret slew mount (3.95)
    public const float ThighRest = 37.54f, ShinRest = -55.62f, TarsusRest = 21.80f; // from straight down

    // Mechanical & armour clearance limits (degrees from rest pose).
    public const float HipMin = -48f, HipMax = 52f, KneeMin = -28f, KneeMax = 48f;
    public const float AnkleMin = -48f, AnkleMax = 32f, ToeMin = -28f, ToeMax = 60f;

    // Exact hip-to-hock reach at KneeMin and KneeMax via Law of Cosines on Thigh and Shin.
    public static readonly float KneeReachMin = ComputeKneeReach(KneeMin);
    public static readonly float KneeReachMax = ComputeKneeReach(KneeMax);

    private static float ComputeKneeReach(float kneeDeltaDeg)
    {
        double interiorRad = (180.0 + (ShinRest - ThighRest) + kneeDeltaDeg) * (Math.PI / 180.0);
        double d2 = (double)Thigh * Thigh + (double)Shin * Shin - 2.0 * Thigh * Shin * Math.Cos(interiorRad);
        return (float)Math.Sqrt(Math.Max(d2, 1e-6));
    }
}

internal readonly struct Mw9Leg
{
    public readonly float Splay;              // thigh leaning out toward +x
    public readonly float Hip, Knee, Ankle;   // from the art's rest pose
    public readonly float Toe;                // toe skid against the lower leg, from rest
    public readonly float ToePitch, ToeYaw;   // toe skid in the vehicle frame: nose up, heading to the right
    public readonly float X, Y, Z;            // toe pivot in the vehicle frame
    public readonly bool Planted;
    public readonly bool Reached;             // false when target exceeds knee reach envelope

    public bool Within => Reached && Hip >= Mw9Rig.HipMin && Hip <= Mw9Rig.HipMax && Knee >= Mw9Rig.KneeMin &&
        Knee <= Mw9Rig.KneeMax && Ankle >= Mw9Rig.AnkleMin && Ankle <= Mw9Rig.AnkleMax && Toe >= Mw9Rig.ToeMin &&
        Toe <= Mw9Rig.ToeMax;

    public Mw9Leg(float splay, float hip, float knee, float ankle, float toe, float toePitch, float toeYaw, float x, float y,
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

internal readonly struct Mw9Pose
{
    public readonly float X, Y, Z;               // pelvis offset from its rest position
    public readonly float Pitch, Yaw, Roll;      // pelvis Unity Euler angles: nose down, right, right side up
    public readonly float WaistRise, WaistSurge; // stabilized casemate mount offset (never tilts)
    public readonly float Lean;                  // nose-down lean of the casemate head-torso shell
    public readonly Mw9Leg Left, Right;

    public Mw9Pose(float x, float y, float z, float pitch, float yaw, float roll, float waistRise, float waistSurge,
        float lean, Mw9Leg left, Mw9Leg right)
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

// How far the ground under a foot lies over the hull's own plane, along the hull's up; x and z in the vehicle frame.
internal delegate float Mw9Ground(bool right, float x, float z, bool stands);

// One MW-9 Zubr walker's gait state. Zero heap allocations after construction.
internal sealed class Mw9Walker
{
    private struct Foot
    {
        public float X, Z, Yaw;             // planted spot, or current swinging foot spot
        public float FromX, FromZ, FromYaw; // liftoff spot
        public float U, Span;               // swing progress 0..1 and duration in gait cycles
        public bool Swinging;
        public bool HoldUntilStance;
    }

    private const float Rad = (float)(Math.PI / 180.0);
    private const float PaceLag = 0.12f, AccelLag = 0.2f, LeanLag = 0.25f; // s
    private const float StartPace = 0.15f, RestPace = 0.05f; // m/s of foot travel
    private const float SettleRate = 0.78f, MaxRate = 2.4f;  // gait cycles per second
    private const float StanceTurn = 48f;                    // deg a planted foot may turn under the hull
    private const float HomeSlack = 0.14f, HomeTurnSlack = 7.5f;
    private const float Front = 1.66f, Back = -1.32f, Side = 0.32f, Turned = 33f;
    private const float PelvisLean = 0.38f;
    private const float WaistBob = 0.055f;

    private static readonly float[] Duty = { 0f, 0.68f, 2f, 0.62f, 3.5f, 0.54f, 4.5f, 0.47f, 6f, 0.37f, 8f, 0.28f, 12.5f, 0.20f, 14.5f, 0.18f };
    private static readonly float[] StepHeight = { 0f, 0.18f, 2f, 0.27f, 3.5f, 0.41f, 5f, 0.58f, 8f, 0.76f, 13f, 0.88f };
    private static readonly float[] Centre = { 0f, Mw9Rig.RestReach, 2f, 0.39f, 5f, 0.28f, 8f, 0.20f, 13f, 0.16f };
    private static readonly float[] Bob = { 0f, 0f, 1f, 0.028f, 2f, 0.055f, 3.5f, 0.055f, 4.5f, -0.02f, 6f, -0.07f, 8f, -0.09f, 13f, -0.105f };
    private static readonly float[] Sway = { 0f, 0f, 1f, 0.045f, 2f, 0.055f, 5f, 0.028f, 13f, 0.018f };
    private static readonly float[] Twist = { 0f, 0f, 2f, 4.5f, 13f, 5.5f };
    private static readonly float[] Roll = { 0f, 0f, 2f, 2.8f, 5f, 1.9f, 13f, 1.4f };
    private static readonly float[] RunLean = { 0f, 0f, 3.5f, 0.5f, 6f, 2f, 12.5f, 4.6f, 14.5f, 5.0f };

    private readonly Mw9Ground ground;
    private Foot left, right;
    private float phase, pace, lean, accel, lastSpeed;
    private bool stepping;

    public Mw9Walker(Mw9Ground ground = null)
    {
        this.ground = ground;
        Reset();
    }

    public float Phase => phase;
    public float Pace => pace;
    public bool Stepping => stepping;

    public void Reset()
    {
        left = Home(-1f);
        right = Home(1f);
        pace = lean = accel = lastSpeed = 0f;
        stepping = false;
    }

    public Mw9Pose Step(float dt, float speed, float yawRate, float movedX = 0f, float movedZ = 0f, float turned = 0f,
        float idleSway = 0f, float idleRise = 0f)
    {
        if (!(dt > 0f)) dt = 1f / 60f;
        float footSpeed = Math.Abs(speed) + Math.Abs(yawRate) * Rad * Mw9Rig.HalfSpan;
        if (movedX * movedX + movedZ * movedZ > 4f || Math.Abs(turned) > 45f)
        {
            float tilt = lean;
            bool wasStepping = stepping;
            Reset();
            pace = footSpeed;
            lastSpeed = speed;
            lean = tilt;
            stepping = wasStepping && footSpeed > StartPace;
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
        float cadence = Math.Max((float)Math.Sqrt(Math.Sqrt(pace)) / 2.06f, Math.Abs(yawRate) * duty / StanceTurn);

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

        float mid = (phase - duty * 0.5f) * 2f * (float)Math.PI;
        float bob = Curve(Bob, pace) * (float)Math.Cos(2f * mid);
        float sway = -Curve(Sway, pace) * (float)Math.Cos(mid);
        float dir = Clamp(speed, -1f, 1f);
        float twist = Curve(Twist, pace) * (float)Math.Cos(phase * 2.0 * Math.PI) * dir;
        float roll = -Curve(Roll, pace) * (float)Math.Cos(mid);
        float leanTo = Clamp(Curve(RunLean, pace) * dir + Clamp(1.4f * accel, -5.5f, 5.5f), -7.5f, 8.5f);
        lean += (leanTo - lean) * Math.Min(dt / LeanLag, 1f);
        float pitch = lean * PelvisLean;

        // Pelvis tilts about the waist mount so the top of the pelvis stays centred beneath the casemate turret.
        Rotate(0f, Mw9Rig.WaistUp, 0f, pitch, twist, roll, out float wx, out float wy, out float wz);
        float px = sway - wx, py = bob + idleRise + Mw9Rig.WaistUp - wy, pz = idleSway - wz;

        float swingHeight = Curve(StepHeight, pace);
        Mw9Leg l = Solve(left, -1f, px, py, pz, pitch, twist, roll, swingHeight);
        Mw9Leg r = Solve(right, 1f, px, py, pz, pitch, twist, roll, swingHeight);
        float waistRise = Clamp(bob, -WaistBob, WaistBob) + idleRise;
        return new Mw9Pose(px, py, pz, pitch, twist, roll, waistRise, idleSway, lean, l, r);
    }

    private static Foot Home(float side) => new Foot { X = side * Mw9Rig.HalfSpan, Z = Mw9Rig.RestReach };

    private bool AtHome(in Foot f, float side) => !f.Swinging && Math.Abs(f.X - side * Mw9Rig.HalfSpan) < HomeSlack &&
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

    private void Start(float duty, float speed)
    {
        float centre = Curve(Centre, pace);
        float offL = Math.Abs(left.Z - centre) + Math.Abs(left.X + Mw9Rig.HalfSpan);
        float offR = Math.Abs(right.Z - centre) + Math.Abs(right.X - Mw9Rig.HalfSpan);
        bool useRight = Math.Abs(speed) > StartPace ? right.Z * speed < left.Z * speed - 0.05f : offR > offL;
        phase = Frac(useRight ? duty + 0.5f : duty);
        if (useRight) Lift(ref right, duty);
        else Lift(ref left, duty);
        stepping = true;
    }

    private static void Lift(ref Foot f, float duty)
    {
        f.Swinging = true;
        f.HoldUntilStance = false;
        f.U = 0f;
        f.Span = Math.Max(1f - duty, 0.28f);
        f.FromX = f.X;
        f.FromZ = f.Z;
        f.FromYaw = f.Yaw;
    }

    private static float Urgency(in Foot f, float side, float p, float duty, float speed, float yawRate)
    {
        if (f.Swinging || p >= duty) return 0f;
        float omega = yawRate * Rad;
        float vx = -omega * f.Z, vz = omega * f.X - speed;
        float t = 10f;
        t = Math.Min(t, TimeToEdge(f.Z, vz, Back, Front));
        t = Math.Min(t, TimeToEdge(f.X, vx, side * Mw9Rig.HalfSpan - Side, side * Mw9Rig.HalfSpan + Side));
        t = Math.Min(t, TimeToEdge(f.Yaw, -yawRate, -Turned, Turned));
        return (duty - p) / Math.Max(t, 0.02f);
    }

    private static float TimeToEdge(float at, float velocity, float min, float max) =>
        velocity > 1e-3f ? Math.Max(max - at, 0f) / velocity : velocity < -1e-3f ? Math.Max(at - min, 0f) / -velocity : 10f;

    private static bool Overreached(in Foot f, float side) => f.Z > Front || f.Z < Back ||
        Math.Abs(f.X - side * Mw9Rig.HalfSpan) > Side || Math.Abs(f.Yaw) > Turned;

    private void Move(ref Foot f, float side, float p, float duty, float cadence, float cycles, float speed, float yawRate)
    {
        if (p < duty) f.HoldUntilStance = false;
        if (!f.Swinging)
        {
            bool due = p >= duty && !f.HoldUntilStance && !(pace < StartPace && AtHome(f, side));
            if (due || Overreached(f, side)) Lift(ref f, duty);
            if (!f.Swinging) return;
        }
        float stance = duty / Math.Max(cadence, 0.05f);
        float omega = yawRate * Rad, homeX = side * Mw9Rig.HalfSpan, homeZ = Curve(Centre, pace);
        float vz = speed - omega * homeX;
        float toX = Clamp(homeX + omega * homeZ * stance * 0.5f, homeX - Side + 0.05f, homeX + Side - 0.05f);
        float toZ = Clamp(homeZ + vz * stance * 0.5f, Back + 0.08f, Front - 0.08f);
        float toYaw = Clamp(yawRate * stance * 0.5f, -Turned + 5f, Turned - 5f);
        f.U += cycles / f.Span;
        if (f.U >= 1f)
        {
            f.X = toX;
            f.Z = toZ;
            f.Yaw = toYaw;
            f.Swinging = false;
            f.HoldUntilStance = p >= duty;
            return;
        }
        float u = f.U, s = u * u * (3f - 2f * u);
        float swing = f.Span / Math.Max(cadence, 0.05f);
        float m0 = Clamp(-0.28f * vz * swing, -3.1f, 3.1f), m1 = Clamp(-0.14f * vz * swing, -1.8f, 1.8f);
        f.Z = (2f * u * u * u - 3f * u * u + 1f) * f.FromZ + (u * u * u - 2f * u * u + u) * m0 +
              (-2f * u * u * u + 3f * u * u) * toZ + (u * u * u - u * u) * m1;
        f.X = f.FromX + (toX - f.FromX) * s;
        f.Yaw = f.FromYaw + (toYaw - f.FromYaw) * s;
    }

    private Mw9Leg Solve(in Foot f, float side, float px, float py, float pz, float pitch, float yaw, float roll,
        float swingHeight)
    {
        float under = ground != null ? ground(side > 0f, f.X, f.Z, !f.Swinging) : 0f;
        Rotate(side * Mw9Rig.HalfSpan, 0f, 0f, pitch, yaw, roll, out float hx, out float hy, out float hz);
        hx += px;
        hy += py;
        hz += pz;

        float lift = 0f, toePitch = 0f, tuck = 0f;
        if (f.Swinging)
        {
            float rise = (float)Math.Sin(Math.PI * Math.Pow(f.U, 0.7)), droop = (float)Math.Sin(Math.PI * f.U);
            lift = swingHeight * (f.U < 0.3715f ? rise * rise : rise);
            toePitch = -11f * droop * droop;
            tuck = 32f * Math.Max(swingHeight - 0.18f, 0f) * droop * droop;
        }
        Mw9Leg leg = Reach(f, hx, hy, hz, pitch, yaw, roll, under + lift, toePitch, tuck);
        if (leg.Within) return leg;
        // What its joints do not allow a leg goes without: first height over the ground, then its way to it.
        if (f.Swinging)
        {
            float low = 0f, high = 1f;
            for (int i = 0; i < 7; i++)
            {
                float mid = (low + high) * 0.5f;
                if (Reach(f, hx, hy, hz, pitch, yaw, roll, under + lift * mid, toePitch * mid, tuck * mid).Within) low = mid;
                else high = mid;
            }
            leg = Reach(f, hx, hy, hz, pitch, yaw, roll, under + lift * low, toePitch * low, tuck * low);
            if (leg.Within) return leg;
        }
        float near = 0f, far = 1f;
        for (int i = 0; i < 7; i++)
        {
            float mid = (near + far) * 0.5f;
            if (Reach(f, hx, hy, hz, pitch, yaw, roll, under * mid, 0f, 0f).Within) near = mid;
            else far = mid;
        }
        return Reach(f, hx, hy, hz, pitch, yaw, roll, under * near, 0f, 0f);
    }

    private static Mw9Leg Reach(in Foot f, float hx, float hy, float hz, float pitch, float yaw, float roll, float lift,
        float toePitch, float tuck)
    {
        float heel = Clamp(19f * (Mw9Rig.RestReach - (f.Z - hz)) + tuck, -15f, 48f);
        float third = Mw9Rig.TarsusRest - heel;
        float x = f.X, y = -Mw9Rig.HipHeight + Mw9Rig.PivotHeight + lift, z = f.Z;

        Unrotate(x - hx, y - hy, z - hz, pitch, yaw, roll, out float rx, out float ry, out float rz);
        float splay = (float)Math.Atan2(rx, -ry) / Rad;
        float down = (float)Math.Sqrt(rx * rx + ry * ry);
        float local = third + pitch;
        float ax = rz - Mw9Rig.Tarsus * Sin(local), ad = down - Mw9Rig.Tarsus * Cos(local);

        float wanted = (float)Math.Sqrt(ax * ax + ad * ad);
        float d = Clamp(wanted, Mw9Rig.KneeReachMin - 0.01f, Mw9Rig.KneeReachMax + 0.01f);
        float line = (float)Math.Atan2(ax, ad) / Rad;
        float atHip = Acos((Mw9Rig.Thigh * Mw9Rig.Thigh + d * d - Mw9Rig.Shin * Mw9Rig.Shin) / (2f * Mw9Rig.Thigh * d));
        float atKnee = Acos((Mw9Rig.Thigh * Mw9Rig.Thigh + Mw9Rig.Shin * Mw9Rig.Shin - d * d) / (2f * Mw9Rig.Thigh * Mw9Rig.Shin));
        float first = line + atHip, second = first - (180f - atKnee);

        float hip = first - Mw9Rig.ThighRest;
        float knee = second - first - (Mw9Rig.ShinRest - Mw9Rig.ThighRest);
        float ankle = local - second - (Mw9Rig.TarsusRest - Mw9Rig.ShinRest);
        float toe = toePitch + pitch - local + Mw9Rig.TarsusRest;
        return new Mw9Leg(splay, hip, knee, ankle, toe, toePitch, f.Yaw, x, y, z, !f.Swinging, Math.Abs(wanted - d) < 0.005f);
    }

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
