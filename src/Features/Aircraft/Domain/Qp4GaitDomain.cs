using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Airframes.Domain;

// QP-4 Karakurt: the rig of its four legs, their analytic IK and the gait that moves them.
// Frame of the rig: Unity vehicle frame (+X right, +Y up, +Z forward, origin at the pelvis rest centre (0, 1.40, 0) above ground).
// BSMP v2 bakes the rest pose into mesh vertices so coxa, femur, tibia and foot all sit at Quaternion.identity at rest:
//   - coxa_<L> rotates around Vector3.up by +Yaw (left-handed: +Yaw turns u0 toward w0 = (+u0.z, 0, -u0.x));
//   - femur_<L> rotates around pitchAxis = Cross(u0, up) = (-u0.z, 0, u0.x) by +Femur (+deg raises knee toward +Y);
//   - tibia_<L> rotates around pitchAxis by +Knee (pitchAxis is invariant under femur.localRotation).

internal enum Qp4LegId : byte
{
    FL = 0,
    FR = 1,
    RL = 2,
    RR = 3,
}

internal static class Qp4Rig
{
    public const int LegCount = 4;

    public const float BodyHeight = 1.40f;    // pelvis rest height above ground (= RideHeightM)
    public const float WaistUp = 0.40f;       // pelvis (1.40) to skeletal RWS slew ring (1.80)
    public const float HipX = 0.640f;         // coxa harmonic yaw axis lateral offset |x|
    public const float HipZ = 0.680f;         // coxa harmonic yaw axis fore/aft offset |z| (Unity +Z = Blender +Y)
    public const float HipY = -0.140f;        // coxa yaw axis relative to pelvis (1.26 - 1.40)
    public const float PivotHeight = 0.240f;  // foot ankle pivot height above ground at rest
    public const float AnkleY = -1.160f;      // foot ankle pivot relative to pelvis (0.240 - 1.400)

    public const float Coxa = 0.380f;         // coxa yaw axis -> femur pitch axis
    public const float Femur = 1.320f;        // femur pitch axis -> knee pitch axis
    public const float Tibia = 1.980f;        // knee pitch axis -> foot ankle pivot

    public const float RestReach = 2.320f;    // horizontal radial distance from coxa yaw axis to foot ankle at rest
    public const float RestAzDeg = 42.5f;     // rest leg azimuth forward/aft of +-X (degrees)
    public const float FemurRestElev = 35.2764f;
    public const float KneeRestRel = -99.4563f;

    // Local delta joint limits from the BSMP rest pose (degrees):
    // Femur abs [-14, +66] -> [-49.2764, +30.7236]; Knee rel [-142, -50] -> [-42.5437, +49.4563].
    public const float YawMin = -24f, YawMax = 24f;
    public const float FemurMin = -49.2764f, FemurMax = 30.7236f;
    public const float KneeMin = -42.5437f, KneeMax = 49.4563f;

    public static readonly float CosAz = (float)Math.Cos(RestAzDeg * (Math.PI / 180.0));
    public static readonly float SinAz = (float)Math.Sin(RestAzDeg * (Math.PI / 180.0));

    public static float SideSign(Qp4LegId id) => ((int)id & 1) == 0 ? -1f : 1f;
    public static float ForeSign(Qp4LegId id) => (int)id < 2 ? 1f : -1f;

    // Per-leg hip origin and orthonormal horizontal basis (u0 radial, w0 = up x u0 = (+u0.z, 0, -u0.x)).
    public static void GetLegFrame(Qp4LegId id, out float hx, out float hy, out float hz,
        out float ux, out float uz, out float wx, out float wz)
    {
        float sx = SideSign(id), fz = ForeSign(id);
        hx = sx * HipX;
        hy = HipY;
        hz = fz * HipZ;
        ux = sx * CosAz;
        uz = fz * SinAz;
        wx = uz;
        wz = -ux;
    }

    public static void GetPitchAxis(Qp4LegId id, out float ax, out float ay, out float az)
    {
        float ux = SideSign(id) * CosAz;
        float uz = ForeSign(id) * SinAz;
        ax = -uz;
        ay = 0f;
        az = ux;
    }

    public static void GetRestFoot(Qp4LegId id, out float fx, out float fy, out float fz)
    {
        GetLegFrame(id, out float hx, out _, out float hz, out float ux, out float uz, out _, out _);
        fx = hx + RestReach * ux;
        fy = AnkleY;
        fz = hz + RestReach * uz;
    }
}


