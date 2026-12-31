using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Control;

/// <summary>
/// Helicopter stick, pedals and collective from a wanted acceleration and climb: tilts to move, learns hover trim, and
/// eases collective and tilt when rotor RPM or lift runs short.
/// </summary>
internal sealed class RotaryController
{
    public static float AttitudeGain = 2.5f, RateMaxDps = 60f, YawGain = 1.5f, YawRateMaxDps = 30f;
    public static float TrimTau = 3f, CollectiveKi = 0.05f, CollectiveSlew = 1f, TrimRange = 0.5f;
    public static float TrimCeiling = 0.9f;
    public static float AuxNeutral = 0.5f, TiltSlewDps = 30f;
    public static float RpmFloor = 0.975f, GovernorGain = 10f, CeilingMin = 0.2f;
    public static float VerticalShortfall = 1f, TiltYieldRate = 0.2f, TiltRecoverRate = 0.05f, MinTiltScale = 0.4f;

    public readonly RateAuthority Pitch = new RateAuthority(), Roll = new RateAuthority(), Yaw = new RateAuthority();
    private float trimF, trimR, integrator = float.NaN, collective = float.NaN, ceiling = 1f, tiltScale = 1f;
    private float lastPitch, lastRoll, lastYaw, pitchTarget, rollTarget;
    private bool easingIn;
    private AirframeProfile seededFrom;

    public float PitchTargetDeg { get; private set; }
    public float RollTargetDeg { get; private set; }
    public float CollectiveCeiling => ceiling;
    public float Trim => integrator;

    public static float TrimMax(AirframeProfile p) => System.Math.Max((1f + TrimRange) * Hover(p), TrimCeiling);

    // The airframe's hover throttle is for one g.
    private static float Hover(AirframeProfile p) => p.HoverCollective * (Scalar.Pull / Scalar.G);

    public ControlOutput Step(in GuidanceCommand g, in AircraftState s, AirframeProfile p, float dt)
    {
        Seed(p);
        if (dt <= 0f) return new ControlOutput { Throttle = collective, Aux = AuxNeutral };
        Pitch.Update(lastPitch, s.Q, dt);
        Roll.Update(lastRoll, s.P, dt);
        Yaw.Update(lastYaw, s.R, dt);

        Vec3 fwd = s.Fwd.Horizontal.SqrLength > 1e-4f ? s.Fwd.Horizontal.Normalized : Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, fwd);
        float aF = Vec3.Dot(g.Accel, fwd), aR = Vec3.Dot(g.Accel, right);
        float half = 0.5f * p.MaxTiltDeg, noseDownLimit = tiltScale * p.MaxTiltDeg;
        float k = dt / TrimTau * Scalar.Rad2Deg / Scalar.Pull;
        float trimStep = (aF - Vec3.Dot(s.Acc, fwd)) * k;

        if (!(tiltScale < 1f && trimStep > 0f)) trimF = Scalar.Clamp(trimF + trimStep, -half, half);
        trimR = Scalar.Clamp(trimR + (aR - Vec3.Dot(s.Acc, right)) * k, -half, half);
        float pitch = -((float)System.Math.Atan(aF / Scalar.Pull) * Scalar.Rad2Deg + trimF);
        float roll = (float)System.Math.Atan(aR / Scalar.Pull) * Scalar.Rad2Deg + trimR;
        float tilt = (float)System.Math.Sqrt(pitch * pitch + roll * roll);
        if (tilt > p.MaxTiltDeg)
        {
            pitch *= p.MaxTiltDeg / tilt;
            roll *= p.MaxTiltDeg / tilt;
        }
        pitch = System.Math.Max(pitch, -noseDownLimit);
        if (easingIn)
        {
            float slew = TiltSlewDps * dt;
            float dp = pitch - pitchTarget, dr = roll - rollTarget;
            easingIn = System.Math.Abs(dp) > slew || System.Math.Abs(dr) > slew;
            pitchTarget += Scalar.Clamp(dp, -slew, slew);
            rollTarget += Scalar.Clamp(dr, -slew, slew);
            pitch = pitchTarget;
            roll = rollTarget;
        }
        PitchTargetDeg = pitch;
        RollTargetDeg = roll;

        float q = Scalar.Clamp(AttitudeGain * (pitch - s.PitchDeg), -RateMaxDps, RateMaxDps);
        float r = Scalar.Clamp(AttitudeGain * (roll - s.BankDeg), -RateMaxDps, RateMaxDps);
        float yawRate = 0f;
        if (g.HasHeading)
            yawRate = Scalar.Clamp(YawGain * Scalar.Wrap180(g.HeadingDeg - Vec3.HeadingDeg(fwd)), -YawRateMaxDps, YawRateMaxDps);

        ceiling = s.RotorRpm > 0f
            ? Scalar.Clamp(1f - GovernorGain * System.Math.Max(0f, RpmFloor - s.RotorRpm), CeilingMin, 1f)
            : 1f;

