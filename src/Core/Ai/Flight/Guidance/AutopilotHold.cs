using System;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Guidance;

internal enum LateralHold : byte { None, Level, Heading, Nav }
internal enum VerticalHold : byte { None, Altitude, VerticalSpeed }
internal enum ApDisengage : byte { None, Gloc, GearLow, Slow, Throttle }

#pragma warning disable CS0649
internal struct HoldSpec
{
    public LateralHold Lateral;
    public VerticalHold Vertical;
    public bool Speed;
    public float HeadingDeg, AltitudeM, VerticalSpeedMps, SpeedMps;
    public float BankCapDeg;
}
#pragma warning restore CS0649

internal struct NavPoint
{
    public float X, Z, Altitude, Speed;
}

internal struct PilotInputs
{
    public float Pitch, Roll, Yaw, Throttle;
    public bool Gloc, GearDown;
}

internal struct AutopilotTick
{
    public bool WritePitch, WriteRoll, WriteYaw, WriteThrottle, Recaptured;
    public ApDisengage Disengaged;
}

internal struct HoldOrbit
{
    public static float BankDeg = 30f, LeadDeg = 30f;

    public Vec3 Center;
    public float Radius, Speed;
    public float Angle;

    public static float RadiusFor(float speed) => speed * speed / (Scalar.Pull * (float)System.Math.Tan(BankDeg * Scalar.Deg2Rad));

    public void Begin(Vec3 center, float speed, Vec3 memberPos)
    {
        Center = center;
        Speed = speed;
        Radius = RadiusFor(speed);
        Vec3 d = memberPos - center;
        Angle = (float)System.Math.Atan2(d.X, d.Z) + LeadDeg * Scalar.Deg2Rad;
    }

    public RefState Step(Vec3 center, Vec3 centerVel, float dt)
    {
        Center = center;
        if (Radius > 1f) Angle += Speed / Radius * dt;
        float s = (float)System.Math.Sin(Angle), c = (float)System.Math.Cos(Angle);
        var radial = new Vec3(s, 0f, c);
        var tangent = new Vec3(c, 0f, -s);
        return new RefState(center + radial * Radius, tangent * Speed + centerVel.Horizontal,
            radial * (-Speed * Speed / System.Math.Max(1f, Radius)));
    }
}

internal static class HoldGuidance
{
    public static float HeadingGain = 0.5f;
    public static float AltitudeGain = 0.2f;
    public static float CaptureG = 0.3f;
    public static float VerticalTau = 2f, SpeedTau = 5f;

    public static GuidanceCommand Evaluate(in HoldSpec h, in AircraftState s, AirframeProfile p)
    {
        float speed = System.Math.Max(1f, s.Speed);
        Vec3 horizontal = s.Vel.Horizontal.Normalized;
        if (horizontal.SqrLength < 0.5f) horizontal = s.Fwd.Horizontal.Normalized;
        if (horizontal.SqrLength < 0.5f) horizontal = Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, horizontal).Normalized;
        Vec3 accel = Vec3.Zero;

        if (h.Lateral == LateralHold.Heading || h.Lateral == LateralHold.Nav)
        {
            float cap = h.BankCapDeg > 0f ? h.BankCapDeg : 30f;
            float maxRate = Scalar.Pull * (float)System.Math.Tan(cap * Scalar.Deg2Rad) / speed;
            float error = Scalar.Wrap180(h.HeadingDeg - s.TrackDeg);
            float rate = Scalar.Clamp(HeadingGain * error * Scalar.Deg2Rad, -maxRate, maxRate);
            accel += right * (speed * rate);
        }

        float vyCmd = s.Vel.Y;
        if (h.Vertical == VerticalHold.Altitude)
        {
            float dh = h.AltitudeM - s.Pos.Y;
            float capture = (float)System.Math.Sqrt(2f * Scalar.Pull * CaptureG * System.Math.Abs(dh));
            vyCmd = Scalar.Clamp(Scalar.Clamp(AltitudeGain * dh, -capture, capture), -p.ClimbRateMax, p.ClimbRateMax);
        }
        else if (h.Vertical == VerticalHold.VerticalSpeed)
            vyCmd = Scalar.Clamp(h.VerticalSpeedMps, -p.ClimbRateMax, p.ClimbRateMax);
        accel += Vec3.Up * ((vyCmd - s.Vel.Y) / VerticalTau);

