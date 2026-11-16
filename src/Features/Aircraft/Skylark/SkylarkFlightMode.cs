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
        private const float DroneMaxTilt = 45f, DroneForwardSpeed = 34f, DroneReverseSpeed = 16f, DroneSideSpeed = 23f;
        private const float DroneAttitudeP = 26f, DroneAttitudeD = 8f, DroneMaxTiltAccel = 28f;
        private const float DroneYawRate = 2.2f, DroneYawGain = 8f, DroneMaxYawAccel = 14f;
        // Share of the wanted sideways acceleration pushed straight onto the body, so moves start before the airframe has tilted.
        private const float DroneDirectShare = .45f, NozzleSlew = 150f;
        private const float DroneStickDeadzone = .055f, DroneThrottleDeadband = .045f;
        private const float DroneClimbSpeed = 15f, DroneDescentSpeed = 10f, DroneVertGain = 2.2f, DroneHorizGain = 3f;
        private const float DroneHoverReserve = .96f, DroneMinHorizontalAccel = 1.5f;
        // Hold: once braked below the latch speed, pull back to the latched point; gains sit well under the velocity loop.
        private const float HoldLatchSpeed = 1.2f, HoldLatchClimb = .6f, HoldPosGain = .7f, HoldPosMaxSpeed = 4f, HoldAltGain = 1.2f, HoldAltMaxSpeed = 2f;
        private const float AxisLockFrom = .2f, AxisLockTo = .4f, PlaneLiftMargin = 1.08f;

        private static readonly string[] Names = { "DRONE", "PLANE" };
        private Aircraft aircraft;
        private DuctedThrustSystem propulsion;
        private SkylarkDrive drive;
        private Turbofan engine;
        private AnimationCurve availableThrust;
        private ControlInputs inputs;
        private PilotBaseState commandSource;
        private Vector3 stick, fanMix;
        private Vector2 attitudeTrim;
        private bool seeded, holdingPlanar, holdingAltitude;
        private Vector3 holdPoint;
        private float pilotThrottle, collectiveTrim, mixAuthority, collectiveCommand, holdAltitude, lastDroneStep;

        internal VectorMode Mode { get; private set; }
        internal float Angle => propulsion.angle;
        internal float CommandedAngle { get; private set; }
        internal static string Name(VectorMode mode) => Names[(int)mode];

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            propulsion = GetComponent<DuctedThrustSystem>();
            drive = GetComponent<SkylarkDrive>();
            engine = GetComponentInChildren<Turbofan>();
            availableThrust = propulsion.thrustAtAirspeed;
            inputs = aircraft.GetInputs();
            foreach (LandingGear gear in GetComponentsInChildren<LandingGear>(true)) gear.onGearBreak += Broke;
        }

        private void Broke(LandingGear gear)
        {
            Collider contact = gear.contactCollider;
            UnitPart owner = contact != null && contact.attachedRigidbody != null ? contact.attachedRigidbody.GetComponentInParent<UnitPart>() : null;
            BoscaliSummer.Core.Plugin.Logger?.LogWarning("[Skylark] gear " + gear.name + " broke: contact " + (contact != null ? contact.name + " layer " + contact.gameObject.layer : "none")
                + (owner != null && owner.parentUnit == aircraft ? " (own airframe)" : "") + ", fold " + gear.foldAmount.ToString("0.00")
                + ", hinge " + gear.gearHinge.localEulerAngles.x.ToString("0") + ", alt " + aircraft.radarAlt.ToString("0.0") + ", state " + aircraft.gearState);
        }

        internal void Set(VectorMode mode, bool announce = true)
        {
            if (mode == Mode && seeded) return;
            seeded = true;
            Mode = mode;
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            mixAuthority = 0f;
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            if (announce) SkylarkControl.Say("MODE: " + Names[(int)mode]);
        }

        internal void CaptureCommand(Vector3 rawAxes)
        {
            if (aircraft.pilots.Length == 0) return;
            PilotBaseState source = aircraft.pilots[0].currentState;
            if (!(source is PilotPlayerState)
                ) return;

            commandSource = source;
            stick = new Vector3(Shape(rawAxes.z, DroneStickDeadzone), Shape(rawAxes.y, DroneStickDeadzone), Shape(rawAxes.x, DroneStickDeadzone));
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
            mixAuthority = 0f;
            if (aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
            if (!seeded) Seed();
            if (SkylarkControl.FansHeld)
            {
                if (propulsion.mode == DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Forward;
                return;
            }

            if (propulsion.mode != DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            ControlsFilter filter = aircraft.GetControlsFilter();
            float altitude = aircraft.radarAlt;
            if (Mode == VectorMode.Plane)
            {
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
            if (!aircraft.Ignition || drive.Dry && drive.Charge <= 0f)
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
            float nominalThrust = availableThrust.Evaluate(aircraft.speed);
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
            float maxTilt = Mathf.Lerp(12f, DroneMaxTilt, Mathf.InverseLerp(.35f, 5f, altitude));

            float reservedAccel = nominalThrust * Mathf.Min(1f, driveScale) * DroneHoverReserve / mass;
            float horizontalBudget = Mathf.Sqrt(Mathf.Max(0f, reservedAccel * reservedAccel - g * g));
            float maxHorizontalAccel = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(DroneMinHorizontalAccel, horizontalBudget));
            Vector3 horizontalAccel = Vector3.ClampMagnitude(planarError * DroneHorizGain, maxHorizontalAccel);
            Vector3 desiredThrust = (Vector3.up * g + horizontalAccel).normalized;

            float forwardAccel = airborne ? Vector3.Dot(heading, horizontalAccel) : 0f;
            float vector = Mathf.Clamp(forwardAccel * 1.7f + Mathf.Abs(stick.y) * 4f, 0f, 15f);
            CommandAngle(90f - vector);
            Vector3 desiredUp = Quaternion.AngleAxis(-vector, right) * desiredThrust;
            float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 74f, propulsion.angle));
            if (authority <= 0f) return;

            float currentYaw = Vector3.Dot(body.angularVelocity, up);
            fanMix = new Vector3(0f, stick.y, 0f);
            if (airborne && engine != null)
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
                body.AddTorque((tiltAccel + up * yawAccel) * (.28f * authority * thrustAuthority), ForceMode.Acceleration);
                body.AddForce(horizontalAccel * (DroneDirectShare * authority * thrustAuthority), ForceMode.Acceleration);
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
            float demand = (g + Mathf.Clamp(verticalError * DroneVertGain, -8f, 6f)) * accelToCollective;
            if (airborne && demand + collectiveTrim > 0f && demand + collectiveTrim < 1f)
                collectiveTrim = Mathf.Clamp(collectiveTrim + verticalError * .055f * Time.fixedDeltaTime, -.2f, .2f);
            float collective = Mathf.Clamp01(demand + collectiveTrim);
            if (!airborne && climbStick <= 0f) collective = pilotThrottle * Mathf.Min(.65f, g * accelToCollective);
            mixAuthority = authority;
            collectiveCommand = Mathf.Lerp(pilotThrottle, collective, authority);
            ApplyDroneMix();
        }

        internal void ApplyDroneMix()
        {
            if (mixAuthority <= 0f || aircraft.disabled || SkylarkControl.FansHeld || aircraft.IsAutoHoverEnabled()
                || aircraft.pilots[0].currentState != commandSource) return;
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
            CommandedAngle = degrees;
            inputs.customAxis1 = 1f - degrees / 90f;
            // The game slews nozzles at 40 deg/s; step them ourselves first, keeping its 45 deg floor for slow, airborne flight.
            float floor = aircraft.radarAlt > 1f && aircraft.speed < propulsion.minSpeedForForward ? 45f : 0f;
            propulsion.angle = Mathf.MoveTowards(propulsion.angle, Mathf.Clamp(Mathf.Max(degrees, floor), 0f, propulsion.swivelLimit), NozzleSlew * Time.fixedDeltaTime);
        }

        private float PlaneAngle()
        {
            float wingLift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 103f, aircraft.speed));
            float nosedown = -Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            // Lowest nozzle angle that still carries the weight the wing does not, so the rest of the thrust pushes forward.
            float thrust = availableThrust.Evaluate(aircraft.speed) * drive.FanThrustScale * Mathf.Max(.5f, engine != null ? engine.GetThrustRatio() : 1f);
            float unsupported = (1f - wingLift) * Mathf.Max(1f, aircraft.GetMass()) * Physics.gravity.magnitude * PlaneLiftMargin;
            float holdAngle = Mathf.Asin(Mathf.Clamp01(unsupported / Mathf.Max(1f, thrust))) * Mathf.Rad2Deg;
            float lowSpeedAngle = Mathf.Clamp(holdAngle + nosedown * (1f - wingLift), 0f, 82f);
            if (aircraft.radarAlt < .35f) lowSpeedAngle *= Mathf.InverseLerp(.45f, .9f, inputs.throttle);
            float pull = Mathf.Clamp01(-inputs.pitch);

            float pullAssist = pull * Mathf.Lerp(30f, 45f, Mathf.InverseLerp(.75f, 1f, pull));
            return Mathf.Max(lowSpeedAngle, pullAssist);
        }

        private void Seed()
        {
            bool fast = aircraft.speed > PlaneSeedSpeed && aircraft.radarAlt > HoverAlt;
            Set(fast ? VectorMode.Plane : VectorMode.Drone, false);
            propulsion.angle = fast ? 0f : 90f;
            CommandAngle(propulsion.angle);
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
    [HarmonyLib.HarmonyPatch(typeof(LandingGear), "BreakWheel")]
    internal static class SkylarkGearSelfContactPatch
    {
        private static bool Prefix(LandingGear __instance)
        {
            Aircraft aircraft = __instance.aircraft;
            if (aircraft == null || aircraft.definition == null || aircraft.definition.jsonKey != SkylarkTemplate.Key) return true;
            Collider contact = __instance.contactCollider;
            Rigidbody body = contact != null ? contact.attachedRigidbody : null;
            UnitPart part = body != null ? body.GetComponentInParent<UnitPart>() : null;
            if (part == null || part.parentUnit != aircraft || part.IsDetached()) return true;
            BoscaliSummer.Core.Plugin.Logger?.LogInfo("[Skylark] wheel " + __instance.name + " kept: its ground line touched its own " + contact.name);
            return false;
        }
    }
}
