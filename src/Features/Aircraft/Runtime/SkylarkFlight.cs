using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

[DefaultExecutionOrder(-100)]
internal sealed class SkylarkFlightMode : MonoBehaviour
{
    private const float HoverAlt = 1.5f, PlaneSeedSpeed = 60f;
    private const float DroneMaxTilt = 60f, DroneForwardSpeed = 34f, DroneReverseSpeed = 22f, DroneSideSpeed = 28f;
    private const float DroneAttitudeP = 44f, DroneAttitudeD = 13f, DroneMaxTiltAccel = 45f;
    private const float DroneYawRate = 2.2f, DroneYawGain = 7f, DroneMaxYawAccel = 12f;
    // Share of the wanted sideways acceleration pushed straight onto the body, so moves start before the airframe has tilted.
    private const float DroneDirectShare = .45f, NozzleSlew = 150f, PlaneNozzleSlew = 60f;
    private const float DroneStickDeadzone = .055f, DroneThrottleDeadband = .07f;
    private const float DroneClimbSpeed = 22f, DroneDescentSpeed = 12f, DroneVertGain = 3f, DroneHorizGain = 3.2f;
    private const float DroneHoverReserve = .96f, DroneMinHorizontalAccel = 1.5f;
    // Hold: once braked below the latch speed, pull back to the latched point; gains sit well under the velocity loop.
    private const float HoldLatchSpeed = .6f, HoldLatchClimb = .6f, HoldPosGain = .7f, HoldPosMaxSpeed = 3f, HoldAltGain = 1.2f, HoldAltMaxSpeed = 2f;
    private const float AxisLockFrom = .2f, AxisLockTo = .4f, PlaneLiftMargin = 1f;
    // DRONE asked for above this is armed first: the fans swing past vertical toward reverse at full power (fan brake), keep
    // carrying only the weight the wing no longer lifts, and the mode changes once the aircraft is down to this speed.
    // The brake stops at 170 deg: the game reads the thrust swivel as a signed angle, and exactly 180 can flip to forward thrust.
    private const float DroneConvertSpeed = 50f;
    internal const float BrakeSwivelLimit = 170f, CruiseSwivelLimit = 90f;
    private const float SwivelSyncInterval = .12f, SwivelSyncStep = 5f;

    private static readonly string[] Names = { "DRONE", "PLANE" };
    private static bool hinted;
    private Aircraft aircraft;
    private DuctedThrustSystem propulsion;
    private SkylarkDrive drive;
    private SkylarkDamage damage;
    private Turbofan engine;
    private AnimationCurve availableThrust;
    private ControlInputs inputs;
    private PilotBaseState commandSource;
    private Vector3 stick, fanMix;
    private Vector2 attitudeTrim;
    private bool seeded, holdingPlanar, holdingAltitude;
    private Vector3 holdPoint;
    private float pilotThrottle, collectiveTrim, mixAuthority, collectiveCommand, holdAltitude, lastDroneStep, planeFloor, planeSince = -100f;
    private float remoteSwivelLimit = CruiseSwivelLimit, sentSwivelLimit = CruiseSwivelLimit, nextSwivelSync;