internal readonly struct Qp4Leg
{
    public readonly float Yaw;                // coxa local yaw around Vector3.up (deg)
    public readonly float Femur;              // femur local pitch around pitchAxis from rest (deg)
    public readonly float Knee;               // tibia local pitch around pitchAxis from rest (deg)
    public readonly float FootPitch, FootYaw; // claw pitch (nose up) and heading (right of the hull's), before it leans on the ground
    public readonly float X, Y, Z;            // foot ankle target in vehicle frame
    public readonly Vec3 Ground;              // what the claw leans on: up from the ground there, in the world
    public readonly bool Planted;
    public readonly bool Reached;

    public bool Within => Reached &&
        Yaw >= Qp4Rig.YawMin && Yaw <= Qp4Rig.YawMax &&
        Femur >= Qp4Rig.FemurMin && Femur <= Qp4Rig.FemurMax &&
        Knee >= Qp4Rig.KneeMin && Knee <= Qp4Rig.KneeMax;

    public Qp4Leg(float yaw, float femur, float knee, float footPitch, float footYaw,
        float x, float y, float z, bool planted, bool reached, Vec3 ground = default)
    {
        Yaw = yaw;
        Femur = femur;
        Knee = knee;
        FootPitch = footPitch;
        FootYaw = footYaw;
        X = x;
        Y = y;
        Z = z;
        Planted = planted;
        Reached = reached;
        Ground = ground;
    }
}

internal readonly struct Qp4Pose
{
    public readonly float X, Y, Z;                // pelvis translation from rest in vehicle frame
    public readonly float Pitch, Yaw, Roll;       // pelvis Unity Euler angles (deg)
    public readonly float WaistX, WaistY, WaistZ; // level dorsal turret waist offset
    public readonly Qp4Leg FL, FR, RL, RR;

    public Qp4Pose(float x, float y, float z, float pitch, float yaw, float roll,
        float waistX, float waistY, float waistZ,
        in Qp4Leg fl, in Qp4Leg fr, in Qp4Leg rl, in Qp4Leg rr)
    {
        X = x;
        Y = y;
        Z = z;
        Pitch = pitch;
        Yaw = yaw;
        Roll = roll;
        WaistX = waistX;
        WaistY = waistY;
        WaistZ = waistZ;
        FL = fl;
        FR = fr;
        RL = rl;
        RR = rr;
    }

    public Qp4Leg GetLeg(Qp4LegId id) => id switch
    {
        Qp4LegId.FL => FL,
        Qp4LegId.FR => FR,
        Qp4LegId.RL => RL,
        _ => RR,
    };
}

// The hull in the world: the unit's root, which is the middle of the pelvis at rest, and its axes.
internal readonly struct Qp4Body
{
    public readonly Vec3 At, Right, Up, Ahead;

    public Qp4Body(Vec3 at, Vec3 right, Vec3 up, Vec3 ahead)
    {
        At = at;
        Right = right;
        Up = up;
        Ahead = ahead;
    }

    public float Heading => (float)Math.Atan2(Ahead.X, Ahead.Z); // radians, clockwise from above

    public Vec3 Point(Vec3 local) => At + Right * local.X + Up * local.Y + Ahead * local.Z;

    public Vec3 Local(Vec3 point)
    {
        Vec3 d = point - At;
        return new Vec3(Vec3.Dot(d, Right), Vec3.Dot(d, Up), Vec3.Dot(d, Ahead));
    }

    public Qp4Body Moved(Vec3 by) => new Qp4Body(At + by, Right, Up, Ahead);
}

// The ground over or under a place in the world; false where there is none within reach of a leg.
internal delegate bool Qp4Ground(Vec3 place, out Vec3 point, out Vec3 normal);

// One rule in place of a list of gaits: a foot on the ground does not move, and a foot in the air flies to where the hull will
// need it. That place follows from the speed of the hull at that leg, turning included, so walking, reverse, side steps, pivots
// and curves are one piece of code. Walk, trot and sprint differ in rhythm only and blend with speed. Feet are kept in the
// world, on the ground they were put on: neither slopes, rubble nor a hull that is pushed about can drag them.
internal sealed class Qp4Spider
{
    private sealed class Foot
    {
        public readonly Qp4LegId Id;
        public readonly Vec3 Home, Hip;           // in the hull: where it stands at rest, its coxa's axis
        public readonly Patch Under = new Patch();
        public Vec3 At, Normal = Vec3.Up;         // in the world: the ankle, and the ground the claw leans on
        public Vec3 From, To, ToNormal = Vec3.Up; // of a step; From is in the hull while it is off the ground
        public float Heading, FromHeading, ToHeading, Pitch; // radians; toes down in degrees
        public float Through, Seconds, Lift, Clear, Offset;
        public bool Swinging;

