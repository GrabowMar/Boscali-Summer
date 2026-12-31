using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Control;

internal struct ControlOutput
{
    public float Pitch, Roll, Yaw, Throttle, Brake;
    public float Aux;
    public bool Airbrake;
}

internal struct StickInputs
{
    public float Pitch, Roll, Yaw, Throttle, Brake;
}

internal static class EngineSticks
{
    public const float PitchSign = -1f, RollSign = 1f, YawSign = 1f;

    public static StickInputs FromPure(in ControlOutput o) => new StickInputs
    {
        Pitch = Scalar.Clamp(PitchSign * o.Pitch, -1f, 1f),
        Roll = Scalar.Clamp(RollSign * o.Roll, -1f, 1f),
        Yaw = Scalar.Clamp(YawSign * o.Yaw, -1f, 1f),
        Throttle = o.Airbrake ? 0f : Scalar.Clamp01(o.Throttle),
        Brake = Scalar.Clamp01(o.Brake),
    };

    public static ControlOutput ToPure(in StickInputs s) => new ControlOutput
    {
        Pitch = PitchSign * s.Pitch,
        Roll = RollSign * s.Roll,
        Yaw = YawSign * s.Yaw,
        Throttle = s.Throttle,
        Airbrake = s.Throttle <= 0f,
    };
}

/// <summary>
/// Snapshot of how an aircraft moves in one step: position, velocity, attitude in degrees, body rates, airspeed, G, radar
/// altitude and rotor speed; read by autopilots and wingmen.
/// </summary>
internal struct AircraftState
{
    public Vec3 Pos, Vel, Acc;
    public Vec3 Fwd, Up, Right;
    public float BankDeg, PitchDeg, GammaDeg, SideslipDeg;
    public float P, Q, R;
    public float Tas, Qbar, Nz, RadarAlt, Throttle, Dt;
    public bool FbwActive, AirbrakeOpen;
    public float RotorRpm;

    public float Speed => Vel.Length;
    public float Eas => (float)System.Math.Sqrt(2f * System.Math.Max(0f, Qbar) / Isa.SeaLevelDensity);
    public float TrackDeg => Vec3.HeadingDeg(Vel);

    public float EnergyRate
    {
        get
        {
            float v = Vel.Length;
            if (v < 1f) return Vel.Y;
            return v * Vec3.Dot(Acc, Vel / v) / Scalar.Pull + Vel.Y;
        }
    }
}

internal static class LiftStall
{
    public const float SeaLevelDensity = 1.225f, Gravity = 9.81f;

    public static float Speed(float massKg, float clsMax) =>
        massKg > 0f && clsMax > 0f ? (float)System.Math.Sqrt(2f * massKg * Gravity / (SeaLevelDensity * clsMax)) : 0f;
}
