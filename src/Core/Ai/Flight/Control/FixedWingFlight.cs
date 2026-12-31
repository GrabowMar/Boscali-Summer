using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Control;

/// <summary>
/// Turns a wanted bank, G and energy rate into stick, rudder, throttle and airbrake for a jet, with gains scaled by dynamic
/// pressure; the innermost control loop, no game types.
/// </summary>
internal sealed class FixedWingController
{
    public static float RollStickSlew = 4f, PitchStickSlew = 3f, ThrottleSlew = 1f;
    public static float AirbrakeEngageError = -3f, AirbrakeReleaseError = -1.5f, AirbrakeEngageSeconds = 0.5f;
    public static float AirbrakeMinOnSeconds = 1f;
    public static float ThrottleFloor = 0.01f, DryThrottleMax = 0.89f;

    private readonly Pidf roll = new Pidf { MaxRate = RollStickSlew };
    private readonly Pidf pitch = new Pidf { MaxRate = PitchStickSlew };
    private readonly Pidf yaw = new Pidf { Kp = 0.02f, Ki = 0.02f, OutMin = -0.5f, OutMax = 0.5f };
    private readonly Pidf energy = new Pidf { Kp = 0.01f, Ki = 0.004f, MaxRate = ThrottleSlew };
    private FirstOrder bankRate;
    private float previousBankCmd;
    private bool bankPrimed;
    private Persistence airbrakeTimer;
    private bool airbrake;
    private float idleEnergy, airbrakeOn;

    public ControlOutput Step(in AttitudeCommand cmd, in AircraftState s, AirframeProfile p, float dt)
    {
        if (dt <= 0f) dt = 1f / 60f;
        float schedule = GainSchedule(s, p);

        float rateMax = 0.8f * p.RollRateMaxDps;
        float commandRate = bankPrimed ? Scalar.Wrap180(cmd.BankDeg - previousBankCmd) / dt : 0f;
        previousBankCmd = cmd.BankDeg;
        bankPrimed = true;
        float rateFeedforward = bankRate.Update(Scalar.Clamp(commandRate, -rateMax, rateMax), 0.1f, dt);
        float rateCmd = Scalar.Clamp(p.RollGain * Scalar.Wrap180(cmd.BankDeg - s.BankDeg) + rateFeedforward,
            -rateMax, rateMax);
        roll.Kp = 0.3f / p.RollRateMaxDps * schedule;
        roll.Ki = 0.5f / p.RollRateMaxDps * schedule;
        float rollOut = roll.Update(rateCmd, s.P, dt, rateCmd / p.RollRateMaxDps);

        pitch.Kp = 0.08f * schedule;
        pitch.Ki = 0.15f * schedule;
        float pitchOut = pitch.Update(cmd.Nz, s.Nz, dt, PitchFeedforward(cmd.Nz, s, p));

        float yawOut = yaw.Update(s.SideslipDeg, 0f, dt);

        float trim = TrimThrottle(s, p, cmd.Nz);
        float ceiling = cmd.AfterburnerAllowed && p.HasAfterburner ? 1f : DryThrottleMax;
        energy.OutMin = ThrottleFloor - trim;
        energy.OutMax = ceiling - trim;
        float energyError = cmd.EnergyRate - s.EnergyRate;
        float measured = airbrake ? idleEnergy : s.EnergyRate;
        float throttle = Scalar.Clamp(trim + energy.Update(cmd.EnergyRate, measured, dt), ThrottleFloor, ceiling);

        bool atFloor = throttle <= ThrottleFloor + 1e-4f;
        if (!airbrake)
        {
            airbrake = cmd.AirbrakeAllowed && !cmd.Gcas &&
                       airbrakeTimer.Update(atFloor && energyError < AirbrakeEngageError, AirbrakeEngageSeconds, dt);
            idleEnergy = s.EnergyRate;
            airbrakeOn = 0f;
        }
        else
        {
            airbrakeOn += dt;
            bool idleSuffices = airbrakeOn >= AirbrakeMinOnSeconds && cmd.EnergyRate - idleEnergy > AirbrakeReleaseError;
            if (!cmd.AirbrakeAllowed || cmd.Gcas || idleSuffices)
            {
                airbrake = false;
                airbrakeTimer = default;
            }
        }

        return new ControlOutput
        {
            Roll = rollOut,
            Pitch = pitchOut,
            Yaw = yawOut,
            Throttle = airbrake ? 0f : throttle,
            Airbrake = airbrake,
        };
    }

