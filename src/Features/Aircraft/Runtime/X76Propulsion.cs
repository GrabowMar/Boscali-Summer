using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

[DefaultExecutionOrder(-100)]
internal sealed class X76Propulsion : MonoBehaviour
{
    private const float HoverAlt = 1.5f;
    private const float CruiseSeedSpeed = 85f;
    private const float HoverMaxTilt = 48f;
    private const float HoverForwardSpeed = 34f;
    private const float HoverReverseSpeed = 20f;
    private const float HoverSideSpeed = 26f;
    private const float HoverAttitudeP = 38f;
    private const float HoverAttitudeD = 12f;
    private const float HoverMaxTiltAccel = 40f;
    private const float HoverYawRate = 1.9f;
    private const float HoverYawGain = 6.5f;
    private const float HoverMaxYawAccel = 10f;
    private const float HoverDirectShare = 0.40f;
    private const float StickDeadzone = 0.055f;
    private const float ThrottleDeadband = 0.07f;
    private const float HoverClimbSpeed = 20f;
    private const float HoverDescentSpeed = 11f;
    private const float HoverVertGain = 2.8f;
    private const float HoverHorizGain = 3.0f;
    private const float HoverReserve = 0.96f;
    private const float HoverMinHorizAccel = 1.5f;
    private const float HoldLatchSpeed = 0.65f;
    private const float HoldLatchClimb = 0.65f;
    private const float HoldPosGain = 0.7f;
    private const float HoldPosMaxSpeed = 3f;
    private const float HoldAltGain = 1.2f;
    private const float HoldAltMaxSpeed = 2f;
    private const float AxisLockFrom = 0.2f;
    private const float AxisLockTo = 0.4f;

    internal const float CruiseSwivelLimit = 90f;
    internal const float BrakeSwivelLimit = 105f;
    private const float SwivelSyncInterval = 0.12f;
    private const float SwivelSyncStep = 4f;

    private static readonly string[] ModeNames = { "AUTO", "HOVER", "TILT", "JET" };
    private static readonly string[] PhaseNames = { "HOVER", "TILT", "INDEX", "JET FOLD" };
    private static bool hinted;

    private readonly X76StopFoldState stopFold = new X76StopFoldState();

    private Aircraft aircraft;
    private DuctedThrustSystem propulsion;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    [SerializeField] private JetNozzle centerJetNozzle;
    [SerializeField] private Transform rotorNozzleL;
    [SerializeField] private Transform rotorNozzleR;
    private AnimationCurve availableThrust;
    private ControlInputs inputs;
    private PilotBaseState commandSource;
    private X76Damage damage;

    private AeroPart[] aeroParts;
    private float[] baseDrag;
    private float[] appliedDragDelta;
    private float lastAppliedDragMult = 1f;

    private Vector3 stick;
    private Vector3 rotorMix;
    private Vector2 attitudeTrim;
    private Vector3 holdPoint;
    private bool seeded;
    private bool holdingPlanar;
    private bool holdingAltitude;
    private float pilotThrottle;
    private float collectiveTrim;
    private float mixAuthority;
    private float collectiveCommand;
    private float holdAltitude;
    private float lastHoverStep;
    private float remoteSwivelLimit = CruiseSwivelLimit;
    private float sentSwivelLimit = CruiseSwivelLimit;
    private float nextSwivelSync;

    internal Aircraft Owner => aircraft;
    internal X76FlightRequestMode RequestMode { get; private set; } = X76FlightRequestMode.Auto;
    internal X76StopFoldPhase Phase => stopFold.Phase;
    internal float TiltDeg => stopFold.TiltDeg;
    internal float FeatherDeg => stopFold.FeatherDeg;
    internal float FoldDeg => stopFold.FoldDeg;
    internal float PetalsClosed => stopFold.PetalsClosed;
    internal float RotorRpmRatio => stopFold.RotorRpmRatio;
    internal float RotorPhaseDeg => stopFold.RotorPhaseDeg;
    internal float JetShare => stopFold.JetShare;
    internal float DragMultiplier => stopFold.DragMultiplier;
    internal bool JetPlumeActive =>
        aircraft != null &&
        !aircraft.disabled &&
        aircraft.Ignition &&
        (damage == null || !damage.TailLost) &&
        stopFold.JetShare > 0.15f &&
        (engine == null || engine.GetRPMRatio() > 0.2f);

