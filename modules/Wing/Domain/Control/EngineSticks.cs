using BoscaliSummer.Core.Math;
namespace BoscaliSummer.Modules.Wing.Domain
{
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
}
