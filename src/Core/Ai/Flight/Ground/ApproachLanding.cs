using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Ai.Flight.Ground;

internal enum CarrierLeg
{
    Upwind = 0,
    Crosswind = 1,
    Downwind = 2,
    Base = 3,
    Final = 4,
}

internal static class CarrierPattern
{
    public const float GateRadius = 250f;
    public const float LegTimeout = 45f;
    public const float HeadingAlign = 40f;
    public const float DirectFinalRange = 2500f;
    public const float DirectFinalHeading = 25f;

    public static CarrierLeg Next(CarrierLeg leg) =>
        leg >= CarrierLeg.Final ? CarrierLeg.Final : (CarrierLeg)((int)leg + 1);

    public static float PatternSide(float rightOffset) => rightOffset >= 0f ? 1f : -1f;

    public static bool DirectFinal(float distanceToTouchdown, float headingErrorDeg) =>
        distanceToTouchdown < DirectFinalRange && headingErrorDeg < DirectFinalHeading;

    public static bool ShouldAdvance(float distanceToGate, float headingErrorDeg, float timeOnLeg) =>
        timeOnLeg >= LegTimeout || (distanceToGate < GateRadius && headingErrorDeg < HeadingAlign);

    public static void Gate(CarrierLeg leg, float landingDx, float landingDz, float side,
        out float x, out float y, out float z)
    {
        float len = (float)System.Math.Sqrt(landingDx * landingDx + landingDz * landingDz);
        if (len < 0.001f) { x = 0f; y = 80f; z = 0f; return; }
        float dx = landingDx / len;
        float dz = landingDz / len;
        float rx = dz * side;
        float rz = -dx * side;
        switch (leg)
        {
            case CarrierLeg.Upwind:
                x = dx * 800f; y = 300f; z = dz * 800f; return;
            case CarrierLeg.Crosswind:
                x = dx * 800f + rx * 1200f; y = 300f; z = dz * 800f + rz * 1200f; return;
            case CarrierLeg.Downwind:
                x = dx * -1500f + rx * 1200f; y = 300f; z = dz * -1500f + rz * 1200f; return;
            case CarrierLeg.Base:
                x = dx * -1500f + rx * 400f; y = 200f; z = dz * -1500f + rz * 400f; return;
            default:
                x = 0f; y = 80f; z = 0f; return;
        }
    }
}

internal static class IlsGuidance
{
    public const float DefaultSlope = 5f;
    public const float MinSlope = 3f;
    public const float MaxSlope = 8f;
    public const float LocFullScaleDeg = 2.5f;
    public const float AutolandSlope = 0.06f;
    public const float FlareSeconds = 5f;
    public static readonly float AutolandSlopeDegrees = (float)(System.Math.Atan(AutolandSlope) * (180.0 / System.Math.PI));

    public static float ClampSlope(float degrees)
    {
        if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return DefaultSlope;
        return degrees < MinSlope ? MinSlope : degrees > MaxSlope ? MaxSlope : degrees;
    }

    public static float LocalizerDegrees(float crossTrack, float alongTrack)
    {
        float along = alongTrack < 30f ? 30f : alongTrack;
        return (float)(System.Math.Atan2(crossTrack, along) * (180.0 / System.Math.PI));
    }

    public static float GlideslopeErrorDegrees(float height, float alongTrack, float slopeDegrees)
    {
        float along = alongTrack < 30f ? 30f : alongTrack;
        float actual = (float)(System.Math.Atan2(height, along) * (180.0 / System.Math.PI));
        return actual - slopeDegrees;
    }

    public static float ManualTarget(float approachMps, float landingMps, float radarAlt) =>
        radarAlt >= 150f ? approachMps : radarAlt <= 20f ? landingMps : landingMps + (approachMps - landingMps) * (radarAlt - 20f) / 130f;

    public static ApproachStage ManualStage(bool onGround, float locDegrees, float distanceM, float touchdownSeconds)
    {
        if (onGround) return ApproachStage.Rollout;
        if (touchdownSeconds < FlareSeconds && distanceM < 1500f) return ApproachStage.Flare;
        return System.Math.Abs(locDegrees) > LocFullScaleDeg || distanceM > 10000f ? ApproachStage.Intercept : ApproachStage.Glide;
    }
}