    internal float MirroredSwivelLimit =>
        propulsion != null && GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled
            ? Mathf.Clamp(propulsion.swivelLimit, CruiseSwivelLimit, BrakeSwivelLimit)
            : remoteSwivelLimit;

    internal static string ModeLabel(X76FlightRequestMode mode) => ModeNames[(int)mode];
    internal static string PhaseLabel(X76StopFoldPhase phase) => PhaseNames[(int)phase];

    internal static void ResetStatic() => hinted = false;

    internal void BindCenterJet(JetNozzle nozzle) => centerJetNozzle = nozzle;

    internal void BindNozzles(Transform left, Transform right, JetNozzle center)
    {
        rotorNozzleL = left;
        rotorNozzleR = right;
        centerJetNozzle = center;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        engine = GetComponentInChildren<Turbofan>(true);
        damage = GetComponent<X76Damage>();
        if (propulsion != null)
        {
            nozzles = propulsion.nozzles;
            availableThrust = propulsion.thrustAtAirspeed;
            if (centerJetNozzle == null && nozzles != null && nozzles.Length >= 3)
                centerJetNozzle = nozzles[2];
        }
        inputs = aircraft.GetInputs();
        CacheAeroParts();
        X76Net.Active.Add(this);
    }

    private void OnDestroy()
    {
        X76Net.Active.Remove(this);
    }

    private void OnDisable()
    {
        remoteSwivelLimit = CruiseSwivelLimit;
        sentSwivelLimit = CruiseSwivelLimit;
        nextSwivelSync = 0f;
    }

    private void CacheAeroParts()
    {
        aeroParts = GetComponentsInChildren<AeroPart>(true);
        baseDrag = new float[aeroParts.Length];
        appliedDragDelta = new float[aeroParts.Length];
        for (int i = 0; i < aeroParts.Length; i++)
            baseDrag[i] = aeroParts[i] != null ? aeroParts[i].dragArea : 0f;
    }

    internal void RefreshBaseDragSnapshot()
    {
        if (aeroParts == null) return;
        for (int i = 0; i < aeroParts.Length; i++)
        {
            if (aeroParts[i] == null) continue;
            baseDrag[i] = Mathf.Max(0f, aeroParts[i].dragArea - appliedDragDelta[i]);
        }
    }

    internal void SetRemoteSwivelLimit(float degrees)
    {
        remoteSwivelLimit = Mathf.Clamp(degrees, CruiseSwivelLimit, BrakeSwivelLimit);
        if (propulsion != null && !GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled)
            propulsion.swivelLimit = remoteSwivelLimit;
    }

    internal void SetRequestMode(X76FlightRequestMode mode, bool announce = true)
    {
        if (RequestMode == mode && seeded) return;
        RequestMode = mode;
        seeded = true;
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        if (propulsion != null) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            X76Control.Say("X-76 MODE: " + ModeNames[(int)mode]);
    }

    internal void CycleRequestMode()
    {
        X76FlightRequestMode next = (X76FlightRequestMode)(((int)RequestMode + 1) % ModeNames.Length);
        X76Net.Request(aircraft, X76Net.ModeAction, (byte)next);
    }

    internal void ToggleHoverOrCruise()
    {
        X76FlightRequestMode next = stopFold.Phase == X76StopFoldPhase.StopFoldJetCruise || RequestMode == X76FlightRequestMode.JetCruise
            ? X76FlightRequestMode.Hover
            : X76FlightRequestMode.JetCruise;
        X76Net.Request(aircraft, X76Net.ModeAction, (byte)next);
    }

