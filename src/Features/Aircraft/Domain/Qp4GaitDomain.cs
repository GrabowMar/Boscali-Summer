using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// QP-4 Karakurt 4-leg spider tank destroyer procedural IK and diagonal tetrapod/trot gait.
// Frame: Unity vehicle frame (+X right, +Y up, +Z forward, origin at the pelvis rest centre (0, 1.45, 0) above ground).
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

    public const float BodyHeight = 1.45f;    // pelvis rest height above ground (= RideHeightM)
    public const float WaistUp = 0.75f;       // pelvis (1.45) to unmanned wedge turret slew ring (2.20)
    public const float HipX = 1.000f;         // coxa planetary slewing axis lateral offset |x|
    public const float HipZ = 1.060f;         // coxa planetary slewing axis fore/aft offset |z| (Unity +Z = Blender +Y)
    public const float HipY = -0.170f;        // coxa slewing axis relative to pelvis (1.28 - 1.45)
    public const float PivotHeight = 0.340f;  // foot ankle pivot height above ground at rest
    public const float AnkleY = -1.110f;      // foot ankle pivot relative to pelvis (0.340 - 1.450)

    public const float Coxa = 0.520f;         // coxa yaw axis -> femur pitch axis
    public const float Femur = 1.440f;        // femur pitch axis -> knee pitch axis
    public const float Tibia = 1.940f;        // knee pitch axis -> foot ankle pivot

    public const float RestReach = 2.270f;    // horizontal radial distance from coxa yaw axis to foot ankle at rest
    public const float RestAzDeg = 40.0f;     // rest leg azimuth forward/aft of +-X (degrees)
    public const float FemurRestElev = 38.5325f;
    public const float KneeRestRel = -109.7802f;

    // Local delta joint limits from the BSMP rest pose (degrees):
    // Femur abs [-10, +66] -> [-48.5325, +27.4675]; Knee rel [-142, -55] -> [-32.2198, +54.7802].
    public const float YawMin = -24f, YawMax = 24f;
    public const float FemurMin = -48.5325f, FemurMax = 27.4675f;
    public const float KneeMin = -32.2198f, KneeMax = 54.7802f;

    public static readonly float CosAz = (float)Math.Cos(RestAzDeg * (Math.PI / 180.0));
    public static readonly float SinAz = (float)Math.Sin(RestAzDeg * (Math.PI / 180.0));
    public static readonly float KneeReachMin = ComputeKneeReach(KneeRestRel + KneeMin);
    public static readonly float KneeReachMax = ComputeKneeReach(KneeRestRel + KneeMax);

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

    private static float ComputeKneeReach(float kneeRelDeg)
    {
        double interiorRad = (180.0 + kneeRelDeg) * (Math.PI / 180.0);
        double d2 = (double)Femur * Femur + (double)Tibia * Tibia - 2.0 * Femur * Tibia * Math.Cos(interiorRad);
        return (float)Math.Sqrt(Math.Max(d2, 1e-6));
    }
}

