using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Skylark
{
    internal enum VectorMode : byte { Drone, Plane }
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
        private const float DroneConvertSpeed = 50f, BrakeSwivelLimit = 170f, CruiseSwivelLimit = 90f;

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

        internal VectorMode Mode { get; private set; }
        internal float Angle => propulsion.angle;
        internal float CommandedAngle { get; private set; }
        internal bool DroneArmed { get; private set; }
        internal bool Holding => Mode == VectorMode.Drone && holdingPlanar && holdingAltitude && Time.fixedTime - lastDroneStep < .1f;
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
        }

        private void Broke(LandingGear gear)
        {
            Collider contact = gear.contactCollider;
            UnitPart owner = contact != null && contact.attachedRigidbody != null ? contact.attachedRigidbody.GetComponentInParent<UnitPart>() : null;
            SkylarkModule.Log?.LogWarning("[Skylark] gear " + gear.name + " broke: contact " + (contact != null ? contact.name + " layer " + contact.gameObject.layer : "none")
                + (owner != null && owner.parentUnit == aircraft ? " (own airframe)" : "") + ", fold " + gear.foldAmount.ToString("0.00")
                + ", hinge " + gear.gearHinge.localEulerAngles.x.ToString("0") + ", alt " + aircraft.radarAlt.ToString("0.0") + ", state " + aircraft.gearState);
        }

        internal void Set(VectorMode mode, bool announce = true)
        {
            if (mode == Mode && seeded) return;
            if (seeded && mode == VectorMode.Plane) planeSince = Time.fixedTime;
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
                SkylarkControl.Say("DRONE ARMED: FAN BRAKE TO " + Mathf.RoundToInt(DroneConvertSpeed * 3.6f) + " KM/H");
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
            if (aircraft.disabled || !GameManager.IsLocalAircraft(aircraft))
            {
                DroneArmed = false;
                propulsion.swivelLimit = CruiseSwivelLimit;
                return;
            }
            if (!seeded) Seed();
            if (SkylarkControl.FansHeld)
            {
                if (propulsion.mode == DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Forward;
                DroneArmed = false;
                propulsion.swivelLimit = CruiseSwivelLimit;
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
            Vector3 relativeVelocity = body.velocity - SurfaceVelocity(altitude);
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
            Vector3 surfaceVelocity = body.velocity - relativeVelocity;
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
            inputs.pitch = Mathf.Lerp(inputs.pitch, fanMix.x, mixAuthority);
            inputs.yaw = Mathf.Lerp(inputs.yaw, fanMix.y, mixAuthority);
            inputs.roll = Mathf.Lerp(inputs.roll, fanMix.z, mixAuthority);
            inputs.throttle = collectiveCommand;
        }

        private Vector3 SurfaceVelocity(float altitude)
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
            // shortcut: remote players read customAxis1 against their own 90 deg limit, so they see a braking fan at half its angle.
            propulsion.swivelLimit = braking ? BrakeSwivelLimit : Mathf.Clamp(propulsion.angle, CruiseSwivelLimit, BrakeSwivelLimit);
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
            float pull = Mathf.Clamp01(-inputs.pitch);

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
                SkylarkControl.Say("VS-4 " + Names[(int)Mode] + ": HOLD FLIGHT ASSIST TO SWITCH DRONE/PLANE", 6f);
            }
            if (SkylarkWeapons.LoadoutName(aircraft) == SkylarkWeapons.SilentLoadout) SkylarkNet.Request(aircraft, SkylarkNet.DriveAction, (byte)DriveMode.Ev);
        }
    }

    [HarmonyPatch]
    internal static class SkylarkDroneCommandPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(ControlsFilter), "Filter");
        private static bool Prepare() => TargetMethod() != null && AccessTools.Field(typeof(ControlsFilter), "aircraft")?.FieldType == typeof(Aircraft);

        private static void Prefix(Aircraft ___aircraft, Vector3 __1, out SkylarkFlightMode __state)
        {
            __state = null;
            try
            {
                if (___aircraft != null && ___aircraft.definition != null && ___aircraft.definition.jsonKey == SkylarkTemplate.Key
                    && GameManager.IsLocalAircraft(___aircraft) && ___aircraft.TryGetComponent(out __state)) __state.CaptureCommand(__1);
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkDroneCommandPatch), error); }
        }

        private static void Postfix(SkylarkFlightMode __state)
        {
            try { if (__state != null) __state.ApplyDroneMix(); }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkDroneCommandPatch), error); }
        }
    }
}

namespace BoscaliSummer.Features.Skylark
{
    [HarmonyPatch]
    internal static class SkylarkModeButtonPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(ControlsFilter), "ToggleAutoHover");
        private static bool Prepare() => TargetMethod() != null && AccessTools.Field(typeof(ControlsFilter), "aircraft")?.FieldType == typeof(Aircraft);

        // The vanilla auto-hover button (Flight Assist hold, game wheel) switches DRONE/PLANE: DRONE already holds on its own.
        private static bool Prefix(Aircraft ___aircraft)
        {
            try
            {
                if (___aircraft == null || ___aircraft.definition == null || ___aircraft.definition.jsonKey != SkylarkTemplate.Key
                    || !GameManager.IsLocalAircraft(___aircraft) || !___aircraft.TryGetComponent(out SkylarkFlightMode flight)) return true;
                if (___aircraft.IsAutoHoverEnabled()) return true; // let vanilla switch off a hover the autopilot left on
                if (SkylarkControl.FansHeld) SkylarkControl.Say("MODE LOCKED: AUTOPILOT");
                else flight.Toggle();
                return false;
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkModeButtonPatch), error); return true; }
        }
    }

    [HarmonyPatch]
    internal static class SkylarkGearSelfContactPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(LandingGear), "BreakWheel");
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(LandingGear __instance)
        {
            try
            {
                Aircraft aircraft = __instance != null ? __instance.aircraft : null;
                if (aircraft == null || aircraft.definition == null || aircraft.definition.jsonKey != SkylarkTemplate.Key) return true;
                Collider contact = __instance.contactCollider;
                Rigidbody body = contact != null ? contact.attachedRigidbody : null;
                UnitPart part = body != null ? body.GetComponentInParent<UnitPart>() : null;
                if (part == null || part.parentUnit != aircraft || part.IsDetached()) return true;
                SkylarkModule.Log?.LogInfo("[Skylark] wheel " + __instance.name + " kept: its ground line touched its own " + contact.name);
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkGearSelfContactPatch), error);
                return true;
            }
        }
    }
}