    internal void CaptureCommand(Vector3 rawAxes)
    {
        if (aircraft.pilots == null || aircraft.pilots.Length == 0) return;
        PilotBaseState source = aircraft.pilots[0].currentState;
        if (!(source is PilotPlayerState)) return;

        commandSource = source;
        stick = new Vector3(Shape(rawAxes.z, StickDeadzone), Shape(rawAxes.y, StickDeadzone), Shape(rawAxes.x, StickDeadzone));
        stick.y *= Mathf.Abs(stick.y) * 0.5f + 0.5f;
        float throttle = inputs.throttle;
        if (source is PilotPlayerState player)
        {
            throttle = player.simulatedThrottle;
            if (PlayerSettings.throttleUseNegative) throttle = 0.5f * (throttle + 1f);
            if (aircraft.GetAircraftParameters().takeoffDistance == 0f && PlayerSettings.invertCollective) throttle = 1f - throttle;
        }
        pilotThrottle = Mathf.Clamp01(throttle);
    }

    private void FixedUpdate()
    {
        mixAuthority = 0f;
        if (aircraft == null || propulsion == null) return;

        if (aircraft.disabled)
        {
            remoteSwivelLimit = CruiseSwivelLimit;
            propulsion.swivelLimit = CruiseSwivelLimit;
            if (GameManager.IsLocalAircraft(aircraft)) SyncSwivelLimit(CruiseSwivelLimit);
            return;
        }

        if (!seeded) Seed();

        if (propulsion.mode != DuctedThrustSystem.DuctedThrustMode.Manual)
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;

        bool local = GameManager.IsLocalAircraft(aircraft);
        float dt = Time.fixedDeltaTime;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        X76StopFoldPhase targetPhase = X76AutoModeScheduler.ResolveTarget(
            RequestMode,
            stopFold.Phase,
            aircraft.speed,
            aircraft.radarAlt,
            gearDown);

        float hoverTiltTarget = X76StopFoldState.HoverTiltDeg;
        if (targetPhase == X76StopFoldPhase.VtolHover && stopFold.Phase == X76StopFoldPhase.VtolHover && local)
        {
            hoverTiltTarget = ComputeHoverTiltTarget();
        }
        else if (targetPhase == X76StopFoldPhase.VtolHover && aircraft.speed > 45f)
        {
            hoverTiltTarget = BrakeSwivelLimit;
        }
        if (targetPhase == X76StopFoldPhase.VtolHover && aircraft.IsAutoHoverEnabled() && aircraft.speed > 4f && aircraft.radarAlt > 2f)
        {
            hoverTiltTarget = Mathf.Max(hoverTiltTarget, Mathf.Lerp(X76StopFoldState.HoverTiltDeg, BrakeSwivelLimit, Mathf.InverseLerp(4f, 35f, aircraft.speed)));
        }

        float transitionFloorDeg = X76AutoModeScheduler.ResolveTransitionTiltFloorDeg(aircraft.speed);
        stopFold.Step(targetPhase, dt, hoverTiltTarget, transitionFloorDeg);
        Vector3 compositeComWorld = ComputeCompositeCenterOfMass(out bool hasCom);
        float liveCgZ = hasCom ? transform.InverseTransformPoint(compositeComWorld).z : 0f;
        AlignNozzleToCg(rotorNozzleL, liveCgZ);
        AlignNozzleToCg(rotorNozzleR, liveCgZ);
        Quaternion tiltRot = Quaternion.AngleAxis(-stopFold.TiltDeg, Vector3.right);
        if (rotorNozzleL != null) rotorNozzleL.localRotation = tiltRot;
        if (rotorNozzleR != null) rotorNozzleR.localRotation = tiltRot;
        ApplyPropulsionSharesAndDrag();

        propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, stopFold.TiltDeg);
        propulsion.angle = stopFold.TiltDeg;
        if (inputs != null)
            inputs.customAxis1 = 1f - Mathf.Clamp01(stopFold.TiltDeg / Mathf.Max(1f, propulsion.swivelLimit));

        if (!local)
        {
            propulsion.swivelLimit = remoteSwivelLimit;
            return;
        }

        SyncSwivelLimit(propulsion.swivelLimit);

