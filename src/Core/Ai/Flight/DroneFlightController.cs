using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight;

/// <summary>
/// Holds the player's mothership in a level, speed-regulated orbit (fixed-wing) or station hover (rotary/tiltwing)
/// while the player pilots a linked drone, using <see cref="FixedWingPipeline"/> + <see cref="HoldGuidance"/> so
/// banked turns never induce climb-stall spirals or afterburner runaway.
/// </summary>
internal sealed class DroneHomeHold
{
    private const float BankCapDeg = 40f;
    private const float FloorProbeInterval = 0.2f;
    private const float HoldAggression = 0.35f;

    private HomeOrbitHold orbit;
    private AircraftSensor sensor;
    private FixedWingPipeline pipeline;
    private AirframeProfile profile;
    private float holdSpeed;
    private float floorY = float.NaN;
    private float nextFloorProbe;
    private bool tracked;

    public void Capture(Aircraft home)
    {
        Reset();
        if (home == null) return;
        bool isRotary = home.autopilot is AutopilotHelo || home.autopilot is AutopilotTiltwing;
        GlobalPosition pos = home.GlobalPosition();
        Vector3 fwd = home.transform.forward;
        orbit = HomeOrbitHold.Capture(
            new Vec3(pos.x, pos.y, pos.z),
            new Vec3(fwd.x, fwd.y, fwd.z),
            home.radarAlt,
            isRotary);

        if (!isRotary && home.autopilot is AutopilotPlane)
        {
            sensor = new AircraftSensor();
            pipeline = new FixedWingPipeline();
            profile = AirframeProfiles.For(home, null);
            holdSpeed = HomeOrbitHold.HoldSpeed(home.speed, profile.MinimumSpeed(1f), profile.CornerSpeed);
        }
    }

    public void Reset()
    {
        orbit = default;
        sensor = null;
        pipeline = null;
        profile = null;
        holdSpeed = 0f;
        floorY = float.NaN;
        nextFloorProbe = 0f;
        tracked = false;
    }

    public void Step(Aircraft home)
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

        if (pipeline != null && profile != null && sensor != null && !home.IsAutoHoverEnabled())
        {
            float dt = Time.fixedDeltaTime;
            AircraftState state = sensor.Read(home, dt);
            if (!tracked)
            {
                pipeline.Track(state, EngineSticks.ToPure(ControlWriter.Read(inputs)), profile);
                tracked = true;
            }

            if (Time.time >= nextFloorProbe)
            {
                nextFloorProbe = Time.time + FloorProbeInterval;
                floorY = TerrainProbe.LookAhead(state.Pos, state.Vel);
            }

            Vec3 aim = orbit.AimPoint(state.Pos, state.RadarAlt, out _);
            float targetAlt = Scalar.IsFinite(floorY)
                ? System.Math.Max(aim.Y, floorY + HomeOrbitHold.MinSafePlaneRadarAlt)
                : aim.Y;
            var spec = new HoldSpec
            {
                Lateral = LateralHold.Heading,
                Vertical = VerticalHold.Altitude,
                Speed = true,
                HeadingDeg = Vec3.HeadingDeg(aim - state.Pos),
                AltitudeM = targetAlt,
                SpeedMps = holdSpeed,
                BankCapDeg = BankCapDeg,
            };
            GuidanceCommand guidance = HoldGuidance.Evaluate(spec, state, profile);
            var ctx = new LimitContext
            {
                FloorY = floorY,
                Clearance = HomeOrbitHold.MinSafePlaneRadarAlt,
                Aggression = HoldAggression,
            };
            ControlOutput output = pipeline.Step(guidance, state, ctx, profile, dt);
            ControlWriter.Fly(home, output, AirframeClass.FixedWing);
            return;
        }

        GlobalPosition position = home.GlobalPosition();
        Vec3 aimVec = orbit.AimPoint(new Vec3(position.x, position.y, position.z), home.radarAlt, out _);
        GlobalPosition aimPos = new GlobalPosition(aimVec.X, aimVec.Y, aimVec.Z);
        inputs.brake = 0f;
        if (home.autopilot != null)
        {
            Vector3 heading = new Vector3(orbit.Heading.X, 0f, orbit.Heading.Z);
            if (heading.sqrMagnitude < 1e-4f) heading = Vector3.forward;
            home.autopilot.AutoAim(aimPos, 0f, heading, Vector3.zero, false);
        }
        home.FilterInputs();
    }
}

/// <summary>
/// Steers a player-flown drone (a game missile) from stick input, levels it when the stick is free, and keeps the player's
/// own aircraft on course while they control another unit.
/// </summary>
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