internal static class LandingEnergy
{
    public readonly struct Result
    {
        public readonly float Throttle;
        public readonly float Brake;

        public Result(float throttle, float brake)
        {
            Throttle = throttle;
            Brake = brake;
        }
    }

    public static Result Compute(
        float speed, float targetSpeed, float landSpeed, float cruise,
        float radarAlt, bool flare, bool rollout, bool carrier, float severity)
    {
        if (float.IsNaN(speed) || float.IsNaN(targetSpeed) || float.IsNaN(landSpeed))
            return new Result(0f, 0f);

        if (rollout && radarAlt < 14f) return new Result(0f, 1f);
        if (radarAlt > 0f && radarAlt < 2f && speed < landSpeed * 1.05f) return new Result(0f, 1f);

        float stall = landSpeed * StallMul(carrier, flare, radarAlt);
        if (speed < stall && radarAlt > 3f)
            return new Result(Scalar.Clamp(System.Math.Max(cruise, 0.75f), 0.55f, 1f), 0f);

        float err = speed - targetSpeed;
        if (err > 40f && radarAlt > 8f) return new Result(0f, 1f);

        float throttle = Scalar.Clamp(0.5f - err * 0.1f, 0f, cruise);
        if (flare) throttle = System.Math.Min(throttle, carrier ? 0.28f : 0.4f);
        float brake = err > 8f ? Scalar.Clamp((err - 8f) * 0.04f, 0f, 0.6f) : 0f;
        float damage = Scalar.Clamp01(severity);
        if (damage > 0f) throttle *= 1f - 0.25f * damage;
        return new Result(throttle, brake);
    }

    public static float SpeedScale(float severity) => 1f - 0.15f * Scalar.Clamp01(severity);

    public static float BankLimit(float baseBank, float severity) =>
        baseBank * (1f - 0.4f * Scalar.Clamp01(severity));

    public static float StallMul(bool carrier, bool flare, float radarAlt)
    {
        if (carrier) return flare || radarAlt < 55f ? 0.82f : 0.95f;
        return flare || radarAlt < 120f ? 0.9f : 1.05f;
    }
}

internal static class AirframeSeverity
{
    public static float FromParts(int count, float hitPoints, float startHitPoints, int detached)
    {
        if (count <= 0 || startHitPoints <= 0f || float.IsNaN(hitPoints) || float.IsNaN(startHitPoints))
            return 0f;
        float lost = hitPoints / startHitPoints;
        if (lost < 0f) lost = 0f;
        else if (lost > 1f) lost = 1f;
        lost = 1f - lost;
        float det = detached / (float)count;
        if (det < 0f) det = 0f;
        else if (det > 1f) det = 1f;
        float value = lost * 0.7f + det * 0.3f;
        return value < 0f ? 0f : value > 1f ? 1f : value;
    }
}

internal static class AutopilotLandPolicy
{
    public const float ManualAxisThreshold = 0.25f;
    public const float VirtualJoystickTravel = 150f;
    public const float AlignmentDegrees = 10f;
    public const float StopSpeed = 2.5f;
    public const float StopAltitude = 5f;

    public static bool ManualAxisOverride(float pitch, float roll, float yaw, float threshold)
    {
        if (float.IsNaN(pitch) || float.IsNaN(roll) || float.IsNaN(yaw)) return true;
        return System.Math.Abs(pitch) > threshold || System.Math.Abs(roll) > threshold || System.Math.Abs(yaw) > threshold;
    }

    public static bool VirtualJoystickOverride(float travel, float threshold) =>
        !float.IsNaN(travel) && System.Math.Abs(travel) > VirtualJoystickTravel * threshold;

    public static float AdjustedLandingSpeed(float mass, float maxWeight, float landingSpeed)
    {
        if (float.IsNaN(mass) || float.IsNaN(maxWeight) || !(mass > 0f) || !(maxWeight > 0f))
            return landingSpeed;
        return (float)System.Math.Sqrt(mass / maxWeight) * landingSpeed;
    }

    public static float BrakeRamp(float secondsOnGround)
    {
        if (float.IsNaN(secondsOnGround)) return 0f;
        return Scalar.Clamp(secondsOnGround * 2f, 0f, 1f);
    }