        public Foot(Qp4LegId id)
        {
            Id = id;
            Qp4Rig.GetRestFoot(id, out float x, out float y, out float z);
            Home = new Vec3(x, y, z);
            Qp4Rig.GetLegFrame(id, out x, out y, out z, out _, out _, out _, out _);
            Hip = new Vec3(x, y, z);
        }
    }

    // The ground as last asked for. A place a hand's breadth further on lies on the slope found there, so that a foot in the air
    // costs a ray or two a step and not one a tick.
    private sealed class Patch
    {
        private const float ReuseM = 0.12f, ReuseUpM = 0.5f;

        private Vec3 asked, point, normal;
        private bool known, found;

        public void Forget() => known = false;

        public bool At(Qp4Ground ground, Vec3 place, out float height, out Vec3 slope)
        {
            Vec3 on = place - asked;
            if (!known || on.X * on.X + on.Z * on.Z > ReuseM * ReuseM || Math.Abs(on.Y) > ReuseUpM)
            {
                asked = place;
                known = true;
                found = ground(place, out point, out normal) && normal.Y > 0.2f;
            }
            slope = found ? normal : Vec3.Up;
            height = found ? point.Y - ((place.X - point.X) * normal.X + (place.Z - point.Z) * normal.Z) / normal.Y : 0f;
            return found;
        }
    }

    // Critically damped, and solved exactly: the same at 20 and at 200 frames a second.
    private struct Damped
    {
        public float X;
        private float v;

        public void Follow(float target, float omega, float dt)
        {
            float d = X - target, e = (float)Math.Exp(-omega * dt), c = v + omega * d;
            X = target + (d + c * dt) * e;
            v = (v - omega * c * dt) * e;
        }
    }

    private const float Rad = (float)(Math.PI / 180.0);
    private const float Deg = (float)(180.0 / Math.PI);
    private const float TwoPi = (float)(2.0 * Math.PI);

    private const float TickS = 1f / 120f, LongestS = 0.25f;
    private const float TopSpeed = 21f, TrotSpeed = 3.2f, FullStepSpeed = 3.6f; // m/s: flat out; the walk has become a trot
    private const float StartSpeed = 0.14f, StopSpeed = 0.063f; // m/s at the fastest foot
    private const float WalkDuty = 0.76f, TrotDuty = 0.62f, SprintDuty = 0.24f, LeastDuty = 0.16f; // share of a cycle on the ground
    private const float WalkCadence = 0.75f, TopCadence = 4.8f; // cycles a second; above that the contact gets shorter, not the legs faster
    private const float ExcursionM = 0.55f;                     // how far before and behind its home a foot stands
    private const float ForeStretchM = 0.16f, HindStretchM = 0.06f;
    private const float MostReachM = 3.05f;                     // coxa axis to ankle: a foot left further behind steps at once
    private const float LiftWalkM = 0.22f, LiftSprintM = 0.34f, ToeDeg = 5f;
    private const float StrayM = 0.10f;                         // standing still, a foot further from its home is put right
    private const float HighestM = 0.85f, LowestM = 1.10f;      // over and under the hull's own plane that a leg can still stand
    private const float AloftM = 0.45f, LandedM = 0.15f;        // the hull above its ride height: it has left the ground, it is back
    private const float MostLeanCos = 0.9781f, MostLeanSin = 0.2079f; // 12 degrees
    private const float FallSpeed = 3f, SteadyS = 0.6f;         // m/s; how long without falling or rising before it stands
    private const float JumpM = 4f;                             // a step that no speed explains: it was put somewhere else, or the world moved
    private const float IdleS = 3.4f;                           // a breath
    private const float MostPitchDeg = 4.2f, MostRollDeg = 3.4f; // the weapon sled stays level: more would lift it off the carapace

    private readonly Qp4Ground ground;
    private readonly Foot fl = new Foot(Qp4LegId.FL), fr = new Foot(Qp4LegId.FR), rl = new Foot(Qp4LegId.RL), rr = new Foot(Qp4LegId.RR);
    private readonly Foot[] feet;
    private readonly Patch below = new Patch();
    private float phase, pace, duty = WalkDuty, cadence = WalkCadence, steady, idleClock;
    private bool seen, moving, aloft;
    private Vec3 lastAt, lagging;                               // the hull a step ago; its speed a moment ago, for the lean
    private Damped bob, swayX, swayZ, leanPitch, leanRoll;

