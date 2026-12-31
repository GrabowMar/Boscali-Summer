using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Airframes.Domain;

// EX-3 Rys v7: pivots and joint limits of assets/ex3.bsmp, from vehicles/ex3/tools/build_ex3.py (SPEC.md).
// Blender (+X right, +Y forward, +Z up, soles z = 0) is Unity root (x, z - 2.050, y). Lengths in metres, angles in degrees,
// joint angles from the art's rest pose and positive toward the nose.
internal static class Ex3Rig
{
    public const float RideHeight = 2.050f;
    public const float LegInnerXMin = 0.300f;      // the suspension ray's tunnel: 2x RayClear
    public const float PelvisToTurretY = 0.330f;
    public const float SoleXMin = 0.480f, SoleXMax = 1.000f, SoleLengthFwd = 0.660f, SoleLengthAft = -0.340f;

    // Right side, Unity root frame; the left negates x.
    public static readonly float[] Turret = { 0f, 0.330f, 0f };
    public static readonly float[] Cockpit = { 0f, 1.070f, 0.270f };
    public static readonly float[] Sensor = { -0.428f, 1.678f, -0.047f };
    public static readonly float[] Arm = { 0.800f, 1.150f, 0f };
    public static readonly float[] Gun = { 1.035f, 0.535f, -0.020f };         // the elbow; forearm_L is its mirror image
    public static readonly float[] Muzzle0 = { 1.075f, 0.500f, 1.950f };
    public static readonly float[] Launcher = { 0.495f, 1.650f, -0.420f };
    public static readonly float[] Thruster = { 0.400f, 0.880f, -0.320f };
    public static readonly float[] Thigh = { 0.580f, 0f, 0.016f };
    public static readonly float[] Shin = { 0.640f, -0.702f, 0.430f };
    public static readonly float[] Foot = { 0.670f, -1.168f, -0.111f };
    public static readonly float[] Toe = { 0.740f, -1.730f, 0.110f };
    public static readonly float[] HeelJet = { 0.670f, -1.360f, -0.150f };    // on the foot

    // Where the jets blow, in the root frame at rest; a nozzle leans by at most GimbalDeg before it meets its nacelle.
    public static readonly float[] JetAxis = { 0f, -0.7880f, -0.6157f };
    public static readonly float[] HeelJetAxis = { 0f, -0.6428f, -0.7660f };
    public const float GimbalDeg = 12f;

    public const float HipMinDeg = -50f, HipMaxDeg = 75f;
    public const float KneeMinDeg = -55f, KneeMaxDeg = 24f;
    public const float HockMinDeg = -45f, HockMaxDeg = 24f;
    public const float AnkleMinDeg = -42f, AnkleMaxDeg = 48f;

    public const float TurretTraverseDps = 110f;
    public const float GunElevMinDeg = -18f, GunElevMaxDeg = 55f;

    // The legs for the shared walker. A 2 m leg at 29 m/s is a bounding run: short stance, long flight, a low pelvis.
    public static readonly BipedRig Biped = new BipedRig
    {
        HipHeight = RideHeight, HipX = 0.580f, HipZ = 0.016f, FootX = 0.740f,
        Thigh = 0.8150f, Shin = 0.7140f, Tarsus = 0.6039f, PivotHeight = 0.320f, RestReach = 0.094f, WaistUp = PelvisToTurretY,
        ThighRest = 30.529f, ShinRest = -49.260f, TarsusRest = 21.467f,
        HipMin = HipMinDeg, HipMax = HipMaxDeg, KneeMin = KneeMinDeg, KneeMax = KneeMaxDeg,
        AnkleMin = HockMinDeg, AnkleMax = HockMaxDeg, ToeMin = AnkleMinDeg, ToeMax = AnkleMaxDeg,
        Front = 0.95f, Back = -0.86f, Side = 0.17f, Turned = 30f,
        HeelPerM = 24f, TuckPerM = 46f, SwingBack = 1.2f, SwingIn = 0.8f, LiftSlack = 0.04f, PelvisLean = 0.55f, CrouchTuck = 26f,
        Cadence = pace => 0.62f + 1.83f * pace / (pace + 5.5f),
        Duty = new[] { 0f, 0.66f, 2f, 0.60f, 4f, 0.50f, 6f, 0.41f, 9f, 0.31f, 14f, 0.225f, 20f, 0.175f, 30f, 0.130f },
        StepHeight = new[] { 0f, 0.13f, 2f, 0.20f, 4f, 0.30f, 8f, 0.46f, 14f, 0.58f, 30f, 0.66f },
        Centre = new[] { 0f, 0.110f, 3f, 0.09f, 8f, 0.06f, 20f, 0.04f },
        Bob = new[] { 0f, 0f, 1f, 0.018f, 2.5f, 0.030f, 4f, 0.010f, 6f, -0.035f, 12f, -0.055f, 30f, -0.050f },
        Sway = new[] { 0f, 0f, 1f, 0.035f, 2.5f, 0.040f, 6f, 0.022f, 20f, 0.012f },
        Twist = new[] { 0f, 0f, 2f, 5f, 10f, 7f, 30f, 6f },
        Roll = new[] { 0f, 0f, 2f, 2.6f, 6f, 1.8f, 30f, 1.2f },
        RunLean = new[] { 0f, 0f, 3f, 1f, 8f, 4f, 16f, 7f, 30f, 8.5f },
    }.Ready();
}

