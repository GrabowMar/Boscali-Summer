using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;

namespace BoscaliSummer.Core.Ai.Flight.Control;

/// <summary>
/// Contract shared by the jet, helicopter and tiltwing autopilots: turn an intent into guidance, guidance into stick and
/// throttle, and take over smoothly from other controls.
/// </summary>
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
