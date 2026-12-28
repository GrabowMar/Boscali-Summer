using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Game;

internal static class FlightMath
{
    public static Vec3 ToVec3(this Vector3 v) => new Vec3(v.x, v.y, v.z);
    public static Vec3 ToVec3(this GlobalPosition g) => new Vec3(g.x, g.y, g.z);
    public static Vector3 ToUnity(this Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    public static GlobalPosition ToGlobal(this Vec3 v) => new GlobalPosition(v.X, v.Y, v.Z);
    public static Vector3 ToLocal(this Vec3 v) => new GlobalPosition(v.X, v.Y, v.Z).ToLocalPosition();
}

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
        if (cls == AirframeClass.Rotary) inputs.customAxis1 = Mathf.Clamp01(o.Aux);
        a.FilterInputs();
    }

    public static StickInputs Read(ControlInputs inputs) => new StickInputs
    {
        Pitch = inputs.pitch, Roll = inputs.roll, Yaw = inputs.yaw, Throttle = inputs.throttle, Brake = inputs.brake,
    };
}

/// <summary>
/// Reads single values from the game's aircraft parts: wind, nosewheel steering, fly-by-wire limits, hover throttle, and
/// the pilot's remaining G tolerance.
/// </summary>
internal static class FlightAccess
{
    public static Vector3 WindOf(Aircraft a) => a.windVelocity;

    public static bool TryReadLandingGear(Aircraft a, out float lockDeg, out float rateDps, out float wheelbase)
    {
        lockDeg = rateDps = wheelbase = 0f;
        LandingGear steer = null;
        float brakedZ = 0f;
        int braked = 0;
        foreach (LandingGear g in AircraftParts.Find<LandingGear>(a))
        {
            float z = a.transform.InverseTransformPoint(g.transform.position).z;
            if (steer == null && g.steering) steer = g;
            if (g.braked)
            {
                brakedZ += z;
                braked++;
            }
        }
        if (steer == null) return false;
        lockDeg = steer.steeringLock;
        rateDps = steer.steeringSpeed;
        if (braked > 0) wheelbase = System.Math.Abs(a.transform.InverseTransformPoint(steer.transform.position).z - brakedZ / braked);
        return true;
    }

    public static bool TryReadHeloFlyByWire(Aircraft a, out Vector3 maxAngularVel, out float gLimit)
    {
        maxAngularVel = Vector3.zero;
        gLimit = 0f;
        if (!(a.GetControlsFilter() is HeloControlsFilter filter)) return false;
        HeloControlsFilter.HeloFlyByWire fbw = filter.heloFlyByWire;
        if (fbw == null) return false;
        maxAngularVel = fbw.maxAngularVel;
        gLimit = fbw.gLimit;
        return true;
    }

    public static bool TryReadHoverThrottle(Aircraft a, out float hoverThrottle)
    {
        hoverThrottle = 0f;
        global::Autopilot autopilot = a.autopilot;
        global::Autopilot.HoverController controller = autopilot != null ? autopilot.hoverController : null;
        if (controller == null) return false;
        hoverThrottle = controller.hoverThrottle;
        return hoverThrottle > 0.05f && hoverThrottle < 0.95f;
    }

    public static bool TryReadFlyByWire(Aircraft a, out float maxRollAngularVel, out float gLimit, out float cornerSpeed)
    {
        maxRollAngularVel = gLimit = cornerSpeed = 0f;
        ControlsFilter filter = a.GetControlsFilter();
        ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
        if (fbw == null) return false;
        maxRollAngularVel = fbw.maxRollAngularVel;
        gLimit = fbw.gLimitPositive;
        cornerSpeed = fbw.cornerSpeed;
        return true;
    }

    public static bool TryReadFbwGate(Aircraft a, out float minSpeed, out float minAlt)
    {
        minSpeed = minAlt = 0f;
        ControlsFilter filter = a.GetControlsFilter();
        if (filter == null) return false;
        minSpeed = filter.minSpeed;
        minAlt = filter.minAlt;
        return true;
    }

    public static Pilot PilotOf(PilotBaseState state) => state.pilot;

    public static float PilotStrength(PilotPlayerState state) => state.pilotStrength;
}