        float targetSpeed = h.Speed ? h.SpeedMps : s.Tas;
        if (h.Speed)
            accel += horizontal * Scalar.Clamp((h.SpeedMps - s.Tas) / SpeedTau, -p.BrakeDecel, p.ThrustAccelMax);

        return new GuidanceCommand
        {
            Accel = accel,
            VelCmd = horizontal * targetSpeed + Vec3.Up * vyCmd,
            AfterburnerAllowed = false,
            AirbrakeAllowed = true,
        };
    }
}

/// <summary>
/// Follows a waypoint route for the player's autopilot NAV mode: aims at the current point, moves on when it is reached or
/// passed, and holds the last heading at the end.
/// </summary>
internal sealed class NavFollower
{
    public static float MinCapture = 600f, LeadSeconds = 12f, Clearance = 150f;

    private NavPoint[] points = Array.Empty<NavPoint>();
    private Vec3 legFrom;
    private bool haveFrom;

    public int Count { get; private set; }
    public int Index { get; private set; }
    public bool Active { get; private set; }

    public static float CaptureRadius(float speed) => System.Math.Max(MinCapture, speed * LeadSeconds);

    public bool TryCurrent(out NavPoint point)
    {
        point = Active ? points[Index] : default;
        return Active;
    }

    public void Load(NavPoint[] route, int count)
    {
        int n = route == null ? 0 : System.Math.Min(count, route.Length);
        if (points.Length < n) points = new NavPoint[n];
        for (int i = 0; i < n; i++) points[i] = route[i];
        Count = n;
        Index = 0;
        Active = n > 0;
        haveFrom = false;
    }

    public bool Step(Vec3 position, float speed, float floorY, float minSpeed, ref HoldSpec spec)
    {
        if (!Active) return false;
        if (!haveFrom)
        {
            legFrom = new Vec3(position.X, 0f, position.Z);
            haveFrom = true;
        }
        Aim(position, floorY, minSpeed, ref spec);
        NavPoint p = points[Index];
        var point = new Vec3(p.X, 0f, p.Z);
        if (!Reached(position, point, CaptureRadius(speed))) return true;
        Vec3 leg = point - legFrom;
        legFrom = point;
        Index++;
        if (Index >= Count)
        {
            if (leg.Horizontal.SqrLength > 1f) spec.HeadingDeg = Vec3.HeadingDeg(leg);
            Active = false;
            spec.Lateral = LateralHold.Heading;
            return false;
        }
        Aim(position, floorY, minSpeed, ref spec);
        return true;
    }

    private bool Reached(Vec3 position, Vec3 point, float radius)
    {
        var at = new Vec3(position.X, 0f, position.Z);
        if ((point - at).SqrLength <= radius * radius) return true;
        Vec3 leg = point - legFrom;
        float length = leg.Length;
        return length > 1f && Vec3.Dot(at - legFrom, leg * (1f / length)) >= length;
    }

    private void Aim(Vec3 position, float floorY, float minSpeed, ref HoldSpec spec)
    {
        NavPoint p = points[Index];
        spec.HeadingDeg = Vec3.HeadingDeg(new Vec3(p.X - position.X, 0f, p.Z - position.Z));
        if (!float.IsNaN(p.Altitude))
            spec.AltitudeM = float.IsNaN(floorY) ? p.Altitude : System.Math.Max(p.Altitude, floorY + Clearance);
        if (!float.IsNaN(p.Speed)) spec.SpeedMps = System.Math.Max(p.Speed, minSpeed);
    }
}