    public static bool Stopped(float speed, float radarAlt) =>
        !float.IsNaN(speed) && !float.IsNaN(radarAlt) &&
        speed < StopSpeed && radarAlt < StopAltitude;
}

internal enum LandingPhase : byte
{
    None,
    Pattern,
    Join,
    Final,
    Approach,
    HoverTouchdown,
    Rollout,
    PadApproach,
    PadDescent,
}

internal enum LandingOutcome : byte { Continue, Landed, Failed }

internal struct LandingSnapshot
{
    public ApproachStage Stage;
    public bool Pad, HasTarget;
    public Airbase.Runway.RunwayUsage Usage;
    public Airbase Airbase;
    public Transform PadPoint;
    public float TargetSpeed, TouchdownS;
}

/// <summary>
/// Flies the local player's automatic landing from start to stop: books a runway, carrier deck or helipad, then pattern,
/// final, flare, hover touchdown and braking.
/// </summary>
internal sealed class LandingSession
{
    private const float RunwayRecheckSeconds = 2f;
    private const float AlignmentHoldSeconds = 1f;

    private Aircraft aircraft;
    private AircraftParameters parameters;
    private Airbase airbase;
    private Airbase.Runway.RunwayUsage runwayUsage;
    private Airbase.VerticalLandingPoint pad;
    private LandingPhase phase;
    private float adjustedLandingSpeed;
    private float hudTarget;
    private float alignedTime;
    private float touchdownTime;
    private float hoverTargetHeight;
    private float timeOnGround;
    private float lastRunwayCheck;
    private bool reachedFinal;
    private bool padRegistered;
    private bool storedFlightAssist;
    private bool storedAutoHover;
    private bool padLanding;
    private bool carrier;
    private Vector3 glideslopeCorrection;
    private CarrierLeg patternLeg;
    private float patternSide;
    private float patternLegSince;
    private float bookLandingSpeed;
    private float severity;
    private float startHitPoints;
    private float nextSeveritySample;

    public bool IsEngaged => phase != LandingPhase.None;
    public Aircraft BoundAircraft => aircraft;

    public bool IsEngagedOn(Aircraft candidate) => IsEngaged && candidate != null && candidate == aircraft;

    public bool TrySnapshot(out LandingSnapshot view)
    {
        view = default;
        if (!IsEngaged || aircraft == null || airbase == null) return false;
        ApproachStage stage;
        switch (phase)
        {
            case LandingPhase.Pattern:
            case LandingPhase.Join:
            case LandingPhase.PadApproach: stage = ApproachStage.Intercept; break;
            case LandingPhase.Final: stage = ApproachStage.Glide; break;
            case LandingPhase.Approach: stage = touchdownTime < 5f && aircraft.radarAlt < 150f ? ApproachStage.Flare : ApproachStage.Glide; break;
            case LandingPhase.HoverTouchdown: stage = ApproachStage.Flare; break;
            case LandingPhase.Rollout: stage = ApproachStage.Rollout; break;
            default: stage = aircraft.radarAlt < 5f ? ApproachStage.Flare : ApproachStage.Glide; break;
        }
        view = new LandingSnapshot
        {
            Stage = stage,
            Pad = padLanding,
            Usage = runwayUsage,
            Airbase = airbase,
            PadPoint = pad != null ? pad.point : null,
            HasTarget = !padLanding && phase != LandingPhase.Rollout && hudTarget > 0f,
            TargetSpeed = hudTarget,
            TouchdownS = touchdownTime,
        };
        return true;
    }

