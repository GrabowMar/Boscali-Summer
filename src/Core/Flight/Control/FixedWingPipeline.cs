using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
namespace BoscaliSummer.Core.Flight.Control
{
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
}