    internal VectorMode Mode { get; private set; }
    internal float Angle => propulsion.angle;
    internal float CommandedAngle { get; private set; }
    internal bool DroneArmed { get; private set; }
    internal bool Holding => Mode == VectorMode.Drone && holdingPlanar && holdingAltitude && Time.fixedTime - lastDroneStep < .1f;
    internal float MirroredSwivelLimit =>
        propulsion != null && GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled
            ? Mathf.Clamp(propulsion.swivelLimit, CruiseSwivelLimit, BrakeSwivelLimit)
            : remoteSwivelLimit;
    internal static string Name(VectorMode mode) => Names[(int)mode];

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        drive = GetComponent<SkylarkDrive>();
        damage = GetComponent<SkylarkDamage>();
        engine = GetComponentInChildren<Turbofan>();
        availableThrust = propulsion.thrustAtAirspeed;
        inputs = aircraft.GetInputs();
        foreach (LandingGear gear in GetComponentsInChildren<LandingGear>(true)) gear.onGearBreak += Broke;
        aircraft.onSpawnedInPosition += GroundStartOnPad;
    }

    // Stock OnStartClient reads radarAlt right after this event: above spawnOffset + 1 it air-starts (gear stowed, throttle .6),
    // and a Skylark stowed on a pad drops onto its belly and sheds the parts holding the legs. A hangar or pad spawn is a ground start.
    private void GroundStartOnPad()
    {
        Hangar hangar = aircraft.NetworkspawningHangar;
        if (hangar == null || aircraft.radarAlt <= aircraft.definition.spawnOffset.y + 1f) return;
        AircraftModule.Log?.LogWarning("[Skylark] " + hangar.name + " spawn read as airborne (radar alt " + aircraft.radarAlt.ToString("0.0") + " m); starting on the ground");
        aircraft.radarAlt = 0f;
    }

    private void OnDisable()
    {
        remoteSwivelLimit = CruiseSwivelLimit;
        sentSwivelLimit = CruiseSwivelLimit;
        nextSwivelSync = 0f;
    }

    internal void SetRemoteSwivelLimit(float degrees)
    {
        remoteSwivelLimit = Mathf.Clamp(degrees, CruiseSwivelLimit, BrakeSwivelLimit);
        if (propulsion != null && !GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled)
            propulsion.swivelLimit = remoteSwivelLimit;
    }

    private void SyncSwivelLimit(float limit)
    {
        float clamped = Mathf.Clamp(limit, CruiseSwivelLimit, BrakeSwivelLimit);
        bool boundary = (clamped <= CruiseSwivelLimit + .5f && sentSwivelLimit > CruiseSwivelLimit + .5f) ||
            (clamped >= BrakeSwivelLimit - .5f && sentSwivelLimit < BrakeSwivelLimit - .5f);
        if (!boundary && Mathf.Abs(clamped - sentSwivelLimit) < SwivelSyncStep) return;
        float now = Time.unscaledTime;
        if (now < nextSwivelSync) return;
        sentSwivelLimit = clamped;
        nextSwivelSync = now + SwivelSyncInterval;
        SkylarkNet.Request(aircraft, SkylarkNet.SwivelAction, (byte)Mathf.RoundToInt(clamped));
    }

    private void Broke(LandingGear gear)
    {
        Collider contact = gear.contactCollider;
        UnitPart owner = contact != null && contact.attachedRigidbody != null ? contact.attachedRigidbody.GetComponentInParent<UnitPart>() : null;
        AircraftModule.Log?.LogWarning("[Skylark] gear " + gear.name + " broke: contact " + (contact != null ? contact.name + " layer " + contact.gameObject.layer : "none")
            + (owner != null && owner.parentUnit == aircraft ? " (own airframe)" : "") + ", fold " + gear.foldAmount.ToString("0.00")
            + ", hinge " + gear.gearHinge.localEulerAngles.x.ToString("0") + ", alt " + aircraft.radarAlt.ToString("0.0") + ", state " + aircraft.gearState);
    }

    internal void Set(VectorMode mode, bool announce = true)
    {
        if (mode == Mode && seeded) return;
        if (seeded && mode == VectorMode.Plane) { planeSince = Time.fixedTime; ClearFlyByWireTrim(); }
        seeded = true;
        Mode = mode;
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        mixAuthority = 0f;
        propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        if (announce) SkylarkControl.Say("MODE: " + Names[(int)mode]);
    }

    internal void Toggle() => Request(Mode == VectorMode.Drone || DroneArmed ? VectorMode.Plane : VectorMode.Drone);

    internal void Request(VectorMode mode)
    {
        if (mode == VectorMode.Drone && Mode != VectorMode.Drone && aircraft.speed > DroneConvertSpeed)
        {
            DroneArmed = true;
            SkylarkControl.Say("DRONE ARMED. FAN BRAKE TO " + Mathf.RoundToInt(DroneConvertSpeed * 3.6f) + " KM/H");
            return;
        }
        bool cancelled = DroneArmed && mode == Mode;
        DroneArmed = false;
        if (cancelled) SkylarkControl.Say("MODE: " + Names[(int)mode]);
        Set(mode);
    }

    internal void CaptureCommand(Vector3 rawAxes)
    {
        if (aircraft.pilots.Length == 0) return;
        PilotBaseState source = aircraft.pilots[0].currentState;
        if (!(source is PilotPlayerState)
            ) return;

        commandSource = source;
        stick = new Vector3(Shape(rawAxes.z, DroneStickDeadzone), Shape(rawAxes.y, DroneStickDeadzone), Shape(rawAxes.x, DroneStickDeadzone));
        stick.y *= Mathf.Abs(stick.y) * .5f + .5f;
        float throttle = inputs.throttle;
        if (source is PilotPlayerState player)
        {
            throttle = player.simulatedThrottle;
            if (PlayerSettings.throttleUseNegative) throttle = .5f * (throttle + 1f);
            if (aircraft.GetAircraftParameters().takeoffDistance == 0f && PlayerSettings.invertCollective) throttle = 1f - throttle;
        }
        pilotThrottle = Mathf.Clamp01(throttle);
    }

    private void FixedUpdate()
    {
        mixAuthority = planeFloor = 0f;
        if (aircraft.disabled)
        {
            DroneArmed = false;
            remoteSwivelLimit = CruiseSwivelLimit;
            propulsion.swivelLimit = CruiseSwivelLimit;
            if (GameManager.IsLocalAircraft(aircraft)) SyncSwivelLimit(CruiseSwivelLimit);
            return;
        }
        if (!GameManager.IsLocalAircraft(aircraft))
        {
            DroneArmed = false;
            propulsion.swivelLimit = remoteSwivelLimit;
            return;
        }
        if (!seeded) Seed();
        if (SkylarkControl.FansHeld)
        {
            if (propulsion.mode == DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Forward;
            DroneArmed = false;
            propulsion.swivelLimit = CruiseSwivelLimit;
            SyncSwivelLimit(CruiseSwivelLimit);
            return;
        }

        if (DroneArmed && aircraft.speed < DroneConvertSpeed)
        {
            DroneArmed = false;
            Set(VectorMode.Drone);
        }
        if (propulsion.mode != DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        ControlsFilter filter = aircraft.GetControlsFilter();
        float altitude = aircraft.radarAlt;
        if (Mode == VectorMode.Plane)
        {
            if (DroneArmed)
            {
                CommandAngle(BrakeAngle());
                planeFloor = 1f;
                if (aircraft.IsAutoHoverEnabled()) filter.SetAutoHover(false);
                return;
            }
            CommandAngle(PlaneAngle());
            if (aircraft.IsAutoHoverEnabled()) filter.SetAutoHover(false);
            return;
        }
        Rigidbody body = aircraft.CockpitRB();
        if (body == null)
        {
            CommandAngle(90f);
            return;
        }
        Vector3 relativeVelocity = body.linearVelocity - SurfaceVelocity(altitude);
        if (aircraft.IsAutoHoverEnabled() || !aircraft.LocalSim || commandSource == null || aircraft.pilots[0].currentState != commandSource)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            CommandAngle(90f);
            return;
        }
        ApplyDroneFlight(body, relativeVelocity, altitude);
    }

    private void ApplyDroneFlight(Rigidbody body, Vector3 relativeVelocity, float altitude)
    {
        float fanCap = damage != null ? damage.FanThrustCapacity : 1f;
        if (!aircraft.Ignition || drive.Dry && drive.Charge <= 0f || fanCap <= .01f)
        {
            CommandAngle(90f);
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }
        bool airborne = altitude > .35f;
        float dt = Time.fixedDeltaTime;
        // Any frame spent outside drone flight (plane, fans held, auto hover, engine off) drops the holds.
        if (Time.fixedTime - lastDroneStep > dt * 1.5f || !airborne) holdingPlanar = holdingAltitude = false;
        lastDroneStep = Time.fixedTime;
        Vector3 surfaceVelocity = body.linearVelocity - relativeVelocity;
        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < .001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);
        float g = Physics.gravity.magnitude;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float nominalThrust = availableThrust.Evaluate(aircraft.speed) * fanCap;
        float driveScale = drive.FanThrustScale;

        Vector3 command = new Vector3(stick.x, 0f, stick.z);
        float sideAbs = Mathf.Abs(command.x), forwardAbs = Mathf.Abs(command.z);
        // Axis lock: a minor stick component well under the major one is dropped, so moves stay on axis.
        command.x *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, sideAbs / Mathf.Max(forwardAbs, .001f));
        command.z *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, forwardAbs / Mathf.Max(sideAbs, .001f));
        command = Vector3.ClampMagnitude(command, 1f);
        Vector3 desiredVelocity = heading * (command.z * (command.z >= 0f ? DroneForwardSpeed : DroneReverseSpeed)) + right * (command.x * DroneSideSpeed);
        Vector3 planarVelocity = Vector3.ProjectOnPlane(relativeVelocity, Vector3.up);
        if (command.sqrMagnitude > 0f) holdingPlanar = false;
        else if (airborne && !holdingPlanar && planarVelocity.magnitude < HoldLatchSpeed) { holdingPlanar = true; holdPoint = body.position; }
        if (holdingPlanar)
        {
            holdPoint += surfaceVelocity * dt;
            desiredVelocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - body.position, Vector3.up) * HoldPosGain, HoldPosMaxSpeed);
        }
        Vector3 planarError = desiredVelocity - planarVelocity;
        float maxTilt = Mathf.Lerp(12f, DroneMaxTilt, Mathf.InverseLerp(.35f, 5f, altitude)) * Mathf.Lerp(1f, .5f, Mathf.InverseLerp(30f, 60f, aircraft.speed));

        float reservedAccel = nominalThrust * Mathf.Min(1f, driveScale) * DroneHoverReserve / mass;
        float horizontalBudget = Mathf.Sqrt(Mathf.Max(0f, reservedAccel * reservedAccel - g * g));
        float maxHorizontalAccel = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(DroneMinHorizontalAccel, horizontalBudget));
        Vector3 horizontalAccel = Vector3.ClampMagnitude(planarError * DroneHorizGain, maxHorizontalAccel);
        Vector3 desiredThrust = (Vector3.up * g + horizontalAccel).normalized;

        float forwardAccel = airborne ? Vector3.Dot(heading, horizontalAccel) : 0f;
        float vector = Mathf.Clamp(forwardAccel * 1.7f + Mathf.Abs(stick.y) * 4f, 0f, 15f);
        Vector3 desiredUp = Quaternion.AngleAxis(-vector, right) * desiredThrust;
        // Taxi: on the wheels forward stick tilts the nozzles back for push, fading out by 12 m/s; attitude is not compensated.
        if (!airborne) vector = Mathf.Max(vector, Mathf.Clamp01(stick.z) * 25f * Mathf.InverseLerp(12f, 6f, aircraft.speed));
        CommandAngle(90f - vector);
        float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 74f, propulsion.angle));
        if (authority <= 0f) return;

        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        fanMix = new Vector3(0f, stick.y, 0f);
        if (altitude > .12f && engine != null)
        {
            Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
            Vector3 tiltError = Vector3.Cross(up, desiredUp);

            if (Vector3.Dot(up, desiredUp) < 0f && tiltError.sqrMagnitude < .05f) tiltError = transform.forward;
            Vector3 tiltAccel = Vector3.ClampMagnitude(tiltError * DroneAttitudeP - tiltOmega * DroneAttitudeD, DroneMaxTiltAccel);
            float yawAccel = Mathf.Clamp((stick.y * DroneYawRate - currentYaw) * DroneYawGain, -DroneMaxYawAccel, DroneMaxYawAccel);
            float thrustAuthority = Mathf.InverseLerp(.06f, .55f, engine.GetThrustRatio());

            float differential = Mathf.Lerp(.14f, .07f, Mathf.InverseLerp(8f, 36f, aircraft.speed));

            float trimAuthority = Mathf.InverseLerp(10f, 30f, aircraft.speed) * thrustAuthority;
            Vector2 trimError = new Vector2(Vector3.Dot(tiltError, transform.right), -Vector3.Dot(tiltError, transform.forward));
            attitudeTrim = Vector2.ClampMagnitude(Vector2.Lerp(attitudeTrim, trimError * 1.2f, .65f * Time.fixedDeltaTime), .32f);
            fanMix.x = Mathf.Clamp(Vector3.Dot(tiltAccel, transform.right) * differential + attitudeTrim.x * trimAuthority, -1f, 1f);
            fanMix.y = Mathf.Clamp(yawAccel * .16f, -1f, 1f);
            fanMix.z = Mathf.Clamp(-Vector3.Dot(tiltAccel, transform.forward) * differential + attitudeTrim.y * trimAuthority, -1f, 1f);
            float stab = damage != null ? damage.HoverStability : 1f;
            body.AddTorque((tiltAccel + up * yawAccel) * (.28f * authority * thrustAuthority * stab), ForceMode.Acceleration);
            float push = horizontalAccel.magnitude;
            if (push > .01f)
            {
                // Only the part of the wanted push the airframe tilt does not give yet, never against the move.
                Vector3 along = horizontalAccel / push;
                float tiltPush = Vector3.Dot(Vector3.ProjectOnPlane(up, Vector3.up) * (g / Mathf.Max(.5f, up.y)), along);
                body.AddForce(along * (Mathf.Clamp(push - tiltPush, 0f, push) * DroneDirectShare * authority * thrustAuthority * stab), ForceMode.Acceleration);
            }
        }
        else attitudeTrim = Vector2.zero;

        float descent = Mathf.Lerp(.85f, DroneDescentSpeed, Mathf.InverseLerp(.4f, 19f, altitude));
        float climbStick = Shape((pilotThrottle - .5f) * 2f, DroneThrottleDeadband * 2f);
        float targetVertical = climbStick * (climbStick >= 0f ? DroneClimbSpeed : descent);
        if (climbStick != 0f) holdingAltitude = false;
        else if (airborne && !holdingAltitude && Mathf.Abs(relativeVelocity.y) < HoldLatchClimb) { holdingAltitude = true; holdAltitude = body.position.y; }
        if (holdingAltitude)
        {
            holdAltitude += surfaceVelocity.y * dt;
            targetVertical = Mathf.Clamp((holdAltitude - body.position.y) * HoldAltGain, -HoldAltMaxSpeed, HoldAltMaxSpeed);
        }
        float verticalError = targetVertical - relativeVelocity.y;
        float nozzleTilt = (90f - propulsion.angle) * Mathf.Deg2Rad;
        float verticalProjection = Mathf.Max(.45f, up.y * Mathf.Cos(nozzleTilt) + transform.forward.y * Mathf.Sin(nozzleTilt));
        float accelToCollective = mass / Mathf.Max(1f, nominalThrust * driveScale * verticalProjection);
        float demand = (g + Mathf.Clamp(verticalError * DroneVertGain, -9f, 10f)) * accelToCollective;
        if (airborne && demand + collectiveTrim > 0f && demand + collectiveTrim < 1f)
            collectiveTrim = Mathf.Clamp(collectiveTrim + verticalError * .055f * Time.fixedDeltaTime, -.2f, .2f);
        float collective = Mathf.Clamp01(demand + collectiveTrim);
        if (climbStick <= 0f) collective = Mathf.Lerp(collective, pilotThrottle * Mathf.Min(.65f, g * accelToCollective), Mathf.InverseLerp(.35f, .05f, altitude));
        mixAuthority = authority;
        collectiveCommand = Mathf.Lerp(pilotThrottle, collective, authority);
        ApplyDroneMix();
    }

    internal void ApplyDroneMix()
    {
        if (mixAuthority <= 0f && planeFloor <= 0f || aircraft.disabled || SkylarkControl.FansHeld || aircraft.IsAutoHoverEnabled()
            || commandSource == null || aircraft.pilots.Length == 0 || aircraft.pilots[0].currentState != commandSource) return;
        if (planeFloor > 0f)
        {
            inputs.throttle = Mathf.Max(inputs.throttle, planeFloor);
            return;
        }
        ClearFlyByWireTrim();
        inputs.pitch = Mathf.Lerp(inputs.pitch, fanMix.x, mixAuthority);
        inputs.yaw = Mathf.Lerp(inputs.yaw, fanMix.y, mixAuthority);
        inputs.roll = Mathf.Lerp(inputs.roll, fanMix.z, mixAuthority);
        inputs.throttle = collectiveCommand;
    }

    // The fly-by-wire winds up while the fan mix overwrites its output; a stored trim throws the nose up as PLANE takes over.
    private void ClearFlyByWireTrim()
    {
        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter == null || filter.flyByWire == null) return;
        filter.flyByWire.pitchAdjuster = filter.flyByWire.i = filter.flyByWire.rollTrim = 0f;
    }

    private const float AiFanAngle = 25f;
    private float aiAxis = 1f, heldAxis = float.NaN;

    // AI pilots fly the fans by the game's nozzle axis alone and put them flat long before the wing carries. Runs after
    // the AI's autopilot has filtered its inputs and only ever raises the fans. In combat the AI never writes the axis
    // again, so its own last value is kept apart from the raised one.
    internal void HoldAiFans()
    {
        if (aircraft.disabled || !aircraft.LocalSim || aircraft.Player != null || aircraft.IsAutoHoverEnabled()) return;
        if (inputs.customAxis1 != heldAxis) aiAxis = inputs.customAxis1;
        // The rear fans push from a metre above the balance point: flat at full power they force the nose down harder than the tail can hold it up.
        float raised = aircraft.radarAlt > 1f ? Mathf.Lerp(AiFanAngle, 0f, Mathf.InverseLerp(120f, 170f, aircraft.speed)) : 0f;
        inputs.customAxis1 = heldAxis = Mathf.Min(aiAxis, 1f - Mathf.Max(PlaneAngle(), raised) / propulsion.swivelLimit);
        // Even raised they win over the tail at three quarters power: a dive with the stick at the stop only ends with the power off.
        if (inputs.pitch < -.9f && aircraft.speed > 100f && aircraft.rb.linearVelocity.y < 0f) inputs.throttle = Mathf.Min(inputs.throttle, .2f);
        // The game taxis on half throttle; with these fans that is 17 m/s in the first bend and off the tarmac.
        if (aircraft.radarAlt < .3f && inputs.throttle <= .5f) inputs.throttle = Mathf.Min(inputs.throttle, aircraft.speed > 8f ? 0f : .3f);
    }

    internal Vector3 SurfaceVelocity(float altitude)
    {
        if (altitude > 18f) return Vector3.zero;
        RaycastHit hit = aircraft.hit;
        Rigidbody surface = hit.rigidbody;
        return surface != null ? surface.GetPointVelocity(hit.point) * (1f - Mathf.InverseLerp(8f, 18f, altitude)) : Vector3.zero;
    }

    private static float Shape(float input, float deadzone)
    {
        float amount = Mathf.InverseLerp(deadzone, 1f, Mathf.Abs(input));
        return Mathf.Sign(input) * amount * Mathf.Lerp(.8f, 1f, amount);
    }

    private void CommandAngle(float degrees)
    {
        bool braking = Mode == VectorMode.Plane && DroneArmed;
        // Past vertical only for the fan brake; afterwards the limit follows the fans back down so the game never snaps them to 90.
        propulsion.swivelLimit = braking ? BrakeSwivelLimit : Mathf.Clamp(propulsion.angle, CruiseSwivelLimit, BrakeSwivelLimit);
        SyncSwivelLimit(propulsion.swivelLimit);
        CommandedAngle = degrees;
        inputs.customAxis1 = 1f - degrees / propulsion.swivelLimit;
        // The game slews nozzles at 40 deg/s; step them ourselves first, keeping its 45 deg floor for slow, airborne flight.
        float floor = aircraft.radarAlt > 1f && aircraft.speed < propulsion.minSpeedForForward ? 45f : 0f;
        float slew = Mode == VectorMode.Plane && !braking ? PlaneNozzleSlew : NozzleSlew;
        propulsion.angle = Mathf.MoveTowards(propulsion.angle, Mathf.Clamp(Mathf.Max(degrees, floor), 0f, propulsion.swivelLimit), slew * Time.fixedDeltaTime);
    }

    // Fan brake: the fans hold up the weight the wing no longer carries and turn every other newton of thrust backward.
    private float BrakeAngle()
    {
        float wingLift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 85f, aircraft.speed));
        float unsupported = (1f - wingLift) * Mathf.Max(1f, aircraft.GetMass()) * Physics.gravity.magnitude * PlaneLiftMargin;
        float fanCap = damage != null ? damage.FanThrustCapacity : 1f;
        float thrust = availableThrust.Evaluate(aircraft.speed) * drive.FanThrustScale * fanCap;
        return Mathf.Min(BrakeSwivelLimit, 180f - Mathf.Asin(Mathf.Clamp01(unsupported / Mathf.Max(1f, thrust))) * Mathf.Rad2Deg);
    }

    private float PlaneAngle()
    {
        float wingLift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 85f, aircraft.speed));
        float nosedown = -Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        // Lowest nozzle angle that still carries the weight the wing does not, so the rest of the thrust pushes forward.
        float fanCap = damage != null ? damage.FanThrustCapacity : 1f;
        float thrust = availableThrust.Evaluate(aircraft.speed) * drive.FanThrustScale * fanCap * Mathf.Max(.5f, engine != null ? engine.GetThrustRatio() : 1f);
        float unsupported = (1f - wingLift) * Mathf.Max(1f, aircraft.GetMass()) * Physics.gravity.magnitude * PlaneLiftMargin;
        float holdAngle = Mathf.Asin(Mathf.Clamp01(unsupported / Mathf.Max(1f, thrust))) * Mathf.Rad2Deg;
        // DRONE->PLANE hand-over: throttle no longer means "hold", so for 3 s (fading by 6 s) floor it at what the unsupported weight needs.
        float handOver = Mathf.InverseLerp(planeSince + 6f, planeSince + 3f, Time.fixedTime);
        if (aircraft.radarAlt > .35f && handOver > 0f) planeFloor = handOver * Mathf.Clamp01(unsupported / Mathf.Max(1f, availableThrust.Evaluate(aircraft.speed)
            * drive.FanThrustScale * fanCap * Mathf.Sin(Mathf.Max(30f, propulsion.angle) * Mathf.Deg2Rad)));
        float lowSpeedAngle = Mathf.Clamp(holdAngle + nosedown * .5f * (1f - wingLift), 0f, 82f);
        // Weight-on-wheels duct FOD & ground-strike protection (like V-22 nacelle ground stop):
        // keep front ducts canted >= 28 deg near concrete so the shroud bottom stays >= 0.90 m off the runway during rolling takeoff/taxi.
        float groundFodFloor = Mathf.Lerp(28f, 0f, Mathf.InverseLerp(.8f, 2.5f, aircraft.radarAlt));
        if (aircraft.radarAlt < .35f) lowSpeedAngle = Mathf.Max(groundFodFloor, lowSpeedAngle * Mathf.InverseLerp(.45f, .9f, inputs.throttle));
        else lowSpeedAngle = Mathf.Max(lowSpeedAngle, groundFodFloor);
        // Not for AI pilots: they pull to the stop for a few degrees, and fans that jump along swing the nose up and down into the ground.
        float pull = aircraft.Player != null ? Mathf.Clamp01(-inputs.pitch) : 0f;

        float pullAssist = pull * Mathf.Lerp(30f, 45f, Mathf.InverseLerp(.75f, 1f, pull));
        return Mathf.Max(lowSpeedAngle, pullAssist);
    }

    internal static void ResetStatic() => hinted = false;

    private void Seed()
    {
        bool fast = aircraft.speed > PlaneSeedSpeed && aircraft.radarAlt > HoverAlt;
        Set(fast ? VectorMode.Plane : VectorMode.Drone, false);
        propulsion.angle = fast ? 0f : 90f;
        CommandAngle(propulsion.angle);
        if (!hinted)
        {
            hinted = true;
            SkylarkControl.Say("VS-4 " + Names[(int)Mode] + ". HOLD FLIGHT ASSIST TO SWITCH DRONE/PLANE", 6f);
        }
        if (SkylarkWeapons.LoadoutName(aircraft) == SkylarkWeapons.SilentLoadout) SkylarkNet.Request(aircraft, SkylarkNet.DriveAction, (byte)DriveMode.Ev);
    }
}