// Joint angles of one leg. Splay leans the thigh out toward +x, as on the walker.
internal readonly struct Ex3LegPose
{
    public readonly float Splay, Hip, Knee, Hock, Ankle;

    public Ex3LegPose(float splay, float hip, float knee, float hock, float ankle)
    {
        Splay = splay;
        Hip = Ex3GaitSolver.Clamp(hip, Ex3Rig.HipMinDeg, Ex3Rig.HipMaxDeg);
        Knee = Ex3GaitSolver.Clamp(knee, Ex3Rig.KneeMinDeg, Ex3Rig.KneeMaxDeg);
        Hock = Ex3GaitSolver.Clamp(hock, Ex3Rig.HockMinDeg, Ex3Rig.HockMaxDeg);
        Ankle = Ex3GaitSolver.Clamp(ankle, Ex3Rig.AnkleMinDeg, Ex3Rig.AnkleMaxDeg);
    }

    public Ex3LegPose(in Mw9Leg leg) : this(leg.Splay, leg.Hip, leg.Knee, leg.Ankle, leg.Toe) { }

    public static Ex3LegPose Lerp(in Ex3LegPose a, in Ex3LegPose b, float t) => new Ex3LegPose(a.Splay + (b.Splay - a.Splay) * t,
        a.Hip + (b.Hip - a.Hip) * t, a.Knee + (b.Knee - a.Knee) * t, a.Hock + (b.Hock - a.Hock) * t, a.Ankle + (b.Ankle - a.Ankle) * t);
}

internal struct Ex3Pose
{
    public float X, Y, Z, Pitch, Yaw, Roll;      // pelvis against its rest: metres, and Unity Euler angles
    public float WaistRise;                      // the torso's mount: rises and sinks, never tilts
    public float Lean, Bank;                     // the torso shell on it: nose down, right side up, in the hull's axes
    public float Gimbal;                         // nozzles, aft positive
    public float ArmL, ForearmL, ArmR;           // forward and up negative (Unity Euler x)
    public float Buckler;
    public float Air;                            // 0 the feet carry it .. 1 it flies
    public float ToePitchL, ToePitchR, ToeYawL, ToeYawR; // of a foot over ground, against the hull
    public Ex3LegPose Left, Right;
    public bool LeftDown, RightDown;
}

/// <summary>What moves the EX-3's body this frame, the same on host and clients.</summary>
internal struct Ex3Motion
{
    public Ex3FlightMode Mode;
    public float HeightM;                        // soles over the ground under the hull
    public float Forward, Right, Up, YawRate;    // m/s in the hull's axes, deg/s
    public float MovedX, MovedZ, Turned;         // the hull's own way since the last frame, m and deg
    public bool Crouch, Deflector;
}

// Poses the EX-3: the shared walker while its feet carry it, a hanging body under its jets while they do, a spring that takes up
// a landing. Nothing allocates after construction.
internal sealed class Ex3GaitSolver
{
    private const float LiftM = 0.12f, FreeM = 0.55f;    // soles this high start to leave / have left the ground
    private const float MostDipM = 0.52f, DipRate = 11f, DipDamping = 0.72f;
    private const float CrouchM = 0.46f, SlideM = 0.50f, SprintSinkM = 0.13f;

    // The hanging leg: rising, falling, cruising, hovering, diving. Right leg; the left trails or leads by Stagger.
    private static readonly Ex3LegPose Rising = new Ex3LegPose(0f, -20f, 12f, 6f, -30f);
    private static readonly Ex3LegPose Falling = new Ex3LegPose(0f, 12f, -16f, 8f, -6f);
    private static readonly Ex3LegPose Cruising = new Ex3LegPose(0f, -44f, -14f, 8f, -34f);
    private static readonly Ex3LegPose Hovering = new Ex3LegPose(0f, 2f, -14f, 10f, -20f);
    private static readonly Ex3LegPose Diving = new Ex3LegPose(0f, 34f, -40f, 12f, 10f);
    private static readonly Ex3LegPose Dashing = new Ex3LegPose(0f, -10f, -20f, 8f, -26f);
    private static readonly Ex3LegPose Stagger = new Ex3LegPose(0f, 13f, -12f, 4f, 2f);