    public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p)
    {
        float schedule = GainSchedule(s, p);
        roll.Kp = 0.3f / p.RollRateMaxDps * schedule;
        roll.Ki = 0.5f / p.RollRateMaxDps * schedule;
        roll.Track(s.P, s.P, applied.Roll, s.P / p.RollRateMaxDps);
        pitch.Kp = 0.08f * schedule;
        pitch.Ki = 0.15f * schedule;
        pitch.Track(s.Nz, s.Nz, applied.Pitch, PitchFeedforward(s.Nz, s, p));
        yaw.Track(s.SideslipDeg, 0f, applied.Yaw);
        energy.Track(s.EnergyRate, s.EnergyRate, applied.Throttle - TrimThrottle(s, p, s.Nz));
        previousBankCmd = s.BankDeg;
        bankPrimed = true;
        bankRate.Reset(0f);
        airbrake = applied.Airbrake;
        airbrakeTimer = default;
        idleEnergy = s.EnergyRate;
        airbrakeOn = AirbrakeMinOnSeconds;
    }

    public static float GainSchedule(in AircraftState s, AirframeProfile p)
    {
        float refQ = 0.5f * Isa.SeaLevelDensity * p.RefAirspeed * p.RefAirspeed;
        float q = System.Math.Max(100f, s.Qbar);
        return Scalar.Clamp((float)System.Math.Pow(refQ / q, 0.3), 0.3f, 3f);
    }

    public static float TrimThrottle(in AircraftState s, AirframeProfile p, float nz)
    {
        float ratio = System.Math.Max(0.3f, s.Tas / System.Math.Max(1f, p.RefAirspeed));
        float trim = p.CruiseThrottle * (0.7f * ratio * ratio + 0.3f * nz * nz / (ratio * ratio));
        return Scalar.Clamp(trim, ThrottleFloor, 1f);
    }

    private static float PitchFeedforward(float nz, in AircraftState s, AirframeProfile p)
    {
        float v = System.Math.Max(30f, s.Tas);
        float gamma = s.GammaDeg * Scalar.Deg2Rad, bank = s.BankDeg * Scalar.Deg2Rad;
        float gravity = (float)(System.Math.Cos(gamma) * System.Math.Cos(bank)) * (Scalar.Pull / Scalar.G);
        float qRatio = s.Qbar / (0.5f * Isa.SeaLevelDensity * System.Math.Max(1f, p.CornerSpeed * p.CornerSpeed));
        float lowSpeedGain = Scalar.Clamp(qRatio, 0.3f, 1f);
        return (nz - gravity) * System.Math.Max(v, 0.75f * p.CornerSpeed) / (v * p.GLimit * lowSpeedGain);
    }
}

internal sealed class FixedWingPipeline : IFlightPipeline
{
    public readonly FixedWingController Controller = new FixedWingController();
    public readonly ConstraintChain Constraints = new ConstraintChain();
    public readonly RateAuthority Roll = new RateAuthority();
    private BindingReport report;
    private float lastBankCmd, lastRollStick;
    private AirframeProfile source, effective;

    public BindingReport Report => report;
    public AttitudeCommand LastAttitude { get; private set; }
    public bool GcasActive => Constraints.GcasActive;

    public GuidanceCommand Guide(in FlightIntent intent, in AircraftState s, AirframeProfile p) =>
        TrackingGuidance.Evaluate(intent, s, p);

    public ControlOutput Step(in GuidanceCommand guidance, in AircraftState s, in LimitContext ctx,
        AirframeProfile p, float dt)
    {
        AirframeProfile e = Effective(p);
        Roll.Update(lastRollStick, s.P, dt);
        e.RollRateMaxDps = Roll.RateDps;

        report = default;
        GuidanceCommand g = guidance;
        Constraints.ApplyAccel(ref g, s, ctx, e, ref report);
        AttitudeCommand a = AccelMapping.Map(g, s.Vel, lastBankCmd);
        Constraints.ApplyAttitude(ref a, s, ctx, e, dt, ref report);
        lastBankCmd = a.BankDeg;
        LastAttitude = a;
        ControlOutput o = Controller.Step(a, s, e, dt);
        lastRollStick = o.Roll;
        return o;
    }

    public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p)
    {
        AirframeProfile e = Effective(p);
        e.RollRateMaxDps = Roll.RateDps;
        Controller.Track(s, applied, e);
        Constraints.Track(s, e);
        lastBankCmd = s.BankDeg;
        lastRollStick = applied.Roll;
    }

    public void NoteAppliedRoll(float appliedRoll) => lastRollStick = appliedRoll;

    private AirframeProfile Effective(AirframeProfile p)
    {
        if (ReferenceEquals(p, source)) return effective;
        source = p;
        effective = p.Clone();
        Roll.Reset(p.RollRateMaxDps);
        return effective;
    }
}