    public bool Begin(Aircraft candidate, out string message)
    {
        Reset();
        aircraft = candidate;
        parameters = candidate.GetAircraftParameters();
        padLanding = !(candidate.autopilot is AutopilotPlane);
        bookLandingSpeed = AutopilotLandPolicy.AdjustedLandingSpeed(
            candidate.GetMass(), candidate.definition.aircraftInfo.maxWeight, parameters.landingSpeed);
        SampleSeverity(baseline: true);
        adjustedLandingSpeed = bookLandingSpeed * LandingEnergy.SpeedScale(severity);
        patternLeg = CarrierLeg.Upwind;
        patternSide = 1f;
        patternLegSince = 0f;

        if (padLanding)
        {
            if (!GroundOpsController.TryReservePad(candidate, out airbase, out pad))
            {
                message = "Autopilot: no landing pad available";
                Reset();
                return false;
            }
        }
        else
        {
            float minSize = parameters.verticalLanding ? candidate.definition.length : parameters.takeoffDistance;
            float landSpeed = parameters.verticalLanding ? 0f : adjustedLandingSpeed;
            bool hook = candidate.weaponManager != null && candidate.weaponManager.HasTailHook();
            if (!GroundOpsController.TryReserveRunway(candidate, minSize, landSpeed, hook, out airbase, out runwayUsage))
            {
                message = "Autopilot: no landing runway available";
                Reset();
                return false;
            }
            carrier = airbase.AttachedAirbase;
        }

        storedFlightAssist = candidate.flightAssist;
        ControlsFilter filter = candidate.GetControlsFilter();
        storedAutoHover = filter != null && filter.IsAutoHoverEnabled();
        candidate.SetFlightAssist(true);
        if (!padLanding && filter != null) filter.SetAutoHover(false);

        hoverTargetHeight = padLanding ? 45f : 10f;
        phase = padLanding ? LandingPhase.PadApproach : OpeningPhase();
        message = padLanding ? "Autopilot: landing at " + MfdAirbaseFormatter.Format(airbase) : "Autopilot: " + runwayUsage.GetName();
        return true;
    }

    public LandingOutcome Step(out string message)
    {
        message = null;
        SampleSeverity(baseline: false);
        switch (phase)
        {
            case LandingPhase.Pattern: return FlyPattern(out message);
            case LandingPhase.Join: return FlyJoin(out message);
            case LandingPhase.Final: return FlyFinal(out message);
            case LandingPhase.Approach: return FlyApproach(out message);
            case LandingPhase.HoverTouchdown: return FlyHoverTouchdown(out message);
            case LandingPhase.Rollout: return Rollout(out message);
            case LandingPhase.PadApproach: return FlyToPad(out message);
            case LandingPhase.PadDescent: return DescendToPad(out message);
            default: return LandingOutcome.Failed;
        }
    }

    public void RestoreControlsAndRelease()
    {
        Aircraft local = aircraft;
        bool landed = local != null && local.IsLanded();
        ControlsFilter filter = local != null ? local.GetControlsFilter() : null;
        if (filter != null)
        {
            if (local.flightAssist != storedFlightAssist) local.SetFlightAssist(storedFlightAssist);
            if (!landed) filter.SetAutoHover(storedAutoHover);
        }
        if (padRegistered)
        {
            padRegistered = false;
            GroundOpsController.DeregisterPad(pad, local);
        }
        Reset();
    }

    public void Reset()
    {
        aircraft = null;
        parameters = null;
        airbase = null;
        pad = null;
        runwayUsage = default;
        phase = LandingPhase.None;
        adjustedLandingSpeed = 0f;
        hudTarget = 0f;
        alignedTime = 0f;
        touchdownTime = 0f;
        hoverTargetHeight = 0f;
        timeOnGround = 0f;
        lastRunwayCheck = 0f;
        reachedFinal = false;
        padRegistered = false;
        storedFlightAssist = false;
        storedAutoHover = false;
        padLanding = false;
        carrier = false;
        glideslopeCorrection = Vector3.zero;
        patternLeg = CarrierLeg.Upwind;
        patternSide = 1f;
        patternLegSince = 0f;
        bookLandingSpeed = 0f;
        severity = 0f;
        startHitPoints = 0f;
        nextSeveritySample = 0f;
    }

    private LandingPhase OpeningPhase()
    {
        if (!carrier) return LandingPhase.Join;
        Vector3 dir = runwayUsage.GetDirection();
        GlobalPosition touchdown = runwayUsage.GetTouchdownPoint();
        Vector3 to = touchdown - aircraft.GlobalPosition();
        to.y = 0f;
        float heading = Vector3.Angle(aircraft.transform.forward, dir);
        if (CarrierPattern.DirectFinal(to.magnitude, heading)) return LandingPhase.Final;
        Vector3 right = Vector3.Cross(Vector3.up, dir.normalized);
        patternSide = CarrierPattern.PatternSide(Vector3.Dot(to, -right));
        patternLeg = CarrierLeg.Upwind;
        patternLegSince = Time.timeSinceLevelLoad;
        return LandingPhase.Pattern;
    }