    public Qp4Spider(Qp4Ground ground)
    {
        this.ground = ground;
        feet = new[] { fl, fr, rl, rr };
    }

    public float Phase => phase;
    public float Pace => pace;
    public bool Aloft => aloft;
    public bool Stepping => moving || Standing() < feet.Length;

    // From the next step on all four stand where the hull then has them.
    public void Reset() => seen = false;

    // Analytic 3-DOF leg IK for a foot ankle target (fx, fy, fz) in the vehicle frame given the posed pelvis.
    public static Qp4Leg SolveLeg(Qp4LegId id, float fx, float fy, float fz,
        float px, float py, float pz, float pitch, float yaw, float roll,
        float footPitch, float footYaw, bool planted)
    {
        Unrotate(fx - px, fy - py, fz - pz, pitch, yaw, roll, out float lx, out float ly, out float lz);
        Qp4Rig.GetLegFrame(id, out float hx, out float hy, out float hz,
            out float ux, out float uz, out float wx, out float wz);

        float dx = lx - hx, dy = ly - hy, dz = lz - hz;
        float du = dx * ux + dz * uz;
        float dw = dx * wx + dz * wz;
        float rho = (float)Math.Sqrt(Math.Max(du * du + dw * dw, 1e-10f));
        float psiDeg = (float)Math.Atan2(dw, du) * Deg;

        float x = rho - Qp4Rig.Coxa;
        float wanted = (float)Math.Sqrt(x * x + dy * dy);
        float minD = Math.Abs(Qp4Rig.Femur - Qp4Rig.Tibia) + 1e-4f;
        float maxD = Qp4Rig.Femur + Qp4Rig.Tibia - 1e-4f;
        float d = Clamp(wanted, minD, maxD);

        float g = (float)Math.Atan2(dy, x);
        float cosB = Clamp((Qp4Rig.Femur * Qp4Rig.Femur + d * d - Qp4Rig.Tibia * Qp4Rig.Tibia) / (2f * Qp4Rig.Femur * d), -1f, 1f);
        float b = (float)Math.Acos(cosB);
        float e = g + b; // knee-up arachnid arch

        float kx = Qp4Rig.Femur * (float)Math.Cos(e);
        float ky = Qp4Rig.Femur * (float)Math.Sin(e);
        float tau = (float)Math.Atan2(dy - ky, x - kx);

        float elevDeg = e * Deg;
        float kneeRelDeg = (tau - e) * Deg;
        if (kneeRelDeg > 180f) kneeRelDeg -= 360f;
        else if (kneeRelDeg < -180f) kneeRelDeg += 360f;

        float femurDelta = elevDeg - Qp4Rig.FemurRestElev;
        float kneeDelta = kneeRelDeg - Qp4Rig.KneeRestRel;
        bool reached = du > 0.05f && Math.Abs(wanted - d) < 0.005f;
        return new Qp4Leg(psiDeg, femurDelta, kneeDelta, footPitch, footYaw, fx, fy, fz, planted, reached);
    }

    // The hull as it stands now, its speed in the world and how fast it turns (radians a second, clockwise from above).
    public Qp4Pose Step(float dt, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        dt = Clamp(dt, 1e-4f, LongestS);
        if (!seen) Plant(body, velocity);
        Vec3 leap = body.At - (lastAt + velocity * dt);
        if (leap.Length > JumpM + velocity.Length * dt) Carry(leap);
        lastAt = body.At;

        bool wasAloft = aloft;
        aloft = LeftGround(dt, body, velocity);
        if (wasAloft && !aloft) Land();
        int ticks = Math.Max(1, (int)Math.Ceiling(dt / TickS - 1e-3f));
        float h = dt / ticks;
        for (int i = ticks - 1; i >= 0; i--)
        {
            Qp4Body then = body.Moved(velocity * (-h * i)); // where it was at that part of the frame
            if (aloft) Fly(h, then, velocity);
            else Walk(h, then, velocity, yawRate);
        }
        return Pose(dt, body, velocity, yawRate);
    }