internal sealed class SkylarkAerodynamics : MonoBehaviour
{
    [SerializeField] private AeroPart[] parts;
    [SerializeField] private Collider[] skins;
    [SerializeField] private AeroPart[] skinOwners;

    internal static void Configure(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var component = aircraft.gameObject.AddComponent<SkylarkAerodynamics>();
        component.parts = aircraft.GetComponentsInChildren<AeroPart>(true);
        SkylarkHitbox[] hitboxes = aircraft.GetComponentsInChildren<SkylarkHitbox>(true);
        component.skins = new Collider[hitboxes.Length];
        component.skinOwners = new AeroPart[hitboxes.Length];
        for (int i = 0; i < hitboxes.Length; i++)
        {
            component.skins[i] = hitboxes[i].GetComponent<Collider>();
            component.skinOwners[i] = hitboxes[i].Owner;
        }
        foreach (AeroPart part in component.parts)
        {
            if (part.name == "rudder" || part.name == "elevator_L" || part.name == "aileron_L" || part.name == "aileron_R" || part.name == "vstab1" || part.name == "vstab2") continue;
            Transform lift = new GameObject(part.name + "_SkylarkLift").transform;
            lift.SetParent(part.transform, false);
            lift.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
            part.liftNormal = lift;
            part.airflowChanneling = 0f;
            if (part.name == "cockpit_R") part.SetWingArea(0f);
        }
        foreach (string side in new[] { "L", "R" })
        {
            float sign = side == "L" ? -1f : 1f;
            Surface("Wing_" + side, 2.1878808f, new Vector3(sign * 1.58968f, .27f, -.49087f));
            Surface("Flap_" + side, .1092f, new Vector3(sign * 1.095f, .27f, -1.35164f));
            Surface("Elevon_" + side, .4396f, new Vector3(sign * 2.115f, .27f, -1.53932f));
            Surface("Sidepod_" + side, 1.3502f, new Vector3(sign * 1.95497f, -.332f, -1.22615f));
            // Box-wing vertical tip endplates act as stabilizing vertical fins (measured YZ area 0.62 m^2 at Scale 1.15),
            // improving directional stability and reducing wingtip vortex drag rather than acting as horizontal surfaces.
            AeroPart endplate = nodes["Endplate_" + side].GetComponentInParent<AeroPart>(true);
            endplate.SetWingArea(.47f * SkylarkTemplate.Scale * SkylarkTemplate.Scale);
            endplate.LiftNormal.position = aircraft.transform.TransformPoint(new Vector3(sign * 3.41f, -.02f, -1.53f) * SkylarkTemplate.Scale);
            endplate.LiftNormal.rotation = Quaternion.LookRotation(aircraft.transform.forward, aircraft.transform.right);
        }
        void Surface(string name, float area, Vector3 center)
        {
            AeroPart part = nodes[name].GetComponentInParent<AeroPart>(true);
            part.SetWingArea(area * SkylarkTemplate.Scale * SkylarkTemplate.Scale);
            part.LiftNormal.position = aircraft.transform.TransformPoint(center * SkylarkTemplate.Scale);
        }
    }