    private void SampleSeverity(bool baseline)
    {
        if (!baseline && Time.timeSinceLevelLoad < nextSeveritySample) return;
        nextSeveritySample = Time.timeSinceLevelLoad + 1f;
        severity = GroundOpsController.SampleSeverity(aircraft, baseline, ref startHitPoints);
        adjustedLandingSpeed = bookLandingSpeed * LandingEnergy.SpeedScale(severity);
    }

    private LandingOutcome FlyPattern(out string message)
    {
        if (!RunwayStillUsable(out message)) return LandingOutcome.Failed;
        Vector3 dir = runwayUsage.GetDirection();
        GlobalPosition touchdown = runwayUsage.GetTouchdownPoint();
        CarrierPattern.Gate(patternLeg, dir.x, dir.z, patternSide, out float gx, out float gy, out float gz);
        Vector3 gate = touchdown.ToLocalPosition() + new Vector3(gx, gy, gz);
        GlobalPosition aim = gate.ToGlobalPosition();
        Vector3 toGate = aim - aircraft.GlobalPosition();
        float heading = Vector3.Angle(aircraft.transform.forward, toGate);
        ControlInputs inputs = aircraft.GetInputs();
        float target = parameters.cornerSpeed;
        hudTarget = target;
        LandingEnergy.Result energy = LandingEnergy.Compute(
            aircraft.speed, target, adjustedLandingSpeed, parameters.cruiseThrottle,
            aircraft.radarAlt, false, false, true, severity);
        inputs.throttle = energy.Throttle;
        inputs.brake = energy.Brake;
        aircraft.autopilot.AutoAim(aim, false, false, false, 0.9f,
            LandingEnergy.BankLimit(135f, severity), true,
            parameters.turningRadius * 3f * 0.05f, Vector3.zero);

        if (CarrierPattern.ShouldAdvance(toGate.magnitude, heading, Time.timeSinceLevelLoad - patternLegSince))
        {
            patternLeg = CarrierPattern.Next(patternLeg);
            patternLegSince = Time.timeSinceLevelLoad;
            if (patternLeg == CarrierLeg.Final) phase = LandingPhase.Final;
        }
        return LandingOutcome.Continue;
    }

    private LandingOutcome FlyJoin(out string message)
    {
        if (!RunwayStillUsable(out message)) return LandingOutcome.Failed;
        Vector3 direction = runwayUsage.GetDirection().normalized;
        GlobalPosition aim = runwayUsage.GetGlideslopeAimpoint(aircraft, parameters.turningRadius * 3f, 30f).ToGlobalPosition();
        Vector3 toAim = aim - aircraft.GlobalPosition();
        float offset = (Mathf.Sin((Vector3.Angle(toAim, direction) - 90f) * Mathf.Deg2Rad) + 1f) * parameters.turningRadius * 2f;
        aim += Vector3.RotateTowards(-direction * offset, -toAim, Mathf.PI * 0.5f, 0f);

        float target = parameters.cornerSpeed + FastMath.Distance(aircraft.GlobalPosition(), aim) * 0.02f;
        hudTarget = target;
        ControlInputs inputs = aircraft.GetInputs();
        LandingEnergy.Result energy = LandingEnergy.Compute(
            aircraft.speed, target, adjustedLandingSpeed, parameters.cruiseThrottle,
            aircraft.radarAlt, false, false, carrier, severity);
        inputs.throttle = energy.Throttle;
        inputs.brake = energy.Brake;
        aircraft.autopilot.AutoAim(aim, false, false, false, 0.9f,
            LandingEnergy.BankLimit(135f, severity), true,
            parameters.turningRadius * 3f * 0.05f, Vector3.zero);

        if (FastMath.InRange(aim, aircraft.GlobalPosition(), parameters.turningRadius) &&
            Vector3.Dot(aircraft.transform.forward, toAim) < 0f)
            phase = LandingPhase.Final;
        return LandingOutcome.Continue;
    }