    private void Walk(float dt, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        float now = 0f; // the fastest corner sets the pace
        foreach (Foot foot in feet) now = Math.Max(now, SpeedAt(foot, body, velocity, yawRate).Length);
        pace += (now - pace) * (1f - (float)Math.Exp(-9f * dt));
        bool go = now > (moving ? StopSpeed : StartSpeed);
        SetRhythm(Math.Max(pace, now * 0.6f));
        if (go && !moving) StartOff(body, velocity, yawRate);
        moving = go;

        if (moving) phase = Frac(phase + dt * cadence);
        float lift = LiftWalkM + (LiftSprintM - LiftWalkM) * Smooth(pace / TopSpeed);
        foreach (Foot foot in feet)
        {
            if (foot.Swinging)
            {
                Swing(foot, dt, body, velocity, yawRate);
                continue;
            }
            float at = Frac(phase + foot.Offset);
            bool due = moving && at >= duty && at < duty + (1f - duty) * 0.5f;
            bool left = (foot.At - body.Point(foot.Hip)).Length > MostReachM && Standing() > (pace > TrotSpeed ? 0 : 2);
            if (due || left) LiftOff(foot, (1f - duty) / cadence, lift, body, velocity, yawRate);
        }
        if (!moving) Settle(body);
    }

    // Duty, cadence and the order of the legs are smooth functions of the pace, so that there is no change of gear to see.
    // At a walk hind, fore, hind, fore follow a quarter apart; the fore legs then drift by a quarter into diagonal pairs.
    private void SetRhythm(float speed)
    {
        float trot = Smooth(speed / TrotSpeed), fast = Clamp((speed - TrotSpeed) / (TopSpeed - TrotSpeed), 0f, 1f);
        duty = WalkDuty + (TrotDuty - WalkDuty) * trot + (SprintDuty - TrotDuty) * (float)Math.Sqrt(fast);
        // While a foot stands the hull passes over it: that way is speed * duty / cadence. Short steps first, then full ones.
        float travel = 2f * ExcursionM * (0.45f + 0.55f * Smooth(speed / FullStepSpeed));
        cadence = speed * duty / travel;
        if (cadence > TopCadence)
        {
            cadence = TopCadence;
            duty = Math.Max(LeastDuty, travel * TopCadence / speed);
        }
        cadence = Math.Max(cadence, WalkCadence);
        rl.Offset = 0f;
        rr.Offset = 0.5f;
        fl.Offset = 0.25f + 0.25f * trot;
        fr.Offset = 0.75f + 0.25f * trot;
    }

    // The first to lift is the leg that is worst placed for this move.
    private void StartOff(in Qp4Body body, Vec3 velocity, float yawRate)
    {
        Foot first = fl;
        float worst = float.NegativeInfinity;
        foreach (Foot foot in feet)
        {
            float behind = -Vec3.Dot((foot.At - body.Point(foot.Home)).Horizontal, SpeedAt(foot, body, velocity, yawRate).Normalized);
            if (behind <= worst + 1e-3f) continue;
            worst = behind;
            first = foot;
        }
        phase = Frac(duty - first.Offset);
    }

    // Standing still, stray feet are put right, one diagonal pair at a time.
    private void Settle(in Qp4Body body)
    {
        if (Standing() < feet.Length) return;
        Foot worst = null;
        float most = StrayM;
        foreach (Foot foot in feet)
        {
            float off = (foot.At - body.Point(foot.Home)).Horizontal.Length;
            if (off <= most) continue;
            most = off;
            worst = foot;
        }
        if (worst == null) return;
        LiftOff(worst, 0.42f, LiftWalkM * 0.7f, body, Vec3.Zero, 0f);
        Foot mate = feet[3 - (int)worst.Id];
        if ((mate.At - body.Point(mate.Home)).Horizontal.Length > StrayM * 0.6f)
            LiftOff(mate, 0.46f, LiftWalkM * 0.6f, body, Vec3.Zero, 0f);
    }

    private void LiftOff(Foot foot, float seconds, float lift, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        foot.Swinging = true;
        foot.Through = 0f;
        foot.From = foot.At;
        foot.FromHeading = foot.Heading;
        foot.Seconds = Math.Max(seconds, 0.08f);
        foot.Lift = lift;
        foot.Under.Forget();
        Aim(foot, body, velocity, yawRate, 1f);
        Vec3 mid = Vec3.Lerp(foot.From, foot.To, 0.5f); // is there something between here and there to step over?
        foot.Clear = ground(mid, out Vec3 top, out _) && top.Y < Plane(body, mid) + HighestM
            ? Math.Max(0f, top.Y + Qp4Rig.PivotHeight - Math.Max(foot.From.Y, foot.To.Y)) : 0f;
    }

