using UnityEngine;

namespace BoscaliSummer.Core.Ai.Flight;

internal static class DroneFlightController
{
    public static readonly Vector3 DefaultBodyRates = new Vector3(0.8f, 0.7f, -1.7f);
    public static float RateGain = 2.4f;
    public static float CruiseThrottle = 0.7f;

    public static Vector3 ScaleAxes(Vector3 stickAxes) => Vector3.Scale(stickAxes, DefaultBodyRates);

    public static Vector3 ComputeLevelRates(Transform airframe)
    {
        if (airframe == null) return Vector3.zero;
        Vector3 up = airframe.InverseTransformDirection(Vector3.up);
        float pitch = Mathf.Clamp(up.z, -0.35f, 0.35f);
        float roll = Mathf.Abs(up.z) < 0.9f ? Mathf.Clamp(-Mathf.Atan2(up.x, up.y), -0.8f, 0.8f) : 0f;
        return new Vector3(pitch, 0f, roll);
    }

    public static bool ApplyBodyRateSteering(
        Missile missile, Vector3 axesDemand, float throttle,
        ref Vector3 deflections, ref Vector3 localAngVel)
    {
        if (missile == null || !missile.LocalSim || missile.rb == null) return false;
        localAngVel = missile.transform.InverseTransformVector(missile.rb.angularVelocity);
        Vector3 error = (axesDemand - localAngVel) * RateGain;
        deflections = new Vector3(
            Mathf.Clamp(error.x, -1f, 1f),
            Mathf.Clamp(error.y, -1f, 1f),
            Mathf.Clamp(error.z, -1f, 1f));
        missile.SetThrottle(Mathf.Clamp01(throttle));
        return true;
    }

    public static bool ApplyStickSteering(
        Missile missile, bool hasInput, Vector3 stickAxes, float throttle,
        ref Vector3 deflections, ref Vector3 localAngVel)
    {
        if (missile == null) return false;
        Vector3 demand = hasInput ? ScaleAxes(stickAxes) : ComputeLevelRates(missile.transform);
        return ApplyBodyRateSteering(missile, demand, hasInput ? throttle : CruiseThrottle, ref deflections, ref localAngVel);
    }

    public static void HoldHomeAircraft(Aircraft home, Vector3 flatHeading, float targetAltitude, float minThrottle)
    {
        if (home == null) return;
        ControlInputs inputs = home.GetInputs();
        if (home.IsLanded())
        {
            inputs.throttle = 0f;
            inputs.brake = 1f;
            inputs.pitch = inputs.roll = inputs.yaw = 0f;
            home.FilterInputs();
            return;
        }
        GlobalPosition position = home.GlobalPosition();
        inputs.throttle = Mathf.Max(minThrottle, home.GetAircraftParameters().cruiseThrottle);
        inputs.brake = 0f;
        if (home.autopilot is AutopilotPlane plane)
        {
            GlobalPosition aim = position + flatHeading * 3000f;
            aim.y = targetAltitude;
            plane.AutoAim(aim, true, false, false, 0.6f, 40f, false, 0f, Vector3.zero);
        }
        else if (home.autopilot != null)
        {
            GlobalPosition aim = position + flatHeading * 600f;
            aim.y = targetAltitude;
            home.autopilot.AutoAim(aim, 0f, flatHeading, Vector3.zero, false);
        }
        home.FilterInputs();
    }
}