        // Hover stability runs in VtolHover and during tilt-transition envelopes below wingborne airspeed.
        bool hasPlayer = aircraft.pilots != null && aircraft.pilots.Length > 0 &&
                         commandSource != null && aircraft.pilots[0].currentState == commandSource;
        if (stopFold.Phase == X76StopFoldPhase.VtolHover && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
        {
            Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
            if (body != null)
            {
                if (!hasCom) compositeComWorld = body.worldCenterOfMass;
                if (!aircraft.IsAutoHoverEnabled() && hasPlayer)
                {
                    Vector3 relativeVelocity = body.velocity - SurfaceVelocity(aircraft.radarAlt);
                    ApplyHoverFlight(body, compositeComWorld, relativeVelocity, aircraft.radarAlt);
                }
                else
                {
                    StabilizeUncommandedHover(body, compositeComWorld);
                }
            }
        }
        else if (stopFold.Phase == X76StopFoldPhase.TiltTransition && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
            if (body != null)
            {
                if (!hasCom) compositeComWorld = body.worldCenterOfMass;
                if (aircraft.IsAutoHoverEnabled())
                {
                    StabilizeUncommandedHover(body, compositeComWorld);
                    if (aircraft.radarAlt < 45f && body.velocity.y < -4f && inputs != null)
                        inputs.throttle = Mathf.Max(inputs.throttle, 0.75f);
                }
                else
                {
                    StabilizeTransitionFlight(body, compositeComWorld);
                }
            }
        }
        else
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
        }
    }

    private Vector3 ComputeCompositeCenterOfMass(out bool hasCom)
    {
        if (aeroParts == null || aeroParts.Length == 0)
        {
            hasCom = false;
            return transform.position;
        }
        Vector3 weightedSum = Vector3.zero;
        float totalMass = 0f;
        for (int i = 0; i < aeroParts.Length; i++)
        {
            AeroPart part = aeroParts[i];
            if (part == null || part.IsDetached()) continue;
            Rigidbody rb = part.rb;
            if (rb == null) continue;
            bool duplicate = false;
            for (int j = 0; j < i; j++)
            {
                if (aeroParts[j] != null && aeroParts[j].rb == rb)
                {
                    duplicate = true;
                    break;
                }
            }
            if (!duplicate)
            {
                weightedSum += rb.worldCenterOfMass * rb.mass;
                totalMass += rb.mass;
            }
        }
        if (totalMass <= 1f)
        {
            hasCom = false;
            return transform.position;
        }
        hasCom = true;
        return weightedSum / totalMass;
    }

    private void ApplyCompositeTorque(Rigidbody primaryBody, Vector3 compositeComWorld, Vector3 angularAccel)
    {
        if (aeroParts == null || aeroParts.Length == 0)
        {
            if (primaryBody != null) primaryBody.AddTorque(angularAccel, ForceMode.Acceleration);
            return;
        }

        bool appliedAny = false;
        for (int i = 0; i < aeroParts.Length; i++)
        {
            AeroPart part = aeroParts[i];
            if (part == null || part.IsDetached()) continue;
            Rigidbody rb = part.rb;
            if (rb == null) continue;
            bool duplicate = false;
            for (int j = 0; j < i; j++)
            {
                if (aeroParts[j] != null && aeroParts[j].rb == rb)
                {
                    duplicate = true;
                    break;
                }
            }
            if (duplicate) continue;
            rb.AddTorque(angularAccel, ForceMode.Acceleration);
            Vector3 offset = rb.worldCenterOfMass - compositeComWorld;
            rb.AddForce(Vector3.Cross(angularAccel, offset), ForceMode.Acceleration);
            appliedAny = true;
        }

        if (!appliedAny && primaryBody != null)
            primaryBody.AddTorque(angularAccel, ForceMode.Acceleration);
    }

    private void AlignNozzleToCg(Transform nozzle, float liveCgZ)
    {
        if (nozzle == null || aircraft == null) return;
        Vector3 acLocal = transform.InverseTransformPoint(nozzle.position);
        if (Mathf.Abs(acLocal.z - liveCgZ) > 0.005f)
        {
            acLocal.z = liveCgZ;
            nozzle.position = transform.TransformPoint(acLocal);
        }
    }

    private void StabilizeUncommandedHover(Rigidbody body, Vector3 compositeComWorld)
    {
        if (body == null || engine == null) return;
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float tiltAuth = stopFold.Phase == X76StopFoldPhase.TiltTransition
            ? Mathf.Max(0.45f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 70f, stopFold.TiltDeg)))
            : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, stopFold.TiltDeg));
        float authority = thrustAuth * tiltAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 desiredUp = Vector3.up;
        if (aircraft.IsAutoHoverEnabled() && aircraft.radarAlt > 1.5f)
        {
            Vector3 planarVel = Vector3.ProjectOnPlane(body.velocity, Vector3.up);
            float planarSpeed = planarVel.magnitude;
            if (planarSpeed > 4f)
            {
                Vector3 brakeDir = -planarVel / planarSpeed;
                float flareDeg = Mathf.InverseLerp(4f, 45f, planarSpeed) * 14f;
                desiredUp = (Vector3.up + brakeDir * Mathf.Tan(flareDeg * Mathf.Deg2Rad)).normalized;
                // Induced proprotor disc braking when slowing from transition/cruise into auto-hover.
                float discBrake = Mathf.Clamp((planarSpeed - 3.5f) * 0.14f, 0f, 4.5f) * authority;
                body.AddForce(brakeDir * discBrake, ForceMode.Acceleration);
            }
        }
        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltError = Vector3.Cross(up, desiredUp);
        Vector3 tiltAccel = Vector3.ClampMagnitude(tiltError * 20f - tiltOmega * 7.5f, 26f);
        float yawAccel = Mathf.Clamp(-currentYaw * 5.0f, -6f, 6f);
        ApplyCompositeTorque(body, compositeComWorld, (tiltAccel + up * yawAccel) * authority);
    }

    private void StabilizeTransitionFlight(Rigidbody body, Vector3 compositeComWorld)
    {
        if (body == null || engine == null || aircraft.speed >= 92f || stopFold.TiltDeg < 16f) return;
        float speedFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(65f, 92f, aircraft.speed));
        float tiltAuth = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(16f, 52f, stopFold.TiltDeg));
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float authority = speedFade * tiltAuth * thrustAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);

        float pitchDeg = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float clampedPitchDeg = Mathf.Clamp(pitchDeg, -8f, 14f);
        Vector3 safeFwd = (heading + Vector3.up * Mathf.Tan(clampedPitchDeg * Mathf.Deg2Rad)).normalized;
        Vector3 safeUp = Vector3.Cross(safeFwd, right).normalized;

        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltError = Vector3.Cross(up, safeUp);
        Vector3 tiltAccel = Vector3.ClampMagnitude(tiltError * 16f - tiltOmega * 6.0f, 22f);
        ApplyCompositeTorque(body, compositeComWorld, tiltAccel * authority);
    }

    private float ComputeHoverTiltTarget()
    {
        if (aircraft.radarAlt <= 0.35f)
        {
            float taxiPush = Mathf.Clamp01(stick.z) * 22f * Mathf.InverseLerp(12f, 6f, aircraft.speed);
            return 90f - taxiPush;
        }
        if (stick.z < -0.15f && aircraft.speed > 18f)
            return Mathf.Lerp(90f, BrakeSwivelLimit, Mathf.Clamp01(-stick.z));
        return 90f;
    }

    private void ApplyHoverFlight(Rigidbody body, Vector3 compositeComWorld, Vector3 relativeVelocity, float altitude)
    {
        float rotorCap = damage != null ? damage.RotorThrustCapacity : 1f;
        if (!aircraft.Ignition || rotorCap <= 0.01f)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }

        bool airborne = altitude > 0.35f;
        float dt = Time.fixedDeltaTime;
        if (Time.fixedTime - lastHoverStep > dt * 1.5f || !airborne)
            holdingPlanar = holdingAltitude = false;
        lastHoverStep = Time.fixedTime;

        Vector3 surfaceVelocity = body.velocity - relativeVelocity;
        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);

        float g = Physics.gravity.magnitude;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float nominalThrust = availableThrust != null ? availableThrust.Evaluate(aircraft.speed) * rotorCap : 165000f * rotorCap;

        var command = new Vector3(stick.x, 0f, stick.z);
        float sideAbs = Mathf.Abs(command.x);
        float forwardAbs = Mathf.Abs(command.z);
        command.x *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, sideAbs / Mathf.Max(forwardAbs, 0.001f));
        command.z *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, forwardAbs / Mathf.Max(sideAbs, 0.001f));
        command = Vector3.ClampMagnitude(command, 1f);

        Vector3 desiredVelocity = heading * (command.z * (command.z >= 0f ? HoverForwardSpeed : HoverReverseSpeed))
                                + right * (command.x * HoverSideSpeed);
        Vector3 planarVelocity = Vector3.ProjectOnPlane(relativeVelocity, Vector3.up);
        if (command.sqrMagnitude > 0f) holdingPlanar = false;
        else if (airborne && !holdingPlanar && planarVelocity.magnitude < HoldLatchSpeed)
        {
            holdingPlanar = true;
            holdPoint = body.position;
        }
        if (holdingPlanar)
        {
            holdPoint += surfaceVelocity * dt;
            desiredVelocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - body.position, Vector3.up) * HoldPosGain, HoldPosMaxSpeed);
        }

        Vector3 planarError = desiredVelocity - planarVelocity;
        float maxTilt = Mathf.Lerp(10f, HoverMaxTilt, Mathf.InverseLerp(0.35f, 5f, altitude)) * Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(30f, 60f, aircraft.speed));
        float reservedAccel = nominalThrust * HoverReserve / mass;
        float horizontalBudget = Mathf.Sqrt(Mathf.Max(0f, reservedAccel * reservedAccel - g * g));
        float maxHorizontalAccel = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(HoverMinHorizAccel, horizontalBudget));
        Vector3 horizontalAccel = Vector3.ClampMagnitude(planarError * HoverHorizGain, maxHorizontalAccel);
        Vector3 desiredThrust = (Vector3.up * g + horizontalAccel).normalized;

        float forwardAccel = airborne ? Vector3.Dot(heading, horizontalAccel) : 0f;
        float vector = Mathf.Clamp(forwardAccel * 1.4f + Mathf.Abs(stick.y) * 3f, 0f, 14f);
        Vector3 desiredUp = Quaternion.AngleAxis(-vector, right) * desiredThrust;

        float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, stopFold.TiltDeg));
        if (authority <= 0f) return;

        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        rotorMix = new Vector3(0f, stick.y, 0f);
        bool stabilizeAttitude = engine != null && (altitude > 0.12f || pilotThrottle > 0.08f || Vector3.Angle(up, desiredUp) > 2f);
        if (stabilizeAttitude)
        {
            Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
            Vector3 tiltError = Vector3.Cross(up, desiredUp);
            if (Vector3.Dot(up, desiredUp) < 0f && tiltError.sqrMagnitude < 0.05f) tiltError = transform.forward;
            Vector3 tiltAccel = Vector3.ClampMagnitude(tiltError * HoverAttitudeP - tiltOmega * HoverAttitudeD, HoverMaxTiltAccel);
            float yawAccel = Mathf.Clamp((stick.y * HoverYawRate - currentYaw) * HoverYawGain, -HoverMaxYawAccel, HoverMaxYawAccel);
            float thrustAuth = Mathf.InverseLerp(0.05f, 0.50f, engine.GetThrustRatio());
            float diffGain = Mathf.Lerp(0.14f, 0.07f, Mathf.InverseLerp(8f, 36f, aircraft.speed));
            float trimAuth = Mathf.InverseLerp(10f, 30f, aircraft.speed) * thrustAuth;

            Vector2 trimError = new Vector2(Vector3.Dot(tiltError, transform.right), -Vector3.Dot(tiltError, transform.forward));
            attitudeTrim = Vector2.ClampMagnitude(Vector2.Lerp(attitudeTrim, trimError * 1.1f, 0.6f * dt), 0.30f);
            rotorMix.x = Mathf.Clamp(Vector3.Dot(tiltAccel, transform.right) * diffGain + attitudeTrim.x * trimAuth, -1f, 1f);
            rotorMix.y = Mathf.Clamp(yawAccel * 0.16f, -1f, 1f);
            rotorMix.z = Mathf.Clamp(-Vector3.Dot(tiltAccel, transform.forward) * diffGain + attitudeTrim.y * trimAuth, -1f, 1f);

            float stab = damage != null ? damage.HoverStability : 1f;
            float groundScale = altitude > 0.12f ? 0.85f : 0.65f;
            ApplyCompositeTorque(body, compositeComWorld, (tiltAccel + up * yawAccel) * (groundScale * authority * thrustAuth * stab));
            float push = horizontalAccel.magnitude;
            if (push > 0.01f && altitude > 0.12f)
            {
                Vector3 along = horizontalAccel / push;
                float tiltPush = Vector3.Dot(Vector3.ProjectOnPlane(up, Vector3.up) * (g / Mathf.Max(0.5f, up.y)), along);
                body.AddForce(along * (Mathf.Clamp(push - tiltPush, 0f, push) * HoverDirectShare * authority * thrustAuth * stab), ForceMode.Acceleration);
            }
        }
        else
        {
            attitudeTrim = Vector2.zero;
        }

        float descent = Mathf.Lerp(0.85f, HoverDescentSpeed, Mathf.InverseLerp(0.4f, 19f, altitude));
        float climbStick = Shape((pilotThrottle - 0.5f) * 2f, ThrottleDeadband * 2f);
        float targetVertical = climbStick * (climbStick >= 0f ? HoverClimbSpeed : descent);
        if (climbStick != 0f) holdingAltitude = false;
        else if (airborne && !holdingAltitude && Mathf.Abs(relativeVelocity.y) < HoldLatchClimb)
        {
            holdingAltitude = true;
            holdAltitude = body.position.y;
        }
        if (holdingAltitude)
        {
            holdAltitude += surfaceVelocity.y * dt;
            targetVertical = Mathf.Clamp((holdAltitude - body.position.y) * HoldAltGain, -HoldAltMaxSpeed, HoldAltMaxSpeed);
        }

        float verticalError = targetVertical - relativeVelocity.y;
        float nozzleTilt = (90f - stopFold.TiltDeg) * Mathf.Deg2Rad;
        float vertProj = Mathf.Max(0.45f, up.y * Mathf.Cos(nozzleTilt) + transform.forward.y * Mathf.Sin(nozzleTilt));
        float accelToCollective = mass / Mathf.Max(1f, nominalThrust * vertProj);
        float demand = (g + Mathf.Clamp(verticalError * HoverVertGain, -9f, 10f)) * accelToCollective;
        if (airborne && demand + collectiveTrim > 0f && demand + collectiveTrim < 1f)
            collectiveTrim = Mathf.Clamp(collectiveTrim + verticalError * 0.055f * dt, -0.2f, 0.2f);
        float collective = Mathf.Clamp01(demand + collectiveTrim);
        if (climbStick <= 0f)
            collective = Mathf.Lerp(collective, pilotThrottle * Mathf.Min(0.65f, g * accelToCollective), Mathf.InverseLerp(0.35f, 0.05f, altitude));

        mixAuthority = authority;
        collectiveCommand = Mathf.Lerp(pilotThrottle, collective, authority);
        ApplyHoverMix();
    }

    internal void ApplyHoverMix()
    {
        if (mixAuthority <= 0f || aircraft == null || aircraft.disabled || aircraft.IsAutoHoverEnabled() ||
            commandSource == null || aircraft.pilots == null || aircraft.pilots.Length == 0 ||
            aircraft.pilots[0].currentState != commandSource || inputs == null) return;

        inputs.pitch = Mathf.Lerp(inputs.pitch, rotorMix.x, mixAuthority);
        inputs.yaw = Mathf.Lerp(inputs.yaw, rotorMix.y, mixAuthority);
        inputs.roll = Mathf.Lerp(inputs.roll, rotorMix.z, mixAuthority);
        inputs.throttle = collectiveCommand;
    }

    private void ApplyPropulsionSharesAndDrag()
    {
        float jetShare = stopFold.JetShare;
        float rotorShare = 1f - jetShare;
        float hoverAuthority = 0.20f * Mathf.Sin(stopFold.TiltDeg * Mathf.Deg2Rad);

        if (nozzles != null && nozzles.Length >= 2)
        {
            float healthL = damage != null ? damage.RotorHealth(0) : 1f;
            float healthR = damage != null ? damage.RotorHealth(1) : 1f;
            nozzles[0].thrustProportion = 0.5f * rotorShare * healthL;
            nozzles[1].thrustProportion = 0.5f * rotorShare * healthR;
            nozzles[0].rollThrust = hoverAuthority * healthL;
            nozzles[1].rollThrust = -hoverAuthority * healthR;
            nozzles[0].pitchThrust = 0f;
            nozzles[1].pitchThrust = 0f;
        }
        if (centerJetNozzle != null)
        {
            float tailHealth = damage != null && damage.TailLost ? 0f : 1f;
            centerJetNozzle.thrustProportion = jetShare * tailHealth;
            centerJetNozzle.pitchThrust = 0f;
            centerJetNozzle.rollThrust = 0f;
        }

        float dragMult = stopFold.DragMultiplier;
        if (aeroParts != null && Mathf.Abs(dragMult - lastAppliedDragMult) > 0.004f)
        {
            lastAppliedDragMult = dragMult;
            for (int i = 0; i < aeroParts.Length; i++)
            {
                AeroPart part = aeroParts[i];
                if (part == null) continue;
                float wantedDelta = (dragMult - 1f) * baseDrag[i];
                float diff = wantedDelta - appliedDragDelta[i];
                if (Mathf.Abs(diff) > 1e-4f)
                {
                    part.ModifyDrag(diff);
                    appliedDragDelta[i] += diff;
                }
            }
        }
    }

    private Vector3 SurfaceVelocity(float altitude)
    {
        if (altitude > 18f) return Vector3.zero;
        RaycastHit hit = aircraft.hit;
        Rigidbody surface = hit.rigidbody;
        return surface != null ? surface.GetPointVelocity(hit.point) * (1f - Mathf.InverseLerp(8f, 18f, altitude)) : Vector3.zero;
    }

    private void SyncSwivelLimit(float limit)
    {
        float clamped = Mathf.Clamp(limit, CruiseSwivelLimit, BrakeSwivelLimit);
        bool boundary = (clamped <= CruiseSwivelLimit + 0.5f && sentSwivelLimit > CruiseSwivelLimit + 0.5f) ||
                        (clamped >= BrakeSwivelLimit - 0.5f && sentSwivelLimit < BrakeSwivelLimit - 0.5f);
        if (!boundary && Mathf.Abs(clamped - sentSwivelLimit) < SwivelSyncStep) return;
        float now = Time.unscaledTime;
        if (now < nextSwivelSync) return;
        sentSwivelLimit = clamped;
        nextSwivelSync = now + SwivelSyncInterval;
        X76Net.Request(aircraft, X76Net.BrakeTiltAction, (byte)Mathf.RoundToInt(clamped));
    }

    private static float Shape(float input, float deadzone)
    {
        float amount = Mathf.InverseLerp(deadzone, 1f, Mathf.Abs(input));
        return Mathf.Sign(input) * amount * Mathf.Lerp(0.8f, 1f, amount);
    }

    private void Seed()
    {
        bool fast = aircraft.speed > CruiseSeedSpeed && aircraft.radarAlt > HoverAlt;
        if (fast)
        {
            stopFold.Reset(X76StopFoldPhase.StopFoldJetCruise, 0f);
            SetRequestMode(X76FlightRequestMode.Auto, announce: false);
        }
        else
        {
            stopFold.Reset(X76StopFoldPhase.VtolHover, 90f);
            SetRequestMode(X76FlightRequestMode.Auto, announce: false);
        }
        if (propulsion != null)
        {
            propulsion.angle = stopFold.TiltDeg;
            propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, stopFold.TiltDeg);
        }
        if (!hinted && GameManager.IsLocalAircraft(aircraft))
        {
            hinted = true;
            X76Control.Say("X-76 SPRINT: AUTO STOP-FOLD ACTIVE (RADIAL MENU FOR MODE / HOIST / RAMP)", 6f);
        }
    }
}
