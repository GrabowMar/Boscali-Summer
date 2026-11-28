using System;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Flight.Control
{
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
}
