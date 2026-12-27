namespace BoscaliSummer.Core.State;

// Pure-C# snapshot of the active aircraft's AOA Limiter & FCS Paddle Override state.
// Produced by Features.Airframes and consumed by Features.Cockpit (HUD + radial menu) through
// AircraftCapabilityState.Aoa without any direct cross-feature reference.
internal struct AoaTelemetry
{
    public bool Fitted;
    public bool Active;
    public bool Airborne;
    public bool OverrideEngaged;
    public bool OverrideLatched;
    public bool InPostStall;
    public bool Recovering;
    public float AlphaDeg;
    public float BetaDeg;
    public float LimiterDeg;
    public float AlphaCritDeg;
    public float OverrideCeilingDeg;
    public float Buffet01;
    public float EnergyBleed01;
    public float SpeedMps;
    public float DynamicPressurePa;
    public float Recovery01;

    public static AoaTelemetry Empty => default;
    public void Reset() => this = default;
}
