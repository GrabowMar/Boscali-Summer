using System;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;

namespace BoscaliSummer.Core.Flight.Control
{
    internal enum TiltwingMode : byte { Plane, Rotary }

    internal sealed class TiltwingPipeline : IFlightPipeline
    {
        public static float MinDwell = 3f, RotaryCapFactor = 0.9f, RotaryCatchUp = 10f, PlaneFloorFactor = 1.05f;

        public static float ConvertBankDeg = 30f;

        private float lastReference = float.PositiveInfinity;

        public readonly FixedWingPipeline Plane = new FixedWingPipeline();
        public readonly RotaryPipeline Rotary = new RotaryPipeline();
        private bool primed;
        private float dwell;

        public TiltwingMode Mode { get; private set; }
        public int Conversions { get; private set; }

        private IFlightPipeline Active => Mode == TiltwingMode.Plane ? Plane : (IFlightPipeline)Rotary;

        public BindingReport Report => Active.Report;
        public bool GcasActive => Active.GcasActive;

        public GuidanceCommand Guide(in FlightIntent intent, in AircraftState s, AirframeProfile p)
        {
            Prime(s, p);
            float reference = intent.Ref.Vel.Horizontal.Length;
            lastReference = reference;
            FlightIntent limited = intent;
            if (Mode == TiltwingMode.Plane)
            {
                limited.Limits = new SpeedLimits(System.Math.Max(intent.Limits.Min, PlaneFloorFactor * p.ConversionLow), intent.Limits.Max,
                    intent.Limits.AfterburnerAllowed, intent.Limits.AirbrakeAllowed);
                return Plane.Guide(limited, s, p);
            }
            float cap = reference > p.ConversionHigh ? reference + RotaryCatchUp : RotaryCapFactor * p.ConversionHigh;
            limited.Limits = new SpeedLimits(intent.Limits.Min, intent.Limits.Max > 0f ? System.Math.Min(intent.Limits.Max, cap) : cap,
                intent.Limits.AfterburnerAllowed, intent.Limits.AirbrakeAllowed);
            return Rotary.Guide(limited, s, p);
        }

        public ControlOutput Step(in GuidanceCommand guidance, in AircraftState s, in LimitContext ctx, AirframeProfile p, float dt)
        {
            Prime(s, p);
            ControlOutput o = Active.Step(guidance, s, ctx, p, dt);
            dwell += dt;
            bool slowAhead = lastReference < p.ConversionLow && s.Tas < p.ConversionHigh && System.Math.Abs(s.BankDeg) < ConvertBankDeg;
            TiltwingMode wanted = Mode == TiltwingMode.Plane
                ? (s.Tas < p.ConversionLow || slowAhead ? TiltwingMode.Rotary : TiltwingMode.Plane)
                : (s.Tas > p.ConversionHigh ? TiltwingMode.Plane : TiltwingMode.Rotary);
            if (wanted != Mode && dwell >= MinDwell - 1e-6f)
            {
                Mode = wanted;
                dwell = 0f;
                Conversions++;
                Active.Track(s, o, p);
            }
            return o;
        }

        public void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p)
        {
            Prime(s, p);
            Active.Track(s, applied, p);
        }

        private void Prime(in AircraftState s, AirframeProfile p)
        {
            if (primed) return;
            primed = true;
            Mode = s.Tas >= 0.5f * (p.ConversionLow + p.ConversionHigh) ? TiltwingMode.Plane : TiltwingMode.Rotary;
            dwell = MinDwell;
        }
    }
}