        float error = g.VelCmd.Y - s.Vel.Y;
        float cos = Scalar.Clamp(s.Up.Y, 0.7f, 1f);
        float raw = integrator * (Scalar.Pull + g.Accel.Y) / (Scalar.Pull * cos);
        float trimMax = TrimMax(p);
        bool atCeiling = raw >= ceiling - 1e-3f;
        if (!(atCeiling && error > 0f) && !(raw <= 0f && error < 0f))
            integrator = Scalar.Clamp(integrator + CollectiveKi * error * dt, (1f - TrimRange) * Hover(p), trimMax);
        bool atLimit = atCeiling || integrator >= trimMax - 1e-4f;
        if (atLimit && error > VerticalShortfall) tiltScale = System.Math.Max(MinTiltScale, tiltScale - TiltYieldRate * dt);
        else if (!atLimit) tiltScale = System.Math.Min(1f, tiltScale + TiltRecoverRate * dt);
        raw = System.Math.Min(raw, ceiling);
        collective = Scalar.Clamp01(collective + Scalar.Clamp(raw - collective, -CollectiveSlew * dt, CollectiveSlew * dt));

        var o = new ControlOutput
        {
            Pitch = Scalar.Clamp(q / Pitch.RateDps, -1f, 1f),
            Roll = Scalar.Clamp(r / Roll.RateDps, -1f, 1f),
            Yaw = Scalar.Clamp(yawRate / Yaw.RateDps, -1f, 1f),
            Throttle = collective,
            Aux = AuxNeutral,
        };
        lastPitch = o.Pitch;
        lastRoll = o.Roll;
        lastYaw = o.Yaw;
        return o;
    }

    public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p)
    {
        Seed(p);
        collective = Scalar.Clamp01(applied.Throttle);
        integrator = Scalar.Clamp(collective * Scalar.Clamp(s.Up.Y, 0.7f, 1f), (1f - TrimRange) * Hover(p), TrimMax(p));
        trimF = trimR = 0f;
        pitchTarget = s.PitchDeg;
        rollTarget = s.BankDeg;
        easingIn = true;
        lastPitch = applied.Pitch;
        lastRoll = applied.Roll;
        lastYaw = applied.Yaw;
    }

    private void Seed(AirframeProfile p)
    {
        if (!ReferenceEquals(p, seededFrom))
        {
            seededFrom = p;
            Pitch.Reset(p.PitchRateMaxDps);
            Roll.Reset(p.RollRateMaxDps);
            Yaw.Reset(p.YawRateMaxDps);
        }
        if (float.IsNaN(integrator)) integrator = Hover(p);
        if (float.IsNaN(collective)) collective = Hover(p);
    }
}

internal sealed class RotaryPipeline : IFlightPipeline
{
    public static float FloorTau = 3f;

    public readonly RotaryController Controller = new RotaryController();
    private BindingReport report;

    public BindingReport Report => report;
    public AttitudeCommand LastAttitude { get; private set; }
    public bool GcasActive => false;

    public GuidanceCommand Guide(in FlightIntent intent, in AircraftState s, AirframeProfile p) =>
        RotaryGuidance.Evaluate(intent, s, p);

    public ControlOutput Step(in GuidanceCommand guidance, in AircraftState s, in LimitContext ctx, AirframeProfile p, float dt)
    {
        report = default;
        GuidanceCommand g = guidance;
        if (ctx.CollisionBias.SqrLength > 1e-4f)
        {
            g.Accel += ctx.CollisionBias;
            report.CollisionActive = true;
        }
        if (!float.IsNaN(ctx.FloorY))
        {
            float margin = s.Pos.Y - ctx.FloorY - ctx.Clearance;
            float minVy = margin < 0f ? System.Math.Min(p.ClimbRateMax, -margin / FloorTau) : -margin / FloorTau;
            if (g.VelCmd.Y < minVy)
            {
                float dv = minVy - g.VelCmd.Y;
                g.VelCmd = new Vec3(g.VelCmd.X, minVy, g.VelCmd.Z);
                g.Accel += Vec3.Up * (dv / System.Math.Max(0.1f, p.TauVel));
                report.VerticalBy = ConstraintId.Terrain;
            }
        }
        ControlOutput o = Controller.Step(g, s, p, dt);
        float tilt = (float)System.Math.Sqrt(Controller.PitchTargetDeg * Controller.PitchTargetDeg +
                                             Controller.RollTargetDeg * Controller.RollTargetDeg);
        LastAttitude = new AttitudeCommand
        {
            BankDeg = Controller.RollTargetDeg,
            Nz = 1f / (float)System.Math.Cos(tilt * Scalar.Deg2Rad),
            EnergyRate = g.VelCmd.Y,
        };
        return o;
    }

    public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p) => Controller.Track(s, applied, p);
}