    // The foothold: the leg's home under the hull as it will stand at touchdown, and half of the coming way further on.
    private void Aim(Foot foot, in Qp4Body body, Vec3 velocity, float yawRate, float take)
    {
        float left = (1f - foot.Through) * foot.Seconds, turn = yawRate * left, stand = moving ? duty / cadence : 0f;
        Vec3 lead = Turned(SpeedAt(foot, body, velocity, yawRate), turn) * (stand * 0.5f);
        float far = lead.Length;
        if (far > ExcursionM) lead *= ExcursionM / far;
        Vec3 goal = body.At + velocity.Horizontal * left + Turned(body.Point(Stand(foot)) - body.At, turn) + lead;
        foot.ToHeading = Nearest(body.Heading + turn + yawRate * stand * 0.5f, foot.FromHeading);

        Vec3 to = Vec3.Lerp(foot.To, goal, take);
        float height = Footing(foot, body, to, out Vec3 normal);
        foot.To = new Vec3(to.X, foot.To.Y + (height - foot.To.Y) * take, to.Z);
        foot.ToNormal = Vec3.Lerp(foot.ToNormal, normal, take).Normalized;
    }

    // At a run the fore feet stand further ahead and the hind feet further back: their legs then turn as far one way as the other.
    private Vec3 Stand(Foot foot) =>
        foot.Home + Vec3.Forward * ((foot.Id < Qp4LegId.RL ? ForeStretchM : -HindStretchM) * Smooth(pace / TopSpeed));

    private void Swing(Foot foot, float dt, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        foot.Through += dt / foot.Seconds;
        if (foot.Through >= 1f)
        {
            foot.At = foot.To;
            foot.Normal = foot.ToNormal;
            foot.Heading = foot.ToHeading;
            foot.Pitch = foot.Through = 0f;
            foot.Swinging = false;
            return;
        }
        if (foot.Through < 0.8f) Aim(foot, body, velocity, yawRate, 1f - (float)Math.Exp(-40f * dt)); // put right in flight, fixed before it lands
        float t = foot.Through, rise = foot.To.Y - foot.From.Y;
        Vec3 at = Vec3.Lerp(foot.From, foot.To, t * t * t * (10f - 15f * t + 6f * t * t)); // leaves and arrives at rest
        float level = rise > 0f ? Smooth(t / 0.55f) : Smooth((t - 0.45f) / 0.55f);          // up a step early, down a step late
        float s = (float)Math.Pow(t, 0.82), arc = 16f * s * s * (1f - s) * (1f - s);        // up fast, down softly
        foot.At = new Vec3(at.X, foot.From.Y + rise * level + arc * (foot.Lift + foot.Clear), at.Z);
        foot.Heading = foot.FromHeading + (foot.ToHeading - foot.FromHeading) * Smooth(t / 0.9f);
        foot.Normal = Vec3.Lerp(foot.Normal, foot.ToNormal, Smooth((t - 0.4f) / 0.5f)).Normalized;
        foot.Pitch = ToeDeg * (float)(Math.Sin(Math.PI * Math.Min(1.0, t / 0.55)) - 0.55 * Math.Sin(Math.PI * Math.Max(0.0, (t - 0.55) / 0.45)));
    }

    // Off a crest or a ledge: legs drawn in on the way up, reaching down and ahead on the way down.
    private void Fly(float dt, in Qp4Body body, Vec3 velocity)
    {
        float tuck = Smooth(0.5f + velocity.Y * 0.12f), k = 1f - (float)Math.Exp(-11f * dt);
        Vec3 way = velocity.Horizontal;
        Vec3 ahead = new Vec3(Vec3.Dot(way, body.Right), 0f, Vec3.Dot(way, body.Ahead)).Normalized *
            (ExcursionM * 0.7f * Smooth(way.Length / TopSpeed * 3f) * (1f - tuck));
        moving = false; // the next step begins with the leg that then stands worst
        foreach (Foot foot in feet)
        {
            if (!foot.Swinging || foot.Seconds > 0f)
            {
                foot.Swinging = true;
                foot.Seconds = 0f; // its From is in the hull now
                foot.From = body.Local(foot.At);
            }
            Vec3 goal = foot.Home + ahead +
                new Vec3(-foot.Home.X * 0.10f * tuck, 0.10f + 0.32f * tuck, Qp4Rig.ForeSign(foot.Id) * 0.22f * tuck);
            foot.From = Vec3.Lerp(foot.From, goal, k);
            Vec3 at = body.Point(foot.From);
            if (foot.Under.At(ground, at, out float floor, out _)) at = new Vec3(at.X, Math.Max(at.Y, floor + Qp4Rig.PivotHeight), at.Z);
            foot.At = at;
            foot.Normal = Vec3.Lerp(foot.Normal, body.Up, k).Normalized;
            foot.Heading += (Nearest(body.Heading, foot.Heading) - foot.Heading) * k;
            foot.Pitch += (ToeDeg * 0.8f * tuck - foot.Pitch) * k;
        }
    }

