using BoscaliSummer.Modules.Wing.Domain;
using BoscaliSummer.Core.Flight;
namespace BoscaliSummer.Modules.Wing.Runtime
{
    internal static class ControlWriter
    {
        public static void Fly(Aircraft a, in ControlOutput o, AirframeClass cls = AirframeClass.FixedWing)
        {
            ControlInputs inputs = a.GetInputs();
            StickInputs s = EngineSticks.FromPure(o);
            inputs.pitch = s.Pitch;
            inputs.roll = s.Roll;
            inputs.yaw = s.Yaw;
            inputs.throttle = s.Throttle;
            inputs.brake = s.Brake;
            if (cls == AirframeClass.Rotary) inputs.customAxis1 = UnityEngine.Mathf.Clamp01(o.Aux);
            a.FilterInputs();
        }

        public static StickInputs Read(ControlInputs inputs) => new StickInputs
        {
            Pitch = inputs.pitch, Roll = inputs.roll, Yaw = inputs.yaw, Throttle = inputs.throttle, Brake = inputs.brake,
        };
    }
}