    internal void Prepare(AeroPart part)
    {
        if (AirframeHitboxes.Marked(part)) part.centerOfLift = part.LiftNormal.InverseTransformDirection(part.LiftNormal.position - AirframeHitboxes.Centre(part));

        Bounds bounds = new Bounds(part.transform.position, Vector3.one * .02f);
        for (int i = 0; i < skins.Length; i++)
            if (skinOwners[i] == part && skins[i] != null && skins[i].enabled) bounds.Encapsulate(skins[i].bounds);
        part.collisionExtents = Vector3.Max(bounds.extents, Vector3.one * .01f);
    }
}

internal sealed class SkylarkGear : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private string[] legSides;
    [SerializeField] private LandingGear[] legGears;
    [SerializeField] private Transform[] hinges, unsprungs, braces;
    [SerializeField] private Transform[] upperScissors, lowerScissors, upperPivots, lowerPivots;
    [SerializeField] private Transform[] actBarrels, actRods, barrelTargets, rodTargets;
    [SerializeField] private float[] scissorLens;
    [SerializeField] private Transform[] doorStruts, doorLugs;

    private Quaternion[] braceRest;
    private Vector3[] braceAxis;
    private UnitPart[] legParts, doorParts;

    internal int LegCount => legGears != null ? legGears.Length : 0;
    internal int DoorActuatorCount => doorStruts != null ? doorStruts.Length : 0;

    internal static SkylarkGear Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var rig = aircraft.gameObject.AddComponent<SkylarkGear>();
        rig.aircraft = aircraft;
        return rig;
    }

    internal static void BuildWheelWells(Aircraft aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (nodes.TryGetValue("Fuselage_Nose", out Transform nose) && nodes.TryGetValue("Gear_F", out Transform gearF))
        {
            var bay = new SkylarkMeshKit.Builder();
            bay.Box(new Vector3(0f, .02f, .52f), new Vector3(.28f, .025f, 1.05f));
            bay.Box(new Vector3(-.145f, -.07f, .52f), new Vector3(.02f, .17f, 1.05f));
            bay.Box(new Vector3(.145f, -.07f, .52f), new Vector3(.02f, .17f, 1.05f));
            for (int i = 0; i < 4; i++)
                bay.Box(new Vector3(0f, -.01f, .14f + i * .26f), new Vector3(.27f, .04f, .025f));
            bay.AttachInAircraftFrame("Fittings_NoseWell", aircraft.transform, nose, gearF.position, size, SkylarkMeshKit.PrimerInterior);

            var acc = new SkylarkMeshKit.Builder();
            acc.Cylinder(new Vector3(-.10f, -.02f, .22f), new Vector3(-.10f, -.02f, .42f), .028f, .028f, 8);
            acc.Box(new Vector3(.09f, -.015f, .78f), new Vector3(.05f, .045f, .06f));
            acc.AttachInAircraftFrame("Fittings_NoseWellHardware", aircraft.transform, nose, gearF.position, size, SkylarkMeshKit.HazardYellow);
        }

        foreach (string side in new[] { "L", "R" })
        {
            if (!nodes.TryGetValue("Sidepod_" + side, out Transform pod) || !nodes.TryGetValue("Gear_" + side, out Transform gear)) continue;
            float sign = side == "L" ? -1f : 1f;
            var bay = new SkylarkMeshKit.Builder();
            bay.Box(new Vector3(0f, -.01f, .62f), new Vector3(.42f, .025f, 1.48f));
            bay.Box(new Vector3(sign * .21f, -.10f, .62f), new Vector3(.02f, .18f, 1.48f));
            bay.Box(new Vector3(-sign * .21f, -.10f, .62f), new Vector3(.02f, .18f, 1.48f));
            for (int i = 0; i < 5; i++)
                bay.Box(new Vector3(0f, -.04f, .02f + i * .30f), new Vector3(.40f, .045f, .028f));
            bay.AttachInAircraftFrame("Fittings_MainWell_" + side, aircraft.transform, pod, gear.position, size, SkylarkMeshKit.PrimerInterior);

            var acc = new SkylarkMeshKit.Builder();
            acc.Cylinder(new Vector3(-sign * .14f, -.05f, .18f), new Vector3(-sign * .14f, -.05f, .44f), .032f, .032f, 8);
            acc.Box(new Vector3(0f, -.04f, 1.15f), new Vector3(.065f, .05f, .07f));
            acc.AttachInAircraftFrame("Fittings_MainWellHardware_" + side, aircraft.transform, pod, gear.position, size, SkylarkMeshKit.HazardYellow);
        }
    }

    internal void ConfigureLegs(Aircraft owner, Dictionary<string, Transform> nodes,
        List<(LandingGear Gear, string Side, Transform Hinge, Transform Unsprung, Transform Axle, Transform Spin, Transform Mount, string[] DoorNames)> built, float size)
    {
        aircraft = owner;
        int n = built.Count;
        legSides = new string[n];
        legGears = new LandingGear[n];
        hinges = new Transform[n];
        unsprungs = new Transform[n];
        braces = new Transform[n];
        upperScissors = new Transform[n];
        lowerScissors = new Transform[n];
        upperPivots = new Transform[n];
        lowerPivots = new Transform[n];
        actBarrels = new Transform[n];
        actRods = new Transform[n];
        barrelTargets = new Transform[n];
        rodTargets = new Transform[n];
        scissorLens = new float[n];
        var strutList = new List<Transform>();
        var lugList = new List<Transform>();

        for (int i = 0; i < n; i++)
        {
            var entry = built[i];
            bool front = entry.Side == "F";
            int layer = entry.Hinge.gameObject.layer;

            float oleoR = (front ? .034f : .042f) * size;
            var oleo = new SkylarkMeshKit.Builder();
            oleo.Cylinder(Vector3.zero, Vector3.up * (.48f * size), oleoR, oleoR, 10);
            oleo.Attach("SkylarkOleo_" + entry.Side, entry.Unsprung, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer);

            var seal = new SkylarkMeshKit.Builder();
            seal.HollowRing(Vector3.zero, Vector3.up, oleoR * .95f, oleoR * 1.48f, .055f * size, 12);
            Vector3 sealLocal = entry.Hinge.InverseTransformPoint(entry.Unsprung.position + aircraft.transform.up * (.42f * size));
            seal.Attach("SkylarkGlandSeal_" + entry.Side, entry.Hinge, sealLocal, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);

            float scissorLen = .235f * size;
            Transform upperPivot = SkylarkTemplate.Empty("SkylarkScissorUpperPivot_" + entry.Side, entry.Hinge,
                entry.Unsprung.position + aircraft.transform.up * (.40f * size) - aircraft.transform.forward * (.075f * size));
            upperPivot.rotation = aircraft.transform.rotation;
            Transform lowerPivot = SkylarkTemplate.Empty("SkylarkScissorLowerPivot_" + entry.Side, entry.Unsprung,
                entry.Unsprung.position + aircraft.transform.up * (.06f * size) - aircraft.transform.forward * (.075f * size));
            lowerPivot.rotation = aircraft.transform.rotation;

            var upperArm = new SkylarkMeshKit.Builder();
            upperArm.Box(new Vector3(0f, 0f, scissorLen * .5f), new Vector3(.036f * size, .022f * size, scissorLen));
            Transform upperScissor = upperArm.Attach("SkylarkScissorUpper_" + entry.Side, upperPivot, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);

            var lowerArm = new SkylarkMeshKit.Builder();
            lowerArm.Box(new Vector3(0f, 0f, scissorLen * .5f), new Vector3(.032f * size, .020f * size, scissorLen));
            Transform lowerScissor = lowerArm.Attach("SkylarkScissorLower_" + entry.Side, lowerPivot, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);

            if (front)
            {
                var fork = new SkylarkMeshKit.Builder();
                fork.Box(new Vector3(0f, .24f * size, .048f * size), new Vector3(.078f * size, .058f * size, .055f * size));
                fork.Cylinder(new Vector3(0f, .24f * size, .072f * size), new Vector3(0f, .24f * size, .092f * size), .026f * size, .024f * size, 10);
                fork.Attach("SkylarkNoseLampHousing", entry.Unsprung, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);
                Transform lampAnchor = SkylarkTemplate.Empty("LandingLight_Steer", entry.Unsprung,
                    entry.Unsprung.position + aircraft.transform.up * (.24f * size) + aircraft.transform.forward * (.096f * size));
                lampAnchor.rotation = aircraft.transform.rotation;
                nodes["LandingLight_Steer"] = lampAnchor;
            }
            else
            {
                float sideSign = entry.Side == "L" ? 1f : -1f;
                var rotor = new SkylarkMeshKit.Builder();
                rotor.HollowRing(new Vector3(sideSign * .088f * size, 0f, 0f), Vector3.right, .065f * size, .135f * size, .016f * size, 14);
                rotor.Attach("SkylarkBrakeRotor_" + entry.Side, entry.Spin, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer);

                var caliper = new SkylarkMeshKit.Builder();
                caliper.Box(new Vector3(sideSign * .092f * size, .03f * size, -.10f * size), new Vector3(.042f * size, .085f * size, .07f * size));
                caliper.Attach("SkylarkBrakeCaliper_" + entry.Side, entry.Axle, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);
            }

            Transform brace = nodes.TryGetValue("GearBrace_" + entry.Side, out Transform br) ? br : null;
            if (brace != null && entry.Mount != null) brace.SetParent(entry.Mount, true);

            Transform actBarrel = null, actRod = null, barrelTarget = null, rodTarget = null;
            if (entry.Mount != null)
            {
                Vector3 mountPin = entry.Mount.position + aircraft.transform.forward * (.34f * size) + aircraft.transform.up * (.04f * size);
                Vector3 strutPin = entry.Hinge.position - aircraft.transform.up * (.38f * size);
                barrelTarget = SkylarkTemplate.Empty("SkylarkActuatorMountPin_" + entry.Side, entry.Mount, mountPin);
                rodTarget = SkylarkTemplate.Empty("SkylarkActuatorStrutPin_" + entry.Side, entry.Hinge, strutPin);

                var barrelMesh = new SkylarkMeshKit.Builder();
                barrelMesh.Cylinder(Vector3.zero, Vector3.forward * (.28f * size), .022f * size, .022f * size, 8);
                actBarrel = barrelMesh.Attach("SkylarkRetractBarrel_" + entry.Side, barrelTarget, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer);

                var rodMesh = new SkylarkMeshKit.Builder();
                rodMesh.Cylinder(Vector3.zero, Vector3.forward * (.26f * size), .013f * size, .013f * size, 8);
                actRod = rodMesh.Attach("SkylarkRetractRod_" + entry.Side, rodTarget, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer);
            }

            foreach (string doorName in entry.DoorNames)
            {
                if (!nodes.TryGetValue(doorName, out Transform door)) continue;
                Vector3 wellAnchor = door.position + aircraft.transform.up * (.18f * size);
                Transform wellPin = SkylarkTemplate.Empty("SkylarkDoorWellPin_" + doorName, door.parent, wellAnchor);
                Transform doorLug = SkylarkTemplate.Empty("SkylarkDoorLug_" + doorName, door, door.position + aircraft.transform.forward * (.15f * size));
                var strutMesh = new SkylarkMeshKit.Builder();
                strutMesh.Cylinder(Vector3.zero, Vector3.forward * (.22f * size), .009f * size, .009f * size, 6);
                Transform strut = strutMesh.Attach("SkylarkDoorStrut_" + doorName, wellPin, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer, castShadows: false);
                strutList.Add(strut);
                lugList.Add(doorLug);
            }

            legSides[i] = entry.Side;
            legGears[i] = entry.Gear;
            hinges[i] = entry.Hinge;
            unsprungs[i] = entry.Unsprung;
            braces[i] = brace;
            upperScissors[i] = upperScissor;
            lowerScissors[i] = lowerScissor;
            upperPivots[i] = upperPivot;
            lowerPivots[i] = lowerPivot;
            actBarrels[i] = actBarrel;
            actRods[i] = actRod;
            barrelTargets[i] = barrelTarget;
            rodTargets[i] = rodTarget;
            scissorLens[i] = scissorLen;
        }

        doorStruts = strutList.ToArray();
        doorLugs = lugList.ToArray();
    }

    private void Awake()
    {
        if (aircraft == null || braces == null) return;
        braceRest = new Quaternion[braces.Length];
        braceAxis = new Vector3[braces.Length];
        for (int i = 0; i < braces.Length; i++)
        {
            if (braces[i] == null) continue;
            braceRest[i] = braces[i].localRotation;
            braceAxis[i] = braces[i].parent.InverseTransformDirection(aircraft.transform.right);
        }
        if (legGears != null)
        {
            legParts = new UnitPart[legGears.Length];
            for (int i = 0; i < legGears.Length; i++)
                legParts[i] = legGears[i] != null ? legGears[i].attachedPart : null;
        }
        if (doorLugs != null)
        {
            doorParts = new UnitPart[doorLugs.Length];
            for (int i = 0; i < doorLugs.Length; i++)
                doorParts[i] = doorLugs[i] != null ? doorLugs[i].GetComponentInParent<UnitPart>(true) : null;
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null || legGears == null || legGears.Length == 0) return;
        for (int i = 0; i < legGears.Length; i++)
        {
            if (legGears[i] == null || hinges[i] == null || unsprungs[i] == null) continue;
            if (legParts != null && legParts[i] != null && legParts[i].IsDetached()) continue;

            float fold = Mathf.Clamp01(Quaternion.Angle(hinges[i].localRotation, Quaternion.identity) / 90f);
            if (braces[i] != null && braceRest != null)
                braces[i].localRotation = Quaternion.AngleAxis(-82f * fold, braceAxis[i]) * braceRest[i];

            if (actBarrels[i] != null && rodTargets[i] != null)
                actBarrels[i].LookAt(rodTargets[i].position, hinges[i].up);
            if (actRods[i] != null && barrelTargets[i] != null)
                actRods[i].LookAt(barrelTargets[i].position, hinges[i].up);

            Vector3 span = lowerPivots[i].position - upperPivots[i].position;
            float dist = span.magnitude;
            float sLen = scissorLens[i];
            if (dist > .001f && sLen > .001f)
            {
                float cosHalf = Mathf.Clamp(dist / (2f * sLen), .15f, .995f);
                float halfAngle = Mathf.Acos(cosHalf) * Mathf.Rad2Deg;
                Vector3 aft = -hinges[i].forward;
                Vector3 axis = Vector3.Cross(span, aft).normalized;
                if (axis.sqrMagnitude < .001f) axis = hinges[i].right;

                Vector3 upperDir = Quaternion.AngleAxis(-halfAngle, axis) * (span / dist);
                Vector3 elbow = upperPivots[i].position + upperDir * sLen;
                upperScissors[i].LookAt(elbow, hinges[i].right);
                lowerScissors[i].LookAt(elbow, unsprungs[i].right);
            }
        }

        if (doorStruts != null && aircraft.gearState != LandingGear.GearState.LockedRetracted)
        {
            for (int i = 0; i < doorStruts.Length; i++)
            {
                if (doorParts != null && i < doorParts.Length && doorParts[i] != null && doorParts[i].IsDetached()) continue;
                if (doorStruts[i] != null && doorLugs[i] != null)
                    doorStruts[i].LookAt(doorLugs[i].position, aircraft.transform.up);
            }
        }
    }

}