    private LandingOutcome FlyFinal(out string message)
    {
        if (!RunwayStillUsable(out message)) return LandingOutcome.Failed;
        GlobalPosition touchdown = runwayUsage.GetTouchdownPoint();
        float distance = FastMath.Distance(touchdown, aircraft.cockpit.xform.GlobalPosition());
        GlobalPosition aim = runwayUsage.GetGlideslopeAimpoint(aircraft, parameters.turningRadius * 3f, 30f).ToGlobalPosition();
        if (FastMath.InRange(aim, aircraft.GlobalPosition(), parameters.turningRadius * 0.5f)) reachedFinal = true;
        if (reachedFinal) aim = touchdown + distance * 0.05f * Vector3.up;

        float target = adjustedLandingSpeed + 0.015f * Mathf.Max(distance - 500f, 0f);
        hudTarget = target;
        ControlInputs inputs = aircraft.GetInputs();
        LandingEnergy.Result energy = LandingEnergy.Compute(
            aircraft.speed, target, adjustedLandingSpeed, parameters.cruiseThrottle,
            aircraft.radarAlt, false, false, carrier, severity);
        inputs.throttle = energy.Throttle;
        inputs.brake = energy.Brake;
        aircraft.autopilot.AutoAim(aim, false, false, false, 1.1f,
            LandingEnergy.BankLimit(135f, severity), false, distance * 0.05f, Vector3.zero);

        if (Vector3.Angle(touchdown - aircraft.GlobalPosition(), aircraft.transform.forward) <
            AutopilotLandPolicy.AlignmentDegrees)
        {
            alignedTime += Time.fixedDeltaTime;
            if (alignedTime > AlignmentHoldSeconds) phase = LandingPhase.Approach;
        }
        else alignedTime = 0f;
        return LandingOutcome.Continue;
    }

    private LandingOutcome FlyApproach(out string message)
    {
        if (!RunwayStillUsable(out message)) return LandingOutcome.Failed;
        if (aircraft.gearState == LandingGear.GearState.LockedRetracted) aircraft.SetGear(true);

        GlobalPosition touchdown = runwayUsage.GetTouchdownPoint();
        float distance = FastMath.Distance(touchdown, aircraft.GlobalPosition());
        if (aircraft.radarAlt < 0.1f)
        {
            phase = LandingPhase.Rollout;
            timeOnGround = 0f;
            return LandingOutcome.Continue;
        }

        ControlsFilter filter = aircraft.GetControlsFilter();
        float runwaySpeed = runwayUsage.Runway.GetVelocity().magnitude;
        if (touchdownTime < 10f)
        {
            GlobalPosition nearest = runwayUsage.GetNearestGlideslopePoint(
                aircraft.GlobalPosition(), aircraft.definition.spawnOffset.y, touchdownTime);
            Vector3 delta = aircraft.GlobalPosition() - nearest;
            if (glideslopeCorrection == Vector3.zero)
                glideslopeCorrection = new Vector3(0f, Mathf.Clamp(delta.y, -1f, 1f), 0f);
            else
                glideslopeCorrection += new Vector3(
                    Mathf.Clamp(delta.x, -4f, 4f) * 0.2f,
                    Mathf.Clamp(delta.y, -1f, 1f) * 0.2f,
                    Mathf.Clamp(delta.z, -4f, 4f) * 0.2f) * Time.fixedDeltaTime;
        }
        else glideslopeCorrection = Vector3.zero;

        Vector3 toTouchdown = touchdown - aircraft.GlobalPosition();
        float closing = Vector3.Dot(aircraft.rb.linearVelocity - runwayUsage.Runway.GetVelocity(), toTouchdown.normalized);
        touchdownTime = closing <= 0.01f ? 30f : Mathf.Min(distance / closing, 30f);

        GlobalPosition aim = runwayUsage.GetNearestGlideslopePoint(
            aircraft.GlobalPosition() + aircraft.transform.forward * (200f + distance * 0.2f),
            aircraft.definition.spawnOffset.y, touchdownTime) - glideslopeCorrection;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.GetWind(aircraft.GlobalPosition()) : Vector3.zero;
        float forwardAirspeed = Vector3.Dot(aircraft.transform.forward, aircraft.rb.linearVelocity - wind);
        ControlInputs inputs = aircraft.GetInputs();
        bool flare = touchdownTime < 5f;
        hudTarget = adjustedLandingSpeed + 5f;
        LandingEnergy.Result energy = LandingEnergy.Compute(
            forwardAirspeed, adjustedLandingSpeed + 5f, adjustedLandingSpeed, parameters.cruiseThrottle,
            aircraft.radarAlt, flare, false, carrier, severity);
        inputs.throttle = energy.Throttle;
        inputs.brake = energy.Brake;

        if (parameters.verticalLanding)
        {
            float targetSpeed = Mathf.Sqrt(runwaySpeed * runwaySpeed + 3f * distance);
            float speedError = aircraft.speed - Mathf.Max(targetSpeed, parameters.shortLandingSpeed);
            float glideError = runwayUsage.GetGlideslopeError(aircraft, touchdownTime);
            inputs.customAxis1 = aircraft.speed > 130f ? 0f : 0.35f - speedError * 0.1f;
            float throttle = 0.8f - speedError * 0.05f + Scalar.Clamp(0.5f - glideError * 0.1f, 0f, 1f);
            if (filter != null && filter.ReverseThrust && speedError > 10f) throttle = 1f;
            throttle = Mathf.Max(throttle, 0.6f);
            if (aircraft.speed > 130f) throttle = 0f;
            if (touchdownTime < 10f) throttle = Mathf.Max(0.8f - glideError * 0.05f, 0.6f);
            inputs.throttle = Mathf.Clamp01(throttle);
            if (touchdownTime < 4f)
            {
                hoverTargetHeight = 15f;
                if (filter != null) filter.SetAutoHover(true);
                phase = LandingPhase.HoverTouchdown;
                return LandingOutcome.Continue;
            }
        }

        bool arrestor = runwayUsage.Runway.Arrestor && aircraft.weaponManager != null && aircraft.weaponManager.HasTailHook();
        if (touchdownTime < (parameters.verticalLanding ? 1f : 2f) && !arrestor)
        {
            inputs.throttle = 0f;
            aim += Vector3.up * 5f;
        }
        aircraft.autopilot.AutoAim(aim, true, true, touchdownTime < 5f, 1.01f,
            LandingEnergy.BankLimit(65f, severity), false, 0f, Vector3.zero);
        return LandingOutcome.Continue;
    }

