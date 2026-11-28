using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
namespace BoscaliSummer.Core.Flight.Control
{
    internal interface IFlightPipeline
    {
        GuidanceCommand Guide(in FlightIntent intent, in AircraftState s, AirframeProfile p);

        ControlOutput Step(in GuidanceCommand guidance, in AircraftState s, in LimitContext ctx, AirframeProfile p, float dt);

        void Track(in AircraftState s, in ControlOutput applied, AirframeProfile p);

        BindingReport Report { get; }

        bool GcasActive { get; }
    }

    internal static class FlightStack
    {
        public static IFlightPipeline NewPipeline(AirframeClass cls)
        {
            switch (cls)
            {
                case AirframeClass.Rotary: return new RotaryPipeline();
                case AirframeClass.Tiltwing: return new TiltwingPipeline();
                default: return new FixedWingPipeline();
            }
        }
    }
}
