using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Control;

/// <summary>
/// Learns in flight how many degrees per second full stick gives on one axis, by comparing stick and measured rate, so the
/// autopilot suits a heavy or damaged aircraft.
/// </summary>
internal sealed class RateAuthority
{
    public static float LagSeconds = 0.25f, LearnSeconds = 2f, MinStick = 0.15f;
    public static float FloorDps = 15f, CeilingFactor = 2.5f;

    private float lagged, seed;

    public float RateDps { get; private set; }

    public void Reset(float seedDps)
    {
        seed = System.Math.Max(FloorDps, seedDps);
        RateDps = seed;
        lagged = 0f;
    }

    public void Update(float appliedStick, float rateDps, float dt)
    {
        if (dt <= 0f) return;
        lagged += (appliedStick - lagged) * System.Math.Min(1f, dt / LagSeconds);
        if (System.Math.Abs(lagged) < MinStick || lagged * rateDps <= 0f) return;
        float measured = rateDps / lagged;
        RateDps += (measured - RateDps) * System.Math.Min(1f, dt / LearnSeconds);
        RateDps = Scalar.Clamp(RateDps, FloorDps, CeilingFactor * seed);
    }
}