    private LandingOutcome FlyHoverTouchdown(out string message)
    {
        message = null;
        if (aircraft.radarAlt < 0.5f)
        {
            phase = LandingPhase.Rollout;
            timeOnGround = 0f;
            return LandingOutcome.Continue;
        }
        if (Vector3.Dot(aircraft.cockpit.xform.forward, runwayUsage.GetEnd().position - aircraft.transform.position) < 0f)
        {
            message = "Autopilot: missed the runway";
            return LandingOutcome.Failed;
        }

        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter != null && !filter.IsAutoHoverEnabled())
        {
            filter.SetAutoHover(true);
            aircraft.SetFlightAssist(false);
        }

        Vector3 direction = runwayUsage.GetDirection().normalized;
        GlobalPosition point = runwayUsage.Runway.GetNearestPoint(aircraft.transform, false).ToGlobalPosition();
        if (Vector3.Dot(aircraft.cockpit.xform.forward, runwayUsage.GetTouchdownPoint() - aircraft.GlobalPosition()) < 0f)
            hoverTargetHeight -= 4f * Time.fixedDeltaTime;
        else
            hoverTargetHeight = 10f;
        aircraft.autopilot.Hover(point, hoverTargetHeight, direction);
        return LandingOutcome.Continue;
    }

    private LandingOutcome Rollout(out string message)
    {
        message = null;
        timeOnGround += Time.fixedDeltaTime;
        ControlInputs inputs = aircraft.GetInputs();
        LandingEnergy.Result energy = LandingEnergy.Compute(
            aircraft.speed, 0f, adjustedLandingSpeed, 0f,
            aircraft.radarAlt, false, true, carrier, severity);
        inputs.throttle = 0f;
        inputs.brake = Mathf.Max(AutopilotLandPolicy.BrakeRamp(timeOnGround), energy.Brake);
        inputs.customAxis1 = 1f;

        Vector3 direction = runwayUsage.GetDirection().normalized;
        Vector3 ahead = runwayUsage.Runway.GetNearestPoint(aircraft.transform.position, false) + direction * 100f;
        ahead.y = aircraft.transform.position.y;
        aircraft.autopilot.AutoAim(ahead.ToGlobalPosition(), false, true, true, 1.01f, 5f, false, 0f, Vector3.zero);

        if (AutopilotLandPolicy.Stopped(aircraft.speed, aircraft.radarAlt))
        {
            message = "Autopilot: landed, brakes set";
            return LandingOutcome.Landed;
        }
        return LandingOutcome.Continue;
    }

    private LandingOutcome FlyToPad(out string message)
    {
        message = null;
        if (pad == null || !pad.IsAvailable())
        {
            message = "Autopilot: landing pad unavailable";
            return LandingOutcome.Failed;
        }
        GlobalPosition approach = pad.GetApproachPoint(aircraft);
        if (!padRegistered && FastMath.InRange(approach, aircraft.GlobalPosition(), 200f))
        {
            if (aircraft.gearState == LandingGear.GearState.LockedRetracted) aircraft.SetGear(true);
            pad.RegisterLanding(aircraft);
            padRegistered = true;
            phase = LandingPhase.PadDescent;
            return LandingOutcome.Continue;
        }
        Vector3 toApproach = approach - aircraft.GlobalPosition();
        toApproach.y = 0f;
        aircraft.autopilot.AutoAim(approach, hoverTargetHeight, approach - aircraft.GlobalPosition(),
            pad.GetVelocity(), toApproach.magnitude > 200f);
        return LandingOutcome.Continue;
    }

    private LandingOutcome DescendToPad(out string message)
    {
        message = null;
        if (pad == null || !pad.IsAvailable())
        {
            message = "Autopilot: landing pad unavailable";
            return LandingOutcome.Failed;
        }
        GlobalPosition destination = pad.point.position.ToGlobalPosition();
        if (aircraft.radarAlt < 0.2f)
        {
            ControlInputs inputs = aircraft.GetInputs();
            inputs.brake = 1f;
            inputs.throttle = 0f;
            inputs.pitch = 0f;
            inputs.yaw = 0f;
            inputs.roll = 0f;
            aircraft.FilterInputs();
            if (aircraft.speed < 1f)
            {
                message = "Autopilot: landed, brakes set";
                return LandingOutcome.Landed;
            }
            return LandingOutcome.Continue;
        }

        Vector3 toPad = destination - aircraft.GlobalPosition();
        toPad.y = 0f;
        hoverTargetHeight = toPad.magnitude < 15f ? hoverTargetHeight - 3f * Time.fixedDeltaTime : 30f;

        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter != null && !filter.IsAutoHoverEnabled() &&
            FastMath.InRange(destination, aircraft.GlobalPosition(), 200f))
        {
            filter.SetAutoHover(true);
            aircraft.SetFlightAssist(false);
        }
        if (filter != null && filter.IsAutoHoverEnabled())
        {
            Unit attached;
            Vector3 direction = airbase != null && airbase.TryGetAttachedUnit(out attached)
                ? attached.transform.forward
                : -pad.point.forward;
            aircraft.autopilot.Hover(destination, hoverTargetHeight, direction);
        }
        else
        {
            aircraft.autopilot.AutoAim(destination, hoverTargetHeight,
                pad.point.position - aircraft.transform.position, pad.GetVelocity(),
                toPad.magnitude > 200f);
        }
        return LandingOutcome.Continue;
    }

    private bool RunwayStillUsable(out string message)
    {
        message = null;
        if (airbase == null || Time.timeSinceLevelLoad - lastRunwayCheck < RunwayRecheckSeconds) return true;
        lastRunwayCheck = Time.timeSinceLevelLoad;
        float minSize = parameters.verticalLanding ? 0f : parameters.takeoffDistance;
        float landSpeed = parameters.verticalLanding ? 0f : adjustedLandingSpeed;
        bool hook = aircraft.weaponManager != null && aircraft.weaponManager.HasTailHook();
        if (GroundOpsController.IsRunwaySuitable(runwayUsage.Runway, minSize, landSpeed, hook)) return true;
        message = "Autopilot: runway unavailable";
        return false;
    }
}