internal readonly struct Qp4Leg
{
    public readonly float Yaw;                // coxa local yaw around Vector3.up (deg)
    public readonly float Femur;              // femur local pitch around pitchAxis from rest (deg)
    public readonly float Knee;               // tibia local pitch around pitchAxis from rest (deg)
    public readonly float FootPitch, FootYaw; // anchor grouser-spade pitch (nose up) and heading (right) in vehicle frame
    public readonly float X, Y, Z;            // foot ankle target in vehicle frame
    public readonly bool Planted;
    public readonly bool Reached;

    public bool Within => Reached &&
        Yaw >= Qp4Rig.YawMin && Yaw <= Qp4Rig.YawMax &&
        Femur >= Qp4Rig.FemurMin && Femur <= Qp4Rig.FemurMax &&
        Knee >= Qp4Rig.KneeMin && Knee <= Qp4Rig.KneeMax;

    public Qp4Leg(float yaw, float femur, float knee, float footPitch, float footYaw,
        float x, float y, float z, bool planted, bool reached)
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

// Zero-allocation 4-leg spider gait & analytic 3-DOF IK solver.
// Diagonal pair A = {FL, RR} (phase 0.0), pair B = {FR, RL} (phase 0.5).
internal sealed class Qp4Spider
{
    private struct Foot
    {
        public float X, Z, Yaw;
        public float FromX, FromZ, FromYaw;
        public float U, Span;
        public bool Swinging;
        public bool HoldUntilStance;
    }

    private const float Rad = (float)(Math.PI / 180.0);
    private const float Deg = (float)(180.0 / Math.PI);
    private const float TwoPi = (float)(2.0 * Math.PI);

    private const float PaceLag = 0.10f, AccelLag = 0.18f, TiltLag = 0.20f;
    private const float StartPace = 0.12f, RestPace = 0.045f, StillPace = 2.0f;
    private const float SettleRate = 1.15f, MaxRate = 8.5f;
    private const float MaxStanceTravel = 1.32f; // m per stance window so 68 km/h sprint cadence (~5.6 Hz) resolves dynamic trot suspension
    private const float StanceTurn = 34f;        // deg hull yaw per stance window during spot turns
    private const float HomeSlack = 0.10f, HomeTurnSlack = 5f;

    // Polar workspace guardrails around each coxa yaw axis (leaving margin inside +-24 deg yaw & femur/knee limits).
    private const float StanceYawTan = 0.3739f;  // tan(20.5 deg)
    private const float OverYawTan = 0.4081f;    // tan(22.2 deg)
    private const float LandYawTan = 0.3249f;    // tan(18.0 deg)
    private const float StanceDuMin = 1.54f, StanceDuMax = 2.88f;
    private const float OverDuMin = 1.46f, OverDuMax = 2.95f;
    private const float LandDuMin = 1.64f, LandDuMax = 2.80f;
    private const float LandRhoMax = 2.86f;
    private const float MaxFootTurn = 32f;
    private const float WaistBobMax = 0.032f;

    // Speed-dependent duty factor: 0.72 slow creep -> 0.56 walk/trot -> 0.39 fast 68 km/h (18.89 m/s) sprint.
    private static readonly float[] Duty =
    {
        0f, 0.72f, 1.5f, 0.70f, 4f, 0.63f, 7f, 0.56f, 11f, 0.49f, 15f, 0.43f, 18.9f, 0.39f
    };

    private static readonly float[] StepHeight =
    {
        0f, 0.11f, 2f, 0.16f, 5f, 0.23f, 10f, 0.30f, 15f, 0.35f, 18.9f, 0.38f
    };

    private static readonly float[] Bob =
    {
        0f, 0f, 1.5f, 0.016f, 5f, 0.028f, 10f, 0.034f, 18.9f, 0.040f
    };

    private static readonly float[] PairRoll =
    {
        0f, 0f, 2f, 0.9f, 7f, 1.1f, 18.9f, 0.8f
    };

    private static readonly float[] RunPitch =
    {
        0f, 0f, 4f, 0.4f, 10f, 1.2f, 18.9f, 2.0f
    };

    private Foot fl, fr, rl, rr;
    private float phase, pace, accel, lastSpeed, lastStrafe;
    private float bodyPitch, bodyRoll, idleClock;
    private bool stepping;

    public Qp4Spider() => Reset();

    public float Phase => phase;
    public float Pace => pace;
    public bool Stepping => stepping;

    public void Reset()
    {
        fl = Home(Qp4LegId.FL);
        fr = Home(Qp4LegId.FR);
        rl = Home(Qp4LegId.RL);
        rr = Home(Qp4LegId.RR);
        pace = accel = lastSpeed = lastStrafe = 0f;
        bodyPitch = bodyRoll = 0f;
        stepping = false;
    }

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

    public Qp4Pose Step(float dt, float speed, float yawRate, float movedX = 0f, float movedZ = 0f, float turned = 0f,
        float strafeSpeed = 0f)
    {
        if (!(dt > 0f)) dt = 1f / 60f;
        bool jumped = movedX * movedX + movedZ * movedZ > 4f || Math.Abs(turned) > 45f;
        float lateral = Math.Abs(strafeSpeed) > 1e-4f ? strafeSpeed
            : (!jumped && dt > 1e-4f ? Clamp(movedX / dt, -15f, 15f) : lastStrafe);
        lastStrafe += (lateral - lastStrafe) * Math.Min(dt / PaceLag, 1f);

        const float cornerRadius = 3.72f; // sqrt(2.739^2 + 2.519^2), ankle distance from vehicle root
        float linearSpeed = (float)Math.Sqrt(speed * speed + lastStrafe * lastStrafe);
        float footSpeed = linearSpeed + Math.Abs(yawRate) * Rad * cornerRadius;

        if (jumped)
        {
            float savedPitch = bodyPitch, savedRoll = bodyRoll;
            bool wasStepping = stepping;
            Reset();
            pace = footSpeed;
            lastSpeed = speed;
            lastStrafe = lateral;
            bodyPitch = savedPitch;
            bodyRoll = savedRoll;
            stepping = wasStepping && footSpeed > StartPace;
        }
        else
        {
            Carry(ref fl, movedX, movedZ, turned);
            Carry(ref fr, movedX, movedZ, turned);
            Carry(ref rl, movedX, movedZ, turned);
            Carry(ref rr, movedX, movedZ, turned);
        }

        pace += (footSpeed - pace) * Math.Min(dt / PaceLag, 1f);
        accel += (Clamp((speed - lastSpeed) / dt, -12f, 12f) - accel) * Math.Min(dt / AccelLag, 1f);
        lastSpeed = speed;
        idleClock += dt;

        float duty = Curve(Duty, pace);
        float baseCadence = 0.55f + 0.32f * (float)Math.Sqrt(pace);
        float travelCadence = footSpeed * duty / MaxStanceTravel;
        float turnCadence = Math.Abs(yawRate) * duty / StanceTurn;
        float cadence = Math.Max(baseCadence, Math.Max(travelCadence, turnCadence));

        if (!stepping && (pace > StartPace || !AllAtHome()))
            Start(duty, speed, lastStrafe, yawRate);

        if (stepping)
        {
            float rate = cadence;
            if (pace < StartPace) rate = Math.Max(rate, SettleRate);
            float pA = phase, pB = Frac(phase + 0.5f);
            float urg = Math.Max(
                Math.Max(Urgency(fl, Qp4LegId.FL, pA, duty, speed, lastStrafe, yawRate),
                         Urgency(rr, Qp4LegId.RR, pA, duty, speed, lastStrafe, yawRate)),
                Math.Max(Urgency(fr, Qp4LegId.FR, pB, duty, speed, lastStrafe, yawRate),
                         Urgency(rl, Qp4LegId.RL, pB, duty, speed, lastStrafe, yawRate)));
            rate = Math.Max(rate, Math.Min(urg, MaxRate));

            float cycles = rate * dt;
            phase = Frac(phase + cycles);
            pA = phase;
            pB = Frac(phase + 0.5f);

            MovePair(ref fl, Qp4LegId.FL, ref rr, Qp4LegId.RR, pA, duty, cadence, cycles, speed, lastStrafe, yawRate);
            MovePair(ref fr, Qp4LegId.FR, ref rl, Qp4LegId.RL, pB, duty, cadence, cycles, speed, lastStrafe, yawRate);

            if (!fl.Swinging && !fr.Swinging && !rl.Swinging && !rr.Swinging && pace < RestPace && AllAtHome())
                stepping = false;
        }

        // Subtle 3-axis arachnid breathing & crouch sway when stationary, fading out as the spider moves.
        float idle = 1f - Clamp(pace / StillPace, 0f, 1f);
        float w = idleClock * TwoPi / 3.4f;
        float idleX = idle * 0.014f * (float)Math.Sin(w);
        float idleY = idle * (-0.010f + 0.016f * (float)Math.Sin(w * 1.25f + 1.1f));
        float idleZ = idle * 0.012f * (float)Math.Sin(2f * w + 0.4f);
        float idlePitch = idle * 0.45f * (float)Math.Sin(w * 1.25f + 0.5f);
        float idleYaw = idle * 0.65f * (float)Math.Sin(w + 1.9f);
        float idleRoll = idle * 0.40f * (float)Math.Sin(w + 0.2f);

        // Two bobs per gait cycle (highest at each diagonal tetrapod's mid-stance, dipping at pair handoff).
        float mid = (phase - duty * 0.5f) * TwoPi;
        float bob = (stepping ? Curve(Bob, pace) * (float)Math.Cos(2f * mid) : 0f);
        float dir = Clamp(speed * 0.5f, -1f, 1f);
        float targetPitch = Clamp(Curve(RunPitch, pace) * dir - 0.32f * accel, -4.2f, 4.2f);
        float lateralAccel = speed * (yawRate * Rad);
        float targetRoll = Clamp(0.18f * lateralAccel + 0.025f * yawRate, -3.4f, 3.4f);

        bodyPitch += (targetPitch - bodyPitch) * Math.Min(dt / TiltLag, 1f);
        bodyRoll += (targetRoll - bodyRoll) * Math.Min(dt / TiltLag, 1f);

        float pairTilt = stepping ? Curve(PairRoll, pace) * (float)Math.Cos(mid) : 0f;
        float pitch = bodyPitch + idlePitch;
        float yaw = idleYaw;
        float roll = bodyRoll + pairTilt + idleRoll;

        // Pivot the carapace around its dorsal weapon-sled slew ring (0, WaistUp, 0) so the sled stays flush.
        Rotate(0f, Qp4Rig.WaistUp, 0f, pitch, yaw, roll, out float wx, out float wy, out float wz);
        float waistX = idleX;
        float waistY = Clamp(bob, -WaistBobMax, WaistBobMax) + idleY;
        float waistZ = idleZ;
        float px = waistX - wx;
        float py = bob + idleY + Qp4Rig.WaistUp - wy;
        float pz = waistZ - wz;

        float swingHeight = Curve(StepHeight, pace);
        Qp4Leg legFl = SolveFoot(fl, Qp4LegId.FL, px, py, pz, pitch, yaw, roll, swingHeight);
        Qp4Leg legFr = SolveFoot(fr, Qp4LegId.FR, px, py, pz, pitch, yaw, roll, swingHeight);
        Qp4Leg legRl = SolveFoot(rl, Qp4LegId.RL, px, py, pz, pitch, yaw, roll, swingHeight);
        Qp4Leg legRr = SolveFoot(rr, Qp4LegId.RR, px, py, pz, pitch, yaw, roll, swingHeight);

        return new Qp4Pose(px, py, pz, pitch, yaw, roll, waistX, waistY, waistZ, legFl, legFr, legRl, legRr);
    }

    private static Foot Home(Qp4LegId id)
    {
        Qp4Rig.GetRestFoot(id, out float fx, out _, out float fz);
        return new Foot { X = fx, Z = fz };
    }

    private bool AllAtHome() =>
        AtHome(fl, Qp4LegId.FL) && AtHome(fr, Qp4LegId.FR) && AtHome(rl, Qp4LegId.RL) && AtHome(rr, Qp4LegId.RR);

    private static bool AtHome(in Foot f, Qp4LegId id)
    {
        if (f.Swinging) return false;
        Qp4Rig.GetRestFoot(id, out float hx, out _, out float hz);
        return Math.Abs(f.X - hx) < HomeSlack && Math.Abs(f.Z - hz) < HomeSlack && Math.Abs(f.Yaw) < HomeTurnSlack;
    }

    private static void Carry(ref Foot f, float movedX, float movedZ, float turned)
    {
        if (f.Swinging) return;
        float x = f.X - movedX, z = f.Z - movedZ;
        float c = (float)Math.Cos(turned * Rad), s = (float)Math.Sin(turned * Rad);
        f.X = x * c - z * s;
        f.Z = x * s + z * c;
        f.Yaw -= turned;
    }

    private void Start(float duty, float speed, float strafe, float yawRate)
    {
        // Pick the diagonal pair ({FL, RR} vs {FR, RL}) whose feet are closer to trailing / farther from home.
        float scoreA = TrailScore(fl, Qp4LegId.FL, speed, strafe, yawRate) + TrailScore(rr, Qp4LegId.RR, speed, strafe, yawRate);
        float scoreB = TrailScore(fr, Qp4LegId.FR, speed, strafe, yawRate) + TrailScore(rl, Qp4LegId.RL, speed, strafe, yawRate);
        bool liftB = scoreB > scoreA;
        phase = Frac(liftB ? duty + 0.5f : duty);
        if (liftB)
        {
            if (!AtHome(fr, Qp4LegId.FR) || pace > StartPace) Lift(ref fr, duty);
            if (!AtHome(rl, Qp4LegId.RL) || pace > StartPace) Lift(ref rl, duty);
        }
        else
        {
            if (!AtHome(fl, Qp4LegId.FL) || pace > StartPace) Lift(ref fl, duty);
            if (!AtHome(rr, Qp4LegId.RR) || pace > StartPace) Lift(ref rr, duty);
        }
        stepping = true;
    }

    private static float TrailScore(in Foot f, Qp4LegId id, float speed, float strafe, float yawRate)
    {
        Qp4Rig.GetRestFoot(id, out float hx, out _, out float hz);
        float dx = f.X - hx, dz = f.Z - hz;
        float omega = yawRate * Rad;
        float vx = -strafe - omega * f.Z, vz = omega * f.X - speed;
        return Math.Abs(dx) + Math.Abs(dz) + 0.25f * (dx * vx + dz * vz);
    }

    private static void Lift(ref Foot f, float duty)
    {
        f.Swinging = true;
        f.HoldUntilStance = false;
        f.U = 0f;
        f.Span = Math.Max(1f - duty, 0.24f);
        f.FromX = f.X;
        f.FromZ = f.Z;
        f.FromYaw = f.Yaw;
    }

    // Closed-form time-to-boundary in the leg's polar yaw-cone and radial reach sector.
    private static float Urgency(in Foot f, Qp4LegId id, float p, float duty, float speed, float strafe, float yawRate)
    {
        if (f.Swinging || p >= duty) return 0f;
        Qp4Rig.GetLegFrame(id, out float hx, out _, out float hz, out float ux, out float uz, out float wx, out float wz);
        float dx = f.X - hx, dz = f.Z - hz;
        float du = dx * ux + dz * uz;
        float dw = dx * wx + dz * wz;

        float omega = yawRate * Rad;
        float vx = -strafe - omega * f.Z;
        float vz = omega * f.X - speed;
        float vu = vx * ux + vz * uz;
        float vw = vx * wx + vz * wz;

        float t = 10f;
        t = Math.Min(t, TimeToEdge(du, vu, StanceDuMin, StanceDuMax));
        float ratePos = vw - StanceYawTan * vu;
        if (ratePos > 1e-3f) t = Math.Min(t, Math.Max(StanceYawTan * du - dw, 0f) / ratePos);
        float rateNeg = -vw - StanceYawTan * vu;
        if (rateNeg > 1e-3f) t = Math.Min(t, Math.Max(StanceYawTan * du + dw, 0f) / rateNeg);
        t = Math.Min(t, TimeToEdge(f.Yaw, -yawRate, -MaxFootTurn, MaxFootTurn));
        return (duty - p) / Math.Max(t, 0.015f);
    }

    private static float TimeToEdge(float at, float velocity, float min, float max) =>
        velocity > 1e-3f ? Math.Max(max - at, 0f) / velocity : velocity < -1e-3f ? Math.Max(at - min, 0f) / -velocity : 10f;

    private static bool Overreached(in Foot f, Qp4LegId id)
    {
        Qp4Rig.GetLegFrame(id, out float hx, out _, out float hz, out float ux, out float uz, out float wx, out float wz);
        float dx = f.X - hx, dz = f.Z - hz;
        float du = dx * ux + dz * uz;
        float dw = dx * wx + dz * wz;
        return du < OverDuMin || du > OverDuMax || Math.Abs(dw) > OverYawTan * Math.Max(du, 0.1f) || Math.Abs(f.Yaw) > MaxFootTurn + 3f;
    }

    private void MovePair(ref Foot a, Qp4LegId idA, ref Foot b, Qp4LegId idB, float p, float duty, float cadence,
        float cycles, float speed, float strafe, float yawRate)
    {
        if (p < duty)
        {
            a.HoldUntilStance = false;
            b.HoldUntilStance = false;
        }

        bool scheduledA = false, scheduledB = false;
        if (pace < StartPace)
        {
            if (!a.Swinging && ((p >= duty && !a.HoldUntilStance && !AtHome(a, idA)) || Overreached(a, idA)))
            {
                bool over = Overreached(a, idA);
                Lift(ref a, duty);
                scheduledA = !over && p >= duty;
            }
            if (!b.Swinging && ((p >= duty && !b.HoldUntilStance && !AtHome(b, idB)) || Overreached(b, idB)))
            {
                bool over = Overreached(b, idB);
                Lift(ref b, duty);
                scheduledB = !over && p >= duty;
            }
        }
        else if (!a.Swinging || !b.Swinging)
        {
            bool due = p >= duty && !a.HoldUntilStance && !b.HoldUntilStance;
            bool over = (!a.Swinging && Overreached(a, idA)) || (!b.Swinging && Overreached(b, idB));
            if (due || over)
            {
                if (!a.Swinging) { Lift(ref a, duty); scheduledA = due && !over; }
                if (!b.Swinging) { Lift(ref b, duty); scheduledB = due && !over; }
            }
        }

        if (a.Swinging) AdvanceSwing(ref a, idA, p, duty, cadence, cycles, scheduledA, speed, strafe, yawRate);
        if (b.Swinging) AdvanceSwing(ref b, idB, p, duty, cadence, cycles, scheduledB, speed, strafe, yawRate);
    }

    private static void AdvanceSwing(ref Foot f, Qp4LegId id, float p, float duty, float cadence, float cycles,
        bool scheduledLift, float speed, float strafe, float yawRate)
    {
        TargetLanding(id, duty, cadence, speed, strafe, yawRate, out float toX, out float toZ, out float toYaw);
        float stepCycles = scheduledLift ? Math.Min(Math.Max(p - duty, 0f), cycles) : cycles;
        f.U += stepCycles / f.Span;
        if (f.U >= 1f)
        {
            f.X = toX;
            f.Z = toZ;
            f.Yaw = toYaw;
            f.Swinging = false;
            f.HoldUntilStance = p >= duty;
            return;
        }

        // Smooth polar-cycloidal horizontal swing around the coxa yaw axis so mid-swing never chords inward into FemurMax.
        Qp4Rig.GetLegFrame(id, out float hx, out _, out float hz, out float ux, out float uz, out float wx, out float wz);
        float fromDx = f.FromX - hx, fromDz = f.FromZ - hz;
        float fromDu = fromDx * ux + fromDz * uz, fromDw = fromDx * wx + fromDz * wz;
        float fromRho = (float)Math.Sqrt(Math.Max(fromDu * fromDu + fromDw * fromDw, 1e-8f));
        float fromPsi = (float)Math.Atan2(fromDw, fromDu);

        float toDx = toX - hx, toDz = toZ - hz;
        float toDu = toDx * ux + toDz * uz, toDw = toDx * wx + toDz * wz;
        float toRho = (float)Math.Sqrt(Math.Max(toDu * toDu + toDw * toDw, 1e-8f));
        float toPsi = (float)Math.Atan2(toDw, toDu);

        float u = f.U;
        float s = u - (float)Math.Sin(TwoPi * u) / TwoPi;
        float midSlack = Math.Max(Qp4Rig.RestReach - 0.5f * (fromRho + toRho), 0f);
        float rho = fromRho + (toRho - fromRho) * s + 0.5f * midSlack * (4f * s * (1f - s));
        float psi = fromPsi + (toPsi - fromPsi) * s;
        float curDu = rho * (float)Math.Cos(psi);
        float curDw = rho * (float)Math.Sin(psi);

        f.X = hx + curDu * ux + curDw * wx;
        f.Z = hz + curDu * uz + curDw * wz;
        f.Yaw = f.FromYaw + (toYaw - f.FromYaw) * s;
    }

    private static void TargetLanding(Qp4LegId id, float duty, float cadence, float speed, float strafe, float yawRate,
        out float toX, out float toZ, out float toYaw)
    {
        Qp4Rig.GetLegFrame(id, out float hx, out _, out float hz, out float ux, out float uz, out float wx, out float wz);
        float homeX = hx + Qp4Rig.RestReach * ux;
        float homeZ = hz + Qp4Rig.RestReach * uz;

        float stance = duty / Math.Max(cadence, 0.08f);
        float omega = yawRate * Rad;
        // Lead opposite the planted-foot drift velocity so the foot sweeps evenly across home during stance.
        float leadX = (strafe + omega * homeZ) * stance * 0.5f;
        float leadZ = (speed - omega * homeX) * stance * 0.5f;

        float rawDx = (homeX + leadX) - hx;
        float rawDz = (homeZ + leadZ) - hz;
        float du = Clamp(rawDx * ux + rawDz * uz, LandDuMin, LandDuMax);
        float maxDw = LandYawTan * du;
        float dw = Clamp(rawDx * wx + rawDz * wz, -maxDw, maxDw);
        float rho = (float)Math.Sqrt(du * du + dw * dw);
        if (rho > LandRhoMax)
        {
            float scale = LandRhoMax / rho;
            du *= scale;
            dw *= scale;
        }

        toX = hx + du * ux + dw * wx;
        toZ = hz + du * uz + dw * wz;
        toYaw = Clamp(yawRate * stance * 0.5f, -MaxFootTurn + 4f, MaxFootTurn - 4f);
    }

    private static Qp4Leg SolveFoot(in Foot f, Qp4LegId id, float px, float py, float pz,
        float pitch, float yaw, float roll, float swingHeight)
    {
        float lift = 0f, footPitch = 0f;
        if (f.Swinging)
        {
            // Asymmetric vertical-entry lift: crisp liftoff (apex ~u = 0.41) and steep vertical claw placement at touchdown.
            double arch = Math.Sin(Math.PI * Math.Pow(f.U, 0.78));
            lift = swingHeight * (float)Math.Pow(Math.Max(arch, 0.0), 0.62);
            float droop = (float)Math.Sin(Math.PI * f.U);
            footPitch = -9f * droop * droop;
        }

        Qp4Leg leg = SolveLeg(id, f.X, Qp4Rig.AnkleY + lift, f.Z, px, py, pz, pitch, yaw, roll, footPitch, f.Yaw, !f.Swinging);
        if (!f.Swinging || leg.Within) return leg;

        float low = 0f, high = 1f;
        for (int i = 0; i < 6; i++)
        {
            float mid = (low + high) * 0.5f;
            if (SolveLeg(id, f.X, Qp4Rig.AnkleY + lift * mid, f.Z, px, py, pz, pitch, yaw, roll, footPitch * mid, f.Yaw, false).Within)
                low = mid;
            else
                high = mid;
        }
        return SolveLeg(id, f.X, Qp4Rig.AnkleY + lift * low, f.Z, px, py, pz, pitch, yaw, roll, footPitch * low, f.Yaw, false);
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
}