    private readonly Mw9Walker walker, brace;
    private Ex3LegPose hangLeft = Falling, hangRight = Falling;
    private float air, dip, dipSpeed, sink, buckler, clock, pitch, roll, gimbal, slide, fallSpeed, swingL, swingR;
    private bool flew;

    public Ex3GaitSolver(Mw9Ground ground = null)
    {
        walker = new Mw9Walker(ground, Ex3Rig.Biped);
        brace = new Mw9Walker(ground, Ex3Rig.Biped);
    }

    public float Phase => walker.Phase;
    public float Pace => walker.Pace;
    public float Dip => dip;

    public void Reset()
    {
        walker.Reset();
        air = dip = dipSpeed = sink = buckler = pitch = roll = gimbal = slide = fallSpeed = swingL = swingR = 0f;
        flew = false;
    }

    // A long stride needs a low pelvis.
    public static float SprintSink(float pace) => SprintSinkM * Clamp((pace - 4f) / 12f, 0f, 1f);

    /// <summary>The feet hit the ground at this speed (m/s): the legs give and push back up.</summary>
    public void Land(float speed) => dipSpeed = Math.Max(dipSpeed, Clamp(speed, 0f, 40f) * 0.52f);

    public Ex3Pose Step(float dt, in Ex3Motion m)
    {
        if (!(dt > 0f)) dt = 1f / 60f;
        dt = Math.Min(dt, 0.1f);
        clock += dt;

        // How far the ground has let go. A machine that walks off an edge hangs its legs just as one that jumped.
        bool jets = m.Mode != Ex3FlightMode.Walk && m.Mode != Ex3FlightMode.Slide && m.Mode != Ex3FlightMode.Overheated;
        float free = Clamp((m.HeightM - LiftM) / (FreeM - LiftM), 0f, 1f);
        if (!jets && m.HeightM < 0.9f) free = 0f;
        air += (free - air) * Ease(dt, free > air ? 14f : 20f);
        fallSpeed = Math.Max(-m.Up, fallSpeed - 60f * dt); // the hull is stopped a moment before the feet are down
        if (air > 0.6f && free >= 0.3f) flew = true;
        else if (flew && free < 0.3f)
        {
            flew = false;
            Land(fallSpeed);
        }

        dipSpeed += (-DipRate * DipRate * dip - 2f * DipDamping * DipRate * dipSpeed) * dt;
        dip = Clamp(dip + dipSpeed * dt, -0.03f, MostDipM);
        if (dip >= MostDipM && dipSpeed > 0f) dipSpeed = 0f;

        slide += ((m.Mode == Ex3FlightMode.Slide ? 1f : 0f) - slide) * Ease(dt, 13f);
        float wanted = SprintSink(walker.Pace) + (m.Crouch ? CrouchM * (1f - Clamp((walker.Pace - 3f) / 6f, 0f, 1f)) : 0f);
        sink += (wanted - sink) * Ease(dt, 9f);
        float low = Math.Min(Math.Max(sink, dip), sink + dip);
        float buckle = m.Deflector ? 1f : m.Mode == Ex3FlightMode.Slam ? 0.8f : 0.45f * slide;
        buckler += (buckle - buckler) * Ease(dt, 12f);

        // Legs on the ground. In the air they are kept ready under the hull, at the pace it will land with.
        float idle = 1f - Clamp(walker.Pace / 1.5f, 0f, 1f);
        float breath = 0.010f * idle * (float)Math.Sin(clock * 1.9f), shift = 0.014f * idle * (float)Math.Sin(clock * 0.9f);
        if (air > 0.6f) walker.Land(m.Forward);
        Mw9Pose walk = air > 0.6f
            ? walker.Step(dt, m.Forward, 0f, 0f, 0f, 0f, 0f, -low)
            : walker.Step(dt, m.Forward, m.YawRate, m.MovedX, m.MovedZ, m.Turned, shift, breath - low);
        Ex3LegPose left = new Ex3LegPose(walk.Left), right = new Ex3LegPose(walk.Right);
        float walkY = walk.Y, rise = walk.WaistRise;
        if (slide > 0.01f)
        {
            Mw9Pose down = brace.Brace(0.52f, -0.50f, SlideM, -4f);
            left = Ex3LegPose.Lerp(left, new Ex3LegPose(down.Left), slide);
            right = Ex3LegPose.Lerp(right, new Ex3LegPose(down.Right), slide);
            walkY = Mix(walkY, down.Y, slide);
            rise = Mix(rise, down.WaistRise, slide);
        }

        // Legs in the air: which way the body goes sets where they hang, and they swing a little behind it.
        Ex3LegPose hang = m.Mode switch
        {
            Ex3FlightMode.Cruise => Cruising,
            Ex3FlightMode.Hover => Hovering,
            Ex3FlightMode.Slam => m.HeightM > 9f ? Diving : Falling,
            Ex3FlightMode.Dash => Dashing,
            _ => Ex3LegPose.Lerp(Falling, Rising, Clamp((m.Up + 4f) / 10f, 0f, 1f)),
        };
        float sway = m.Mode == Ex3FlightMode.Hover || m.Mode == Ex3FlightMode.Cruise ? 2.5f * (float)Math.Sin(clock * 2.3f) : 0f;
        float drag = m.Mode == Ex3FlightMode.Cruise ? 0f : Clamp(-0.55f * m.Forward, -16f, 12f);
        float half = m.Mode == Ex3FlightMode.Hover ? 0.5f : 1f;
        float follow = Ease(dt, 7f);
        hangRight = Ex3LegPose.Lerp(hangRight, new Ex3LegPose(1.5f, hang.Hip + drag + sway, hang.Knee, hang.Hock, hang.Ankle), follow);
        hangLeft = Ex3LegPose.Lerp(hangLeft, new Ex3LegPose(-1.5f, hang.Hip + drag - sway + Stagger.Hip * half, hang.Knee + Stagger.Knee * half,
            hang.Hock + Stagger.Hock * half, hang.Ankle + Stagger.Ankle * half), follow);

        // The body under its jets leans the way it is pushed.
        float toPitch = m.Mode switch
        {
            Ex3FlightMode.Cruise => 17f - Clamp(m.Up * 0.5f, -8f, 9f),
            Ex3FlightMode.Dash => 14f,
            Ex3FlightMode.Slam => 10f,
            Ex3FlightMode.Hover => Clamp(m.Forward * 0.7f, -9f, 11f),
            _ => Clamp(m.Forward * 0.28f, -5f, 7f),
        };
        pitch += (toPitch - pitch) * Ease(dt, 6f);
        roll += (Clamp(-m.Right * 0.75f - m.YawRate * 0.05f, -14f, 14f) - roll) * Ease(dt, 6f);
        float toGimbal = m.Mode == Ex3FlightMode.Hover ? -Ex3Rig.GimbalDeg : jets ? Clamp(m.Forward * 0.5f, -Ex3Rig.GimbalDeg, Ex3Rig.GimbalDeg) : 0f;
        gimbal += (toGimbal - gimbal) * Ease(dt, 10f);

        // The left arm swings against its leg, the gun arm holds the gun nearly still.
        float beat = walk.Yaw / Math.Max(Ex3Rig.Biped.Twist[Ex3Rig.Biped.Twist.Length - 1], 1f) * Clamp(walker.Pace / 6f, 0f, 1f) * (1f - air) * (1f - slide);
        swingL += (15f * beat - swingL) * Ease(dt, 14f);
        swingR += (-4f * beat - swingR) * Ease(dt, 14f);
        float pump = 12f * Clamp(walker.Pace / 14f, 0f, 1f);

        float t = air * air * (3f - 2f * air);
        return new Ex3Pose
        {
            X = Mix(walk.X, 0f, t),
            Y = Mix(walkY, 0f, t),
            Z = Mix(walk.Z * (1f - slide), 0f, t),
            Pitch = Mix(Mix(walk.Pitch, -4f * Ex3Rig.Biped.PelvisLean, slide), 0.55f * pitch, t),
            Yaw = Mix(walk.Yaw * (1f - slide), 0f, t),
            Roll = Mix(walk.Roll * (1f - slide), 0.6f * roll, t),
            WaistRise = Mix(rise, 0f, t),
            Lean = Mix(walk.Lean + 26f * dip + 5f * slide, pitch, t),
            Bank = Mix(0.35f * walk.Roll, roll, t),
            Gimbal = gimbal,
            Buckler = buckler,
            ArmL = Mix(swingL + 10f * dip, 9f, t) * (1f - buckler) - 52f * buckler,
            ForearmL = Mix(-10f - pump - 40f * dip, -20f, t) * (1f - buckler) - 38f * buckler,
            ArmR = Mix(swingR, 5f, t),
            Air = t,
            ToePitchL = walk.Left.ToePitch,
            ToePitchR = walk.Right.ToePitch,
            ToeYawL = walk.Left.ToeYaw,
            ToeYawR = walk.Right.ToeYaw,
            Left = Ex3LegPose.Lerp(left, hangLeft, t),
            Right = Ex3LegPose.Lerp(right, hangRight, t),
            LeftDown = air < 0.3f && walk.Left.Planted,
            RightDown = air < 0.3f && walk.Right.Planted,
        };
    }

    internal static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Ease(float dt, float rate) => 1f - (float)Math.Exp(-rate * dt);
}