internal sealed class SkylarkControl : MonoBehaviour, ISceneService
{
    private Aircraft cached;
    private SkylarkDrive drive;
    private SkylarkFlightMode vector;
    private SkylarkMast mast;
    private int battery = -1;
    private string batteryText = "";
    private static readonly string[] Flags = { "", " HEAVY", " BOOST", " DRY" };

    public void ResetForScene()
    {
        cached = null;
        FansHeld = false;
    }

    private bool Local()
    {
        if (!MissionProfile.AllowsModule("skylark")) return false;
        if (!GameManager.GetLocalAircraft(out Aircraft mine) || mine == null || mine.disabled || mine.definition == null || mine.definition.jsonKey != SkylarkTemplate.Key)
            return false;
        if (mine != cached)
        {
            cached = mine;
            drive = mine.GetComponent<SkylarkDrive>();
            vector = mine.GetComponent<SkylarkFlightMode>();
            mast = mine.GetComponent<SkylarkMast>();
        }
        return drive != null && vector != null;
    }

    public bool Active => Local();
    public int Drive => Local() ? (int)drive.Mode : 0;
    public int Vector => Local() ? (int)vector.Mode : 0;
    public bool MastDeployed => Local() && mast != null && mast.Deployed;

    public string Battery
    {
        get
        {
            if (!Local()) return "";

            int percent = Mathf.RoundToInt(drive.Charge * 100f), flag = drive.Dry ? 3 : drive.Boost ? 2 : drive.Heavy ? 1 : 0, key = percent * 4 + flag;
            if (key != battery) { battery = key; batteryText = "BAT " + percent + "%" + Flags[flag]; }
            return batteryText;
        }
    }

    public void SetDrive(int mode)
    {
        if (!Local() || mode < 0 || mode > (int)DriveMode.Hybrid) return;
        if (mode == (int)DriveMode.Ev && (drive.Dry || drive.Charge <= SkylarkDrive.Floor)) { Say("EV: BATTERY LOW"); return; }
        SkylarkNet.Request(cached, SkylarkNet.DriveAction, (byte)mode);
    }

    public void SetVector(int mode)
    {
        if (Local() && mode >= 0 && mode <= (int)VectorMode.Plane) vector.Request((VectorMode)mode);
    }

    public bool AutopilotOwnsFans
    {
        get => MissionProfile.AllowsModule("skylark") && FansHeld;
        set => FansHeld = MissionProfile.AllowsModule("skylark") && value;
    }

    internal static bool FansHeld;

    public void ToggleMast()
    {
        if (Local() && mast != null) mast.Request(!mast.Deployed);
    }

    internal static void Say(string text, float seconds = 4f)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null) report.ReportText(text, seconds);
    }
}