/// <summary>
/// State of the player's autopilot holds (heading, altitude, climb, speed): pauses an axis while the stick moves,
/// recaptures after; switches off on blackout, near stall or low with gear down.
/// </summary>
internal sealed class AutopilotSession
{
    public static float StickDeadzone = 0.08f, RecaptureSeconds = 0.4f, AltitudeRecaptureVs = 2f;
    public static float ThrottleDisengage = 0.05f, GearLowAgl = 20f, SlowFactor = 1.1f;

    public HoldSpec Spec;
    public bool LateralOverride { get; private set; }
    public bool VerticalOverride { get; private set; }
    private float lateralQuiet, verticalQuiet, throttleRef;
    private bool reseed;

    public bool Engaged => Spec.Lateral != LateralHold.None || Spec.Vertical != VerticalHold.None || Spec.Speed;

    public void SetLateral(LateralHold mode, in AircraftState s)
    {
        Spec.Lateral = mode;
        Spec.HeadingDeg = s.TrackDeg;
        LateralOverride = false;
        reseed = true;
    }

    public void SetVertical(VerticalHold mode, in AircraftState s)
    {
        Spec.Vertical = mode;
        Spec.AltitudeM = s.Pos.Y;
        Spec.VerticalSpeedMps = s.Vel.Y;
        VerticalOverride = false;
        reseed = true;
    }

    public void SetSpeed(bool on, in AircraftState s, float playerThrottle)
    {
        Spec.Speed = on;
        Spec.SpeedMps = s.Tas;
        throttleRef = playerThrottle;
        reseed = true;
    }

    public void Off()
    {
        Spec = default;
        LateralOverride = false;
        VerticalOverride = false;
    }

    public AutopilotTick Step(in AircraftState s, in PilotInputs pilot, float loadedMinimum, float dt)
    {
        var t = new AutopilotTick();
        if (!Engaged) return t;

        ApDisengage safety = pilot.Gloc ? ApDisengage.Gloc
            : pilot.GearDown && s.RadarAlt < GearLowAgl ? ApDisengage.GearLow
            : s.Eas < SlowFactor * loadedMinimum ? ApDisengage.Slow
            : ApDisengage.None;
        if (safety != ApDisengage.None)
        {
            Off();
            t.Disengaged = safety;
            return t;
        }

        t.Recaptured = reseed;
        reseed = false;

        if (Spec.Speed && System.Math.Abs(pilot.Throttle - throttleRef) > ThrottleDisengage)
        {
            Spec.Speed = false;
            t.Disengaged = ApDisengage.Throttle;
        }

        if (Spec.Lateral != LateralHold.None)
        {
            if (System.Math.Abs(pilot.Roll) > StickDeadzone || System.Math.Abs(pilot.Yaw) > StickDeadzone)
            {
                LateralOverride = true;
                lateralQuiet = 0f;
            }
            else if (LateralOverride)
            {
                lateralQuiet += dt;
                if (lateralQuiet >= RecaptureSeconds)
                {
                    LateralOverride = false;
                    Spec.HeadingDeg = s.TrackDeg;
                    t.Recaptured = true;
                }
            }
            t.WriteRoll = t.WriteYaw = !LateralOverride;
        }

        if (Spec.Vertical != VerticalHold.None)
        {
            if (System.Math.Abs(pilot.Pitch) > StickDeadzone)
            {
                VerticalOverride = true;
                verticalQuiet = 0f;
            }
            else if (VerticalOverride)
            {
                verticalQuiet += dt;
                bool settled = Spec.Vertical != VerticalHold.Altitude || System.Math.Abs(s.Vel.Y) < AltitudeRecaptureVs;
                if (verticalQuiet >= RecaptureSeconds && settled)
                {
                    VerticalOverride = false;
                    Spec.AltitudeM = s.Pos.Y;
                    Spec.VerticalSpeedMps = s.Vel.Y;
                    t.Recaptured = true;
                }
            }
            t.WritePitch = !VerticalOverride;
        }

        t.WriteThrottle = Spec.Speed;
        return t;
    }
}