    private void Land()
    {
        foreach (Foot foot in feet)
        {
            foot.Swinging = false;
            foot.Pitch = foot.Through = 0f;
            foot.Under.Forget();
            if (!foot.Under.At(ground, foot.At, out float floor, out Vec3 normal)) continue;
            foot.At = new Vec3(foot.At.X, floor + Qp4Rig.PivotHeight, foot.At.Z);
            foot.Normal = normal;
        }
    }

    // The hull rides at its height over the ground, unless it flew off a crest or was thrown. Where nothing is found that near it
    // falls, or it stands on something these rays do not see, such as a deck, and walks there on its own plane.
    private bool LeftGround(float dt, in Qp4Body body, Vec3 velocity)
    {
        Vec3 under = body.At - body.Up * Qp4Rig.BodyHeight;
        if (below.At(ground, under, out float floor, out _))
        {
            steady = 0f;
            return under.Y - floor > (aloft ? LandedM : AloftM);
        }
        steady = Math.Abs(velocity.Y) > FallSpeed ? 0f : steady + dt;
        return aloft ? steady < SteadyS : velocity.Y < -FallSpeed;
    }

    private void Plant(in Qp4Body body, Vec3 velocity)
    {
        seen = true;
        moving = aloft = false;
        steady = 0f;
        lastAt = body.At;
        lagging = velocity;
        pace = velocity.Horizontal.Length;
        below.Forget();
        foreach (Foot foot in feet)
        {
            foot.Under.Forget();
            Vec3 at = body.Point(foot.Home);
            foot.At = foot.To = new Vec3(at.X, Footing(foot, body, at, out foot.Normal), at.Z);
            foot.Heading = body.Heading;
            foot.Pitch = foot.Through = 0f;
            foot.Swinging = false;
        }
    }

    private void Carry(Vec3 by)
    {
        below.Forget();
        foreach (Foot foot in feet)
        {
            foot.Under.Forget();
            foot.At += by;
            foot.To += by;
            if (foot.Seconds > 0f || !foot.Swinging) foot.From += by;
        }
        lastAt += by;
    }

    // How high the ankle stands on the ground at a place, as far as the leg reaches; on the hull's own plane where there is none.
    private float Footing(Foot foot, in Qp4Body body, Vec3 place, out Vec3 normal)
    {
        float plane = Plane(body, place);
        bool found = foot.Under.At(ground, new Vec3(place.X, plane, place.Z), out float floor, out normal);
        float height = floor + Qp4Rig.PivotHeight;
        if (found && height < plane + HighestM && height > plane - LowestM) return height;
        normal = body.Up;
        return found && height <= plane - LowestM ? plane - LowestM : plane;
    }

    // The plane its four ankles stand on at rest.
    private static float Plane(in Qp4Body body, Vec3 at)
    {
        Vec3 off = at - body.Point(new Vec3(0f, Qp4Rig.AnkleY, 0f));
        return at.Y - off.Y - (off.X * body.Up.X + off.Z * body.Up.Z) / Math.Max(body.Up.Y, 0.3f);
    }

    private static Vec3 SpeedAt(Foot foot, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        Vec3 arm = body.Point(foot.Home) - body.At;
        return new Vec3(velocity.X + yawRate * arm.Z, 0f, velocity.Z - yawRate * arm.X);
    }

    private int Standing()
    {
        int count = 0;
        foreach (Foot foot in feet) if (!foot.Swinging) count++;
        return count;
    }

    private Qp4Pose Pose(float dt, in Qp4Body body, Vec3 velocity, float yawRate)
    {
        // A body's speed changes in physics steps, not in frames: hence against a copy that lags, not against the last frame.
        Vec3 push = (velocity - lagging) * 8f;
        lagging += (velocity - lagging) * (1f - (float)Math.Exp(-8f * dt));
        float ahead = Clamp(Vec3.Dot(push, body.Ahead), -12f, 12f), side = Clamp(Vec3.Dot(push, body.Right), -12f, 12f);
        float corner = Clamp(yawRate * Vec3.Dot(velocity, body.Ahead), -12f, 12f);
        float share = Smooth(pace / TopSpeed), beat = moving ? 1f : 0f;

        // Its weight goes over the feet that carry it: plain at a walk, gone at a run.
        Vec3 centre = Vec3.Zero;
        int down = 0;
        foreach (Foot foot in feet)
        {
            if (foot.Swinging) continue;
            centre += body.Local(foot.At);
            down++;
        }
        float slow = down > 0 && down < feet.Length ? (1f - Smooth(pace / (TrotSpeed * 1.5f))) * 0.10f * beat / down : 0f;
        swayX.Follow(centre.X * slow, 7f, dt);
        swayZ.Follow(centre.Z * slow, 7f, dt);
        float wave = -(float)Math.Cos(2f * TwoPi * (phase - duty * 0.5f)); // two bounces a cycle, lowest while a pair carries it
        bob.Follow(beat * wave * (0.012f + 0.033f * share) - 0.05f * share, 22f, dt);
        leanPitch.Follow(aloft ? 0f : Clamp(ahead * 0.55f, -MostPitchDeg, MostPitchDeg), 9f, dt); // leans into the push, sits back to brake
        leanRoll.Follow(aloft ? 0f : Clamp(-side * 0.35f - corner * 0.30f, -MostRollDeg, MostRollDeg), 7f, dt);

        // Standing still it breathes.
        idleClock = (idleClock + dt) % (IdleS * 4f);
        float idle = 1f - Clamp(pace / 2f, 0f, 1f), w = idleClock * TwoPi / IdleS;
        float waistX = swayX.X + idle * 0.014f * (float)Math.Sin(w);
        float waistY = bob.X + idle * (-0.010f + 0.016f * (float)Math.Sin(w * 1.25f + 1.1f));
        float waistZ = swayZ.X + idle * 0.012f * (float)Math.Sin(2f * w + 0.4f);
        float pitch = leanPitch.X + idle * 0.45f * (float)Math.Sin(w * 1.25f + 0.5f);
        float yaw = idle * 0.65f * (float)Math.Sin(w + 1.9f);
        float roll = leanRoll.X + idle * 0.40f * (float)Math.Sin(w + 0.2f);

        // The carapace tips about the ring of its weapon sled (0, WaistUp, 0), so that the sled stays flush.
        Rotate(0f, Qp4Rig.WaistUp, 0f, pitch, yaw, roll, out float wx, out float wy, out float wz);
        float px = waistX - wx, py = waistY + Qp4Rig.WaistUp - wy, pz = waistZ - wz;
        return new Qp4Pose(px, py, pz, pitch, yaw, roll, waistX, waistY, waistZ,
            Leg(fl, body, px, py, pz, pitch, yaw, roll), Leg(fr, body, px, py, pz, pitch, yaw, roll),
            Leg(rl, body, px, py, pz, pitch, yaw, roll), Leg(rr, body, px, py, pz, pitch, yaw, roll));
    }

    // A place that the joints do not reach is left by the claw, never by a joint past its stop.
    private static Qp4Leg Leg(Foot foot, in Qp4Body body, float px, float py, float pz, float pitch, float yaw, float roll)
    {
        Vec3 at = body.Local(foot.At);
        float heading = (float)Math.IEEERemainder(foot.Heading - body.Heading, TwoPi) * Deg;
        Qp4Leg leg = SolveLeg(foot.Id, at.X, at.Y, at.Z, px, py, pz, pitch, yaw, roll, -foot.Pitch, heading, !foot.Swinging);
        return new Qp4Leg(Clamp(leg.Yaw, Qp4Rig.YawMin, Qp4Rig.YawMax),
            Clamp(leg.Femur, Qp4Rig.FemurMin, Qp4Rig.FemurMax), Clamp(leg.Knee, Qp4Rig.KneeMin, Qp4Rig.KneeMax),
            leg.FootPitch, leg.FootYaw, leg.X, leg.Y, leg.Z, leg.Planted, leg.Within, Leant(foot.Normal, body.Up));
    }

    // The fork of the ankle lets a claw lean so far out of the hull's upright and no further.
    private static Vec3 Leant(Vec3 normal, Vec3 up)
    {
        float along = Vec3.Dot(normal, up);
        return along >= MostLeanCos ? normal : up * MostLeanCos + (normal - up * along).Normalized * MostLeanSin;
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

    // About the vertical, clockwise from above.
    private static Vec3 Turned(Vec3 v, float radians)
    {
        float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
        return new Vec3(v.X * c + v.Z * s, v.Y, v.Z * c - v.X * s);
    }

    private static float Nearest(float angle, float to) => to + (float)Math.IEEERemainder(angle - to, TwoPi);
    private static float Smooth(float t) { t = Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }
    private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    private static float Frac(float v) => v - (float)Math.Floor(v);
    private static float Sin(float degrees) => (float)Math.Sin(degrees * Rad);
    private static float Cos(float degrees) => (float)Math.Cos(degrees * Rad);
}
