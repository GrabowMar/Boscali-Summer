using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

[DefaultExecutionOrder(-100)]
internal sealed class Sv78Propulsion : MonoBehaviour
{
    private const float HoverAlt = 1.5f;
    private const float CruiseSeedSpeed = 78f;
    private const float HoverMaxTilt = 42f;
    private const float HoverForwardSpeed = 32f;
    private const float HoverReverseSpeed = 18f;
    private const float HoverSideSpeed = 24f;
    private const float HoverAttitudeP = 36f;
    private const float HoverAttitudeD = 12f;
    private const float HoverMaxTiltAccel = 36f;
    private const float HoverYawRate = 1.8f;
    private const float HoverYawGain = 6.2f;
    private const float HoverMaxYawAccel = 9.5f;
    private const float HoverDirectShare = 0.38f;
    private const float StickDeadzone = 0.055f;
    private const float ThrottleDeadband = 0.07f;
    private const float HoverClimbSpeed = 16f;
    private const float HoverDescentSpeed = 10f;
    private const float HoverVertGain = 1.8f;
    private const float HoverHorizGain = 2.8f;
    private const float HoverReserve = 0.94f;
    private const float HoverMinHorizAccel = 1.4f;
    private const float HoldLatchSpeed = 0.65f;
    private const float HoldLatchClimb = 0.65f;
    private const float HoldPosGain = 0.7f;
    /// <summary>The game's landing pattern banks up to 100 degrees at 90 m/s, where this wing holds height to about 40.</summary>
    internal const float AiBankLimit = 40f;
    private const float HoldPosMaxSpeed = 3f;
    private const float HoldAltGain = 0.5f;
    private const float HoldAltMaxSpeed = 2f;
    private const float AxisLockFrom = 0.2f;
    private const float AxisLockTo = 0.4f;

    internal const float CruiseSwivelLimit = 90f;
    internal const float BrakeSwivelLimit = 97.5f;
    private const float SwivelSyncInterval = 0.12f;
    private const float SwivelSyncStep = 3f;

    private static readonly string[] ModeNames = { "AUTO", "HOVER", "TILT", "JET" };
    private static readonly string[] PhaseNames = { "HOVER", "TILT", "INDEX", "JET FOLD" };
    private static bool hinted;

    private readonly Sv78StopFoldState stopFold = new Sv78StopFoldState();

    private Aircraft aircraft;
    private DuctedThrustSystem propulsion;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    [SerializeField] private Transform rotorNozzleL;
    [SerializeField] private Transform rotorNozzleR;
    [SerializeField] private JetNozzle jetNozzleL;
    [SerializeField] private JetNozzle jetNozzleR;
    [SerializeField] private Transform exhaustL;
    [SerializeField] private Transform exhaustR;
    private AnimationCurve availableThrust;
    private ControlInputs inputs;
    private PilotBaseState commandSource;
    private Sv78Damage damage;
    private Sv78StealthSystems stealth;

    private AeroPart[] aeroParts;
    private Rigidbody[] partBodies;
    private Rigidbody[] uniqueBodies;
    private int uniqueBodyCount;
    private float[] baseDrag;
    private float[] appliedDragDelta;
    private float lastAppliedDragMult = 1f;

    private Vector3 stick;
    private Vector3 rotorMix;
    private Vector2 attitudeTrim;
    private GlobalPosition holdPoint;
    private bool seeded;
    private bool holdingPlanar;
    private bool holdingAltitude;
    private bool convertingForward;
    private float pilotThrottle;
    private float collectiveTrim;
    private float mixAuthority;
    private float collectiveCommand;
    private float holdAltitude;
    private float lastHoverStep;
    private float hoverVectorDeg;
    private float remoteSwivelLimit = CruiseSwivelLimit;
    private float sentSwivelLimit = CruiseSwivelLimit;
    private float nextSwivelSync;

    internal Aircraft Owner => aircraft;
    internal Vector3 PilotLevers { get; private set; }
    internal Sv78FlightRequestMode RequestMode { get; private set; } = Sv78FlightRequestMode.Auto;
    internal Sv78StopFoldPhase Phase => stopFold.Phase;
    internal float TiltDeg => stopFold.TiltDeg;
    internal float FeatherDeg => stopFold.FeatherDeg;
    internal float FoldDeg => stopFold.FoldDeg;
    internal float StowDeg => stopFold.StowDeg;
    internal float RotorRpmRatio => stopFold.RotorRpmRatio;
    internal float RotorPhaseDeg => stopFold.RotorPhaseDeg;
    internal float FanShare => stopFold.FanShare;
    internal bool IsStowedAndStopped => stopFold.IsStowedAndStopped;

    internal bool JetPlumeActive =>
        aircraft != null &&
        !aircraft.disabled &&
        aircraft.Ignition &&
        stopFold.FanShare > 0.18f &&
        (engine == null || engine.GetRPMRatio() > 0.2f);

    internal float MirroredSwivelLimit =>
        propulsion != null && GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled
            ? Mathf.Clamp(propulsion.swivelLimit, CruiseSwivelLimit, BrakeSwivelLimit)
            : remoteSwivelLimit;

    internal static string ModeLabel(Sv78FlightRequestMode mode) => ModeNames[(int)mode];
    internal static string PhaseLabel(Sv78StopFoldPhase phase) => PhaseNames[(int)phase];
    internal static void ResetStatic() => hinted = false;

    internal void BindNozzles(Transform rotorL, Transform rotorR, JetNozzle fanL, JetNozzle fanR, Transform exhaustLeft, Transform exhaustRight)
    {
        rotorNozzleL = rotorL;
        rotorNozzleR = rotorR;
        jetNozzleL = fanL;
        jetNozzleR = fanR;
        exhaustL = exhaustLeft;
        exhaustR = exhaustRight;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        engine = GetComponentInChildren<Turbofan>(true);
        damage = GetComponent<Sv78Damage>();
        stealth = GetComponent<Sv78StealthSystems>();
        if (propulsion != null)
        {
            nozzles = propulsion.nozzles;
            availableThrust = propulsion.thrustAtAirspeed;
            if (jetNozzleL == null && nozzles != null && nozzles.Length >= 4)
            {
                jetNozzleL = nozzles[2];
                jetNozzleR = nozzles[3];
            }
        }
        inputs = aircraft.GetInputs();
        CacheAeroParts();
        // Pre-seed helipad VTOL hover pose immediately so frame 0 and Hangar previews start in 90 deg VTOL mode
        stopFold.Reset(Sv78StopFoldPhase.VtolHover, Sv78StopFoldState.HoverTiltDeg);
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.angle = Sv78StopFoldState.HoverTiltDeg;
            propulsion.swivelLimit = CruiseSwivelLimit;
        }
        if (inputs != null) inputs.customAxis1 = 0f;
    }

    private void OnEnable() => Sv78Net.Active.Add(this);

    private void Start()
    {
        if (!seeded && aircraft != null) Seed();
        if (engine != null) engine.OnEngineDisable += OnEngineDisable;
        if (jetNozzleL != null && jetNozzleL.part != null) jetNozzleL.part.OnDetach += OnNacelleDetached;
        if (jetNozzleR != null && jetNozzleR.part != null) jetNozzleR.part.OnDetach += OnNacelleDetached;
    }

    private void OnDestroy()
    {
        if (engine != null) engine.OnEngineDisable -= OnEngineDisable;
        if (jetNozzleL != null && jetNozzleL.part != null) jetNozzleL.part.OnDetach -= OnNacelleDetached;
        if (jetNozzleR != null && jetNozzleR.part != null) jetNozzleR.part.OnDetach -= OnNacelleDetached;
    }

    // Runs on every peer and also after the aircraft is disabled, when FixedUpdate no longer sets the shares:
    // the falling nacelle must not keep thrusting or glowing to IR seekers (its roar is the aircraft's own sound now).
    private void OnNacelleDetached(UnitPart nacelle)
    {
        if (nozzles == null) return;
        foreach (JetNozzle nozzle in nozzles)
        {
            if (nozzle == null || nozzle.part != nacelle) continue;
            nozzle.thrustProportion = 0f;
            nozzle.pitchThrust = 0f;
            nozzle.rollThrust = 0f;
            if (aircraft != null && nozzle.irSource != null) aircraft.RemoveIRSource(nozzle.irSource);
        }
    }

    // Stock FailureEffect would start under the hull (the force transforms ride the CG line); smoke the attached exhausts.
    private void OnEngineDisable()
    {
        SpawnFailureSmoke(jetNozzleL, exhaustL);
        SpawnFailureSmoke(jetNozzleR, exhaustR);
    }

    private static void SpawnFailureSmoke(JetNozzle nozzle, Transform exhaust)
    {
        if (nozzle == null || exhaust == null || nozzle.failureEffect == null || nozzle.part == null || nozzle.part.IsDetached()) return;
        GameObject smoke = Instantiate(nozzle.failureEffect, exhaust);
        // Same pose as stock FailureEffect relative to the force transform, moved to the exhaust.
        smoke.transform.SetPositionAndRotation(exhaust.position, nozzle.transform.rotation * smoke.transform.localRotation);
    }

    private void OnDisable()
    {
        Sv78Net.Active.Remove(this);
        remoteSwivelLimit = CruiseSwivelLimit;
        sentSwivelLimit = CruiseSwivelLimit;
        nextSwivelSync = 0f;
    }

    private void CacheAeroParts()
    {
        aeroParts = GetComponentsInChildren<AeroPart>(true);
        partBodies = new Rigidbody[aeroParts.Length];
        uniqueBodies = new Rigidbody[aeroParts.Length];
        baseDrag = new float[aeroParts.Length];
        appliedDragDelta = new float[aeroParts.Length];
        for (int i = 0; i < aeroParts.Length; i++)
            baseDrag[i] = aeroParts[i] != null ? aeroParts[i].dragArea : 0f;

        // LandingGear writes absolute drag to its parent throughout the gear cycle.
        // Exclude those parts so unfolding never restores a delta the gear already erased.
        foreach (LandingGear leg in GetComponentsInChildren<LandingGear>(true))
        {
            int index = Array.IndexOf(aeroParts, leg.attachedPart);
            if (index >= 0) baseDrag[index] = 0f;
        }
    }

    internal void SetRemoteSwivelLimit(float degrees)
    {
        remoteSwivelLimit = Mathf.Clamp(degrees, CruiseSwivelLimit, BrakeSwivelLimit);
        if (propulsion != null && !GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled)
            propulsion.swivelLimit = remoteSwivelLimit;
    }

    internal void SetRequestMode(Sv78FlightRequestMode mode, bool announce = true)
    {
        if (RequestMode == mode) return;
        RequestMode = mode;
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        if (propulsion != null) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say("SV-78 MODE: " + ModeNames[(int)mode]);
    }

    internal void ToggleHoverOrCruise()
    {
        Sv78FlightRequestMode next = stopFold.Phase == Sv78StopFoldPhase.StopFoldJetCruise || RequestMode == Sv78FlightRequestMode.JetCruise
            ? Sv78FlightRequestMode.Hover
            : Sv78FlightRequestMode.JetCruise;
        Sv78Net.Request(aircraft, Sv78Net.ModeAction, (byte)next);
    }

    internal void CaptureCommand(Vector3 rawAxes)
    {
        if (aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null ||
            !(aircraft.pilots[0].currentState is PilotPlayerState player)) return;

        commandSource = player;
        stick = new Vector3(Shape(rawAxes.z, StickDeadzone), Shape(rawAxes.y, StickDeadzone), Shape(rawAxes.x, StickDeadzone));
        stick.y *= Mathf.Abs(stick.y) * 0.5f + 0.5f;
        float throttle = player.simulatedThrottle;
        if (PlayerSettings.throttleUseNegative) throttle = 0.5f * (throttle + 1f);
        if (player.collective && PlayerSettings.invertCollective) throttle = 1f - throttle;
        pilotThrottle = Mathf.Clamp01(throttle);
        PilotLevers = new Vector3(Mathf.Clamp(rawAxes.x, -1f, 1f), Mathf.Clamp(rawAxes.z, -1f, 1f), pilotThrottle);

        if (aircraft.disabled || !aircraft.Ignition || aircraft.IsAutoHoverEnabled()) return;
        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter == null || filter.flyByWire == null || !filter.flyByWire.Enabled) return;
        if (stopFold.Phase == Sv78StopFoldPhase.VtolHover ||
            (stopFold.Phase == Sv78StopFoldPhase.TiltTransition && stopFold.TiltDeg > 35f && aircraft.speed < 60f))
        {
            // While the rotors control attitude, native FBW sees a sustained rate error.
            // Keep its integrators neutral so conversion cannot release a stored nose-down command.
            filter.flyByWire.pitchAdjuster = 0f;
            filter.flyByWire.i = 0f;
            filter.flyByWire.rollTrim = 0f;
        }
        else if (convertingForward && aircraft.flightAssist && aircraft.rb != null &&
                 pilotThrottle >= 0.5f && stick.z == 0f && transform.up.y > 0.7f)
        {
            // With the cyclic centered during conversion, arrest sink through the native
            // pitch-rate controller. Pilot pitch input takes priority immediately.
            float speed = Mathf.Max(1f, aircraft.speed);
            float pitch = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            // Inverse dynamic-pressure trim curve, about 8° at 100 m/s and level at 200 m/s.
            float trim = Mathf.Clamp(110000f / (speed * speed) - 2.8f, 0f, 11f);
            float rateCommand = aircraft.rb.linearVelocity.y * 0.035f + (pitch - trim) * 0.045f;
            inputs.pitch = Mathf.Clamp(rateCommand, -0.45f, 0.45f) * Mathf.InverseLerp(155f, 105f, speed);
        }
    }

    internal bool HasPlayerCommand =>
        commandSource != null && aircraft.pilots != null && aircraft.pilots.Length > 0 &&
        aircraft.pilots[0] != null && aircraft.pilots[0].currentState == commandSource;

    private float ForwardSpeed()
    {
        // Measure horizontal travel along the hover heading even when cyclic pitches the
        // nose down. In cruise, keep the full forward component through climbs and dives.
        if (aircraft.rb == null) return aircraft.speed;
        Vector3 velocity = aircraft.rb.linearVelocity - SurfaceVelocity(aircraft.radarAlt);
        Vector3 axis = transform.forward;
        if (stopFold.Phase == Sv78StopFoldPhase.VtolHover || stopFold.Phase == Sv78StopFoldPhase.TiltTransition)
            axis = Vector3.ProjectOnPlane(axis, Vector3.up).normalized;
        return Mathf.Max(0f, Vector3.Dot(axis, velocity));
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
        bool manual = local && HasPlayerCommand && !aircraft.IsAutoHoverEnabled();
        if (!manual)
        {
            stick = Vector3.zero;
            hoverVectorDeg = 0f;
        }
        float dt = Time.fixedDeltaTime;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        float forwardSpeed = ForwardSpeed();
        Sv78StopFoldPhase targetPhase = Sv78AutoModeScheduler.ResolveTarget(
            RequestMode, stopFold.Phase, forwardSpeed, aircraft.radarAlt, gearDown);

        float hoverTiltTarget = Sv78StopFoldState.HoverTiltDeg;
        bool aiFlown = !local && aircraft.LocalSim && aircraft.Player == null && aircraft.Ignition && !aircraft.IsAutoHoverEnabled();
        if (targetPhase == Sv78StopFoldPhase.VtolHover && stopFold.Phase == Sv78StopFoldPhase.VtolHover && manual)
            hoverTiltTarget = ComputeHoverTiltTarget();
        else if (targetPhase == Sv78StopFoldPhase.VtolHover && forwardSpeed > 40f)
            hoverTiltTarget = BrakeSwivelLimit;
        else if (aiFlown && inputs != null)
            hoverTiltTarget = Sv78AutoModeScheduler.AiHoverTiltDeg(aircraft.radarAlt < HoverAlt, inputs.throttle);
        if (targetPhase == Sv78StopFoldPhase.VtolHover && aircraft.IsAutoHoverEnabled() && aircraft.speed > 4f && aircraft.radarAlt > 2f)
            hoverTiltTarget = Mathf.Max(hoverTiltTarget, Mathf.Lerp(Sv78StopFoldState.HoverTiltDeg, BrakeSwivelLimit, Mathf.InverseLerp(4f, 32f, aircraft.speed)));
        // Another player's tilt comes in with their synced inputs; past 90 degrees, with the swivel-limit message.
        if (!aircraft.LocalSim && inputs != null)
            hoverTiltTarget = remoteSwivelLimit > CruiseSwivelLimit + .5f ? remoteSwivelLimit :
                CruiseSwivelLimit * (1f - Mathf.Clamp01(inputs.customAxis1));

        float transitionFloorDeg = ComputeTransitionTiltFloorDeg(forwardSpeed);
        bool quietHover = stealth != null && stealth.QuietRotor;
        bool wasHovering = stopFold.Phase == Sv78StopFoldPhase.VtolHover;
        stopFold.Step(targetPhase, dt, hoverTiltTarget, transitionFloorDeg, quietHover);
        if (!manual || targetPhase == Sv78StopFoldPhase.VtolHover || forwardSpeed >= 155f)
            convertingForward = false;
        else if (wasHovering && stopFold.Phase == Sv78StopFoldPhase.TiltTransition)
            convertingForward = true;

        Vector3 compositeComWorld = ComputeCompositeCenterOfMass(out bool hasCom);
        Vector3 liveCgLocal = hasCom ? transform.InverseTransformPoint(compositeComWorld) : new Vector3(0f, -0.74f, 0f);
        // A detached nacelle's nozzles fly with it: leave them alone instead of pulling them back to the hull CG.
        bool detachedL = damage != null && damage.IsNacelleDetached(0);
        bool detachedR = damage != null && damage.IsNacelleDetached(1);
        // Set nozzle orientations explicitly in aircraft frame so visual pylon tilt can never double-rotate thrust!
        Quaternion tiltWorld = aircraft.transform.rotation * Quaternion.AngleAxis(-stopFold.TiltDeg, Vector3.right);
        if (!detachedL) AimNozzles(rotorNozzleL, jetNozzleL, liveCgLocal, tiltWorld);
        if (!detachedR) AimNozzles(rotorNozzleR, jetNozzleR, liveCgLocal, tiltWorld);
        ApplyPropulsionSharesAndDrag(detachedL, detachedR);

        propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, stopFold.TiltDeg);
        propulsion.angle = stopFold.TiltDeg;
        if (inputs != null && aircraft.LocalSim)
            inputs.customAxis1 = 1f - Mathf.Clamp01(stopFold.TiltDeg / Mathf.Max(1f, propulsion.swivelLimit));

        if (local) SyncSwivelLimit(propulsion.swivelLimit);
        else if (!aircraft.LocalSim)
        {
            propulsion.swivelLimit = remoteSwivelLimit;
            return;
        }

        if (stopFold.Phase == Sv78StopFoldPhase.VtolHover && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
        {
            Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
            if (body != null)
            {
                if (!hasCom) compositeComWorld = body.worldCenterOfMass;
                if (manual)
                {
                    Vector3 relVel = body.linearVelocity - SurfaceVelocity(aircraft.radarAlt);
                    ApplyHoverFlight(body, compositeComWorld, relVel, aircraft.radarAlt, quietHover);
                }
                else
                {
                    StabilizeUncommandedHover(body, compositeComWorld);
                }
            }
        }
        else if (stopFold.Phase == Sv78StopFoldPhase.TiltTransition && aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition)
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
                    if (aircraft.radarAlt < 45f && body.linearVelocity.y < -4f && inputs != null)
                        inputs.throttle = Mathf.Max(inputs.throttle, 0.75f);
                }
                else
                {
                    StabilizeTransitionFlight(body, compositeComWorld, forwardSpeed, manual, aiFlown);
                }
            }
        }
        else
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            // DVEPS 35 m AGL Nap-of-Earth Terrain-Following Auto-Hold in high-speed jet cruise!
            if (local && stealth != null && stealth.TfrNoe && aircraft.speed >= Sv78StealthSuiteState.TfrMinSpeedMs &&
                aircraft.LocalSim && !aircraft.disabled && aircraft.Ignition && inputs != null && Mathf.Abs(stick.z) < 0.12f)
            {
                Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
                float vy = body != null ? body.linearVelocity.y : 0f;
                float tfrPitch = Sv78StealthSuiteState.ComputeTfrPitchCommand(
                    aircraft.radarAlt, stealth.TerrainAheadClearanceM, vy);
                // The command is positive for climb, while positive inputs.pitch is nose down.
                inputs.pitch = Mathf.Lerp(inputs.pitch, -tfrPitch, 0.65f);
            }
        }
    }

    private Vector3 ComputeCompositeCenterOfMass(out bool hasCom)
    {
        if (aeroParts == null || aeroParts.Length == 0)
        {
            hasCom = false;
            return transform.position;
        }
        RefreshUniqueBodies();
        Vector3 weightedSum = Vector3.zero;
        float totalMass = 0f;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            weightedSum += rb.worldCenterOfMass * rb.mass;
            totalMass += rb.mass;
        }
        if (totalMass <= 1f) { hasCom = false; return transform.position; }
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
        // The body list was refreshed by ComputeCompositeCenterOfMass earlier in this FixedUpdate.
        bool appliedAny = false;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            rb.AddTorque(angularAccel, ForceMode.Acceleration);
            rb.AddForce(Vector3.Cross(angularAccel, rb.worldCenterOfMass - compositeComWorld), ForceMode.Acceleration);
            appliedAny = true;
        }
        if (!appliedAny && primaryBody != null) primaryBody.AddTorque(angularAccel, ForceMode.Acceleration);
    }

    // Distinct rigidbodies of the attached parts. They change only on a physics-mode switch or a detach,
    // so the per-step cost is one pass; the dedupe reruns only after a change.
    private void RefreshUniqueBodies()
    {
        bool changed = false;
        for (int i = 0; i < aeroParts.Length; i++)
        {
            AeroPart part = aeroParts[i];
            Rigidbody rb = part != null && !part.IsDetached() ? part.rb : null;
            if (rb != partBodies[i]) { partBodies[i] = rb; changed = true; }
        }
        if (!changed) return;
        uniqueBodyCount = 0;
        for (int i = 0; i < partBodies.Length; i++)
        {
            Rigidbody rb = partBodies[i];
            if (rb != null && Array.IndexOf(uniqueBodies, rb, 0, uniqueBodyCount) < 0) uniqueBodies[uniqueBodyCount++] = rb;
        }
    }

    private void AimNozzles(Transform rotorNozzle, JetNozzle fanNozzle, Vector3 liveCgLocal, Quaternion tiltWorld)
    {
        AlignNozzleToCg(rotorNozzle, liveCgLocal.y, liveCgLocal.z, alignZ: true);
        if (rotorNozzle != null) rotorNozzle.rotation = tiltWorld;
        if (fanNozzle == null) return;
        AlignNozzleToCg(fanNozzle.transform, liveCgLocal.y, liveCgLocal.z, alignZ: false);
        fanNozzle.transform.rotation = aircraft.transform.rotation;
    }

    private void AlignNozzleToCg(Transform nozzle, float liveCgY, float liveCgZ, bool alignZ)
    {
        if (nozzle == null || aircraft == null) return;
        Vector3 acLocal = transform.InverseTransformPoint(nozzle.position);
        bool moved = false;
        if (Mathf.Abs(acLocal.y - liveCgY) > 0.005f) { acLocal.y = liveCgY; moved = true; }
        if (alignZ && Mathf.Abs(acLocal.z - liveCgZ) > 0.005f) { acLocal.z = liveCgZ; moved = true; }
        if (moved) nozzle.position = transform.TransformPoint(acLocal);
    }

    private void StabilizeUncommandedHover(Rigidbody body, Vector3 compositeComWorld)
    {
        if (body == null || engine == null) return;
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float tiltAuth = stopFold.Phase == Sv78StopFoldPhase.TiltTransition
            ? Mathf.Max(0.45f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 70f, stopFold.TiltDeg)))
            : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, stopFold.TiltDeg));
        float authority = thrustAuth * tiltAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 desiredUp = Vector3.up;
        if (aircraft.IsAutoHoverEnabled() && aircraft.radarAlt > 1.5f)
        {
            Vector3 planarVel = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            float planarSpeed = planarVel.magnitude;
            if (planarSpeed > 4f)
            {
                Vector3 brakeDir = -planarVel / planarSpeed;
                float flareDeg = Mathf.InverseLerp(4f, 42f, planarSpeed) * 14f;
                desiredUp = (Vector3.up + brakeDir * Mathf.Tan(flareDeg * Mathf.Deg2Rad)).normalized;
                body.AddForce(brakeDir * (Mathf.Clamp((planarSpeed - 3.5f) * 0.14f, 0f, 4.5f) * authority), ForceMode.Acceleration);
            }
        }
        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltAccel = Vector3.ClampMagnitude(Vector3.Cross(up, desiredUp) * 20f - tiltOmega * 7.5f, 26f);
        float yawAccel = Mathf.Clamp(-currentYaw * 5.0f, -6f, 6f);
        ApplyCompositeTorque(body, compositeComWorld, (tiltAccel + up * yawAccel) * authority);
    }

    private void StabilizeTransitionFlight(Rigidbody body, Vector3 compositeComWorld, float forwardSpeed, bool manual, bool aiFlown)
    {
        if (body == null || engine == null || forwardSpeed >= 82f) return;
        float speedFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(58f, 82f, forwardSpeed));
        float tiltAuth = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, stopFold.TiltDeg));
        float thrustAuth = Mathf.InverseLerp(0.05f, 0.40f, engine.GetThrustRatio());
        float authority = speedFade * tiltAuth * thrustAuth * (damage != null ? damage.HoverStability : 1f);
        if (authority <= 0.01f) return;

        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);
        float pitchDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, -8f, 14f);
        // Carry a little incidence as the wing takes the load, then fade out and let native flight controls take over.
        float incidence = 7f * Mathf.InverseLerp(22f, 58f, forwardSpeed);
        if (manual)
        {
            // Cyclic remains effective at low dynamic pressure.
            pitchDeg = Mathf.Clamp(incidence - stick.z * 11f - body.linearVelocity.y * 0.4f, -12f, 16f);
        }
        else if (aiFlown && inputs != null && inputs.throttle > 0.9f)
        {
            // The autopilot leaves the nose flat after a lift-off: too little for the wing, and it sinks back onto the runway.
            pitchDeg = Mathf.Clamp(Mathf.Max(pitchDeg, incidence - body.linearVelocity.y * 0.4f), -8f, 14f);
        }
        Vector3 safeUp = Vector3.Cross((heading + Vector3.up * Mathf.Tan(pitchDeg * Mathf.Deg2Rad)).normalized, right).normalized;
        if (manual) safeUp = Quaternion.AngleAxis(-stick.x * 32f, heading) * safeUp;
        else if (aiFlown)
        {
            // As with the pitch: the bank the autopilot flies stands, up to its limit. Levelling the wings kept it from turning.
            float bank = Vector3.SignedAngle(right, transform.right, heading);
            safeUp = Quaternion.AngleAxis(Mathf.Clamp(bank, -AiBankLimit, AiBankLimit), heading) * safeUp;
        }
        float currentYaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 tiltOmega = body.angularVelocity - up * currentYaw;
        Vector3 tiltAccel = Vector3.ClampMagnitude(Vector3.Cross(up, safeUp) * 16f - tiltOmega * 6.0f, 22f);
        if (manual)
        {
            float yawRate = Mathf.Lerp(HoverYawRate, 0.4f, Mathf.InverseLerp(0f, 60f, forwardSpeed));
            tiltAccel += up * Mathf.Clamp((stick.y * yawRate - currentYaw) * 4f, -6f, 6f);
        }
        ApplyCompositeTorque(body, compositeComWorld, tiltAccel * authority);
    }

    private float ComputeTransitionTiltFloorDeg(float speedMs)
    {
        // Only the rotor share can support weight as the wing gradually takes over.
        float wingLiftFrac = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(26f, 78f, speedMs));
        if (wingLiftFrac >= 0.999f) return 0f;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float unsupportedN = (1f - wingLiftFrac) * mass * Physics.gravity.magnitude;
        float availN = (availableThrust != null ? availableThrust.Evaluate(speedMs) : Sv78Template.HoverMaxThrust)
                     * (damage != null ? damage.RotorThrustCapacity : 1f)
                     * (1f - stopFold.FanShare)
                     * Mathf.Max(0.65f, engine != null ? engine.GetThrustRatio() : 1f);
        float holdDeg = Mathf.Asin(Mathf.Clamp01(unsupportedN / Mathf.Max(1f, availN))) * Mathf.Rad2Deg;
        return Mathf.Clamp(holdDeg, 0f, 68f);
    }

    private float ComputeHoverTiltTarget()
    {
        if (aircraft.radarAlt <= 0.35f)
            return 90f - Mathf.Clamp01(stick.z) * 18f * Mathf.InverseLerp(6.5f, 3f, aircraft.speed);
        if (stick.z < -0.15f && aircraft.speed > 16f)
            return Mathf.Lerp(90f, BrakeSwivelLimit, Mathf.Clamp01(-stick.z));
        return 90f - hoverVectorDeg;
    }

    private void ApplyHoverFlight(Rigidbody body, Vector3 compositeComWorld, Vector3 relativeVelocity, float altitude, bool quietHover)
    {
        float rotorCap = (damage != null ? damage.RotorThrustCapacity : 1f) * (quietHover ? 0.86f : 1.0f);
        if (!aircraft.Ignition || rotorCap <= 0.01f)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }

        bool airborne = altitude > 0.35f;
        float dt = Time.fixedDeltaTime;
        if (Time.fixedTime - lastHoverStep > dt * 1.5f || !airborne)
        {
            holdingPlanar = holdingAltitude = false;
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
        }
        lastHoverStep = Time.fixedTime;

        GlobalPosition position = body.position.ToGlobalPosition();
        Vector3 surfaceVelocity = body.linearVelocity - relativeVelocity;
        Vector3 up = transform.up;
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < 0.001f) heading = Vector3.Cross(transform.right, Vector3.up);
        heading.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, heading);

        float g = Physics.gravity.magnitude;
        float mass = Mathf.Max(1f, aircraft.GetMass());
        float nominalThrust = (availableThrust != null ? availableThrust.Evaluate(aircraft.speed) : Sv78Template.HoverMaxThrust) * rotorCap;

        if (!airborne && pilotThrottle <= 0.5f + ThrottleDeadband)
        {
            // Taxi with forward rotor tilt and nose-wheel steering. Trying to arrest
            // horizontal motion here pitches the nose up and unloads the steering wheel.
            hoverVectorDeg = 0f;
            rotorMix = Vector3.zero;
            mixAuthority = 1f;
            collectiveCommand = pilotThrottle * Mathf.Min(0.65f, g * mass / Mathf.Max(1f, nominalThrust));
            ApplyHoverMix();
            return;
        }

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
            holdPoint = position;
        }
        if (holdingPlanar)
        {
            holdPoint += surfaceVelocity * dt;
            desiredVelocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - position, Vector3.up) * HoldPosGain, HoldPosMaxSpeed);
        }

        Vector3 planarError = desiredVelocity - planarVelocity;
        float maxTilt = Mathf.Lerp(10f, HoverMaxTilt, Mathf.InverseLerp(0.35f, 5f, altitude)) * Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(26f, 55f, aircraft.speed));
        float reservedAccel = nominalThrust * HoverReserve / mass;
        float horizontalBudget = Mathf.Sqrt(Mathf.Max(0f, reservedAccel * reservedAccel - g * g));
        float maxHorizontalAccel = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(HoverMinHorizAccel, horizontalBudget));
        Vector3 horizontalAccel = Vector3.ClampMagnitude(planarError * HoverHorizGain, maxHorizontalAccel);
        Vector3 desiredThrust = (Vector3.up * g + horizontalAccel).normalized;

        float forwardAccel = airborne ? Vector3.Dot(heading, horizontalAccel) : 0f;
        float vector = Mathf.Clamp(forwardAccel * 1.4f, 0f, 14f);
        hoverVectorDeg = airborne ? vector : 0f;
        // Compensate fuselage pitch only by the ACTUAL forward rotor tilt currently achieved so net thrust == desiredThrust!
        float actualForwardTilt = Mathf.Clamp(90f - stopFold.TiltDeg, 0f, 16f);
        Vector3 desiredUp = Quaternion.AngleAxis(-actualForwardTilt, right) * desiredThrust;

        // A cruise-speed wing still carries the aircraft during conversion. Limit the
        // nose-up flare until it unloads and use the presented rotor disks for braking.
        float approachSpeed = Vector3.Dot(planarVelocity, heading);
        float fastApproach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 65f, approachSpeed));
        if (airborne && fastApproach > 0f)
        {
            float flareLimit = Mathf.Clamp(52000f / (approachSpeed * approachSpeed) - 3f - relativeVelocity.y * 0.3f, -6f, 10f);
            float flare = Mathf.Atan2(-Vector3.Dot(desiredUp, heading), desiredUp.y) * Mathf.Rad2Deg;
            desiredUp = Quaternion.AngleAxis(Mathf.Max(0f, flare - flareLimit) * fastApproach, right) * desiredUp;
            hoverVectorDeg = Mathf.Lerp(hoverVectorDeg, CruiseSwivelLimit - BrakeSwivelLimit, fastApproach);
            float diskDrag = 0.5f * aircraft.airDensity * approachSpeed * approachSpeed * 6f;
            float brake = Mathf.Min(diskDrag, mass * 6f) * fastApproach * rotorCap;
            body.AddForceAtPosition(-heading * brake, compositeComWorld);
        }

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
            float diffGain = Mathf.Lerp(0.14f, 0.07f, Mathf.InverseLerp(8f, 32f, aircraft.speed));
            float trimAuth = Mathf.InverseLerp(10f, 28f, aircraft.speed) * thrustAuth;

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

        float descent = Mathf.Lerp(0.85f, HoverDescentSpeed, Mathf.InverseLerp(0.4f, 18f, altitude));
        float climbStick = Shape((pilotThrottle - 0.5f) * 2f, ThrottleDeadband * 2f);
        float targetVertical = climbStick * (climbStick >= 0f ? HoverClimbSpeed : descent);
        if (climbStick != 0f) holdingAltitude = false;
        else if (airborne && !holdingAltitude && Mathf.Abs(relativeVelocity.y) < HoldLatchClimb)
        {
            holdingAltitude = true;
            holdAltitude = position.y;
        }
        if (holdingAltitude)
        {
            holdAltitude += surfaceVelocity.y * dt;
            targetVertical = Mathf.Clamp((holdAltitude - position.y) * HoldAltGain, -HoldAltMaxSpeed, HoldAltMaxSpeed);
        }

        float verticalError = targetVertical - relativeVelocity.y;
        float nozzleTilt = (90f - stopFold.TiltDeg) * Mathf.Deg2Rad;
        float vertProj = Mathf.Max(0.45f, up.y * Mathf.Cos(nozzleTilt) + transform.forward.y * Mathf.Sin(nozzleTilt));
        float accelToCollective = mass / Mathf.Max(1f, nominalThrust * vertProj);
        // The native fan spools over about a second. Damp excess thrust before the
        // resulting climb has time to reverse the altitude error and start a bobble.
        float excess = airborne && engine != null ? engine.GetThrustRatio() / accelToCollective - g : 0f;
        float demand = (g + Mathf.Clamp(verticalError * HoverVertGain - excess, -9f, 10f)) * accelToCollective;
        if (airborne && demand + collectiveTrim > 0f && demand + collectiveTrim < 1f)
            collectiveTrim = Mathf.Clamp(collectiveTrim + verticalError * 0.055f * dt, -0.2f, 0.2f);
        float collective = Mathf.Clamp01(demand + collectiveTrim);
        mixAuthority = authority;
        collectiveCommand = Mathf.Lerp(pilotThrottle, collective, authority);
        ApplyHoverMix();
    }

    internal void ApplyHoverMix()
    {
        if (mixAuthority <= 0f || aircraft == null || aircraft.disabled || aircraft.IsAutoHoverEnabled() ||
            !HasPlayerCommand || inputs == null) return;

        inputs.pitch = Mathf.Lerp(inputs.pitch, rotorMix.x, mixAuthority);
        // The nose wheel reads ControlInputs.yaw directly. Give it full rudder travel
        // while on the ground, independent of the rotor yaw-rate controller.
        if (aircraft.radarAlt > 0.35f)
            inputs.yaw = Mathf.Lerp(inputs.yaw, rotorMix.y, mixAuthority);
        inputs.roll = Mathf.Lerp(inputs.roll, rotorMix.z, mixAuthority);
        inputs.throttle = collectiveCommand;
    }

    private void ApplyPropulsionSharesAndDrag(bool detachedL, bool detachedR)
    {
        float fanShare = stopFold.FanShare;
        float rotorShare = 1f - fanShare;
        float hoverAuthority = 0.20f * Mathf.Sin(stopFold.TiltDeg * Mathf.Deg2Rad);
        float healthL = damage != null ? damage.NacelleHealth(0) : 1f;
        float healthR = damage != null ? damage.NacelleHealth(1) : 1f;
        float quietCap = (stealth != null && stealth.QuietRotor && stopFold.Phase == Sv78StopFoldPhase.VtolHover) ? 0.88f : 1.0f;

        // Cross-shafted wing drive: one intact convertible engine still drives both rotors at reduced hover margin!
        // A rotor that left with its nacelle gets nothing through the cross-shaft.
        float crossShaftL = detachedL ? 0f : Mathf.Max(healthL, healthR * 0.65f);
        float crossShaftR = detachedR ? 0f : Mathf.Max(healthR, healthL * 0.65f);
        if (nozzles != null && nozzles.Length >= 2)
        {
            nozzles[0].thrustProportion = 0.5f * rotorShare * crossShaftL * quietCap;
            nozzles[1].thrustProportion = 0.5f * rotorShare * crossShaftR * quietCap;
            nozzles[0].rollThrust = hoverAuthority * crossShaftL;
            nozzles[1].rollThrust = -hoverAuthority * crossShaftR;
            nozzles[0].pitchThrust = 0f;
            nozzles[1].pitchThrust = 0f;
        }
        // Twin fixed nacelle convertible turbofan slot exhausts (direct jet thrust in jet cruise!)
        if (jetNozzleL != null)
        {
            jetNozzleL.thrustProportion = detachedL ? 0f : 0.5f * fanShare * healthL;
            jetNozzleL.pitchThrust = 0f;
            jetNozzleL.rollThrust = 0f;
        }
        if (jetNozzleR != null)
        {
            jetNozzleR.thrustProportion = detachedR ? 0f : 0.5f * fanShare * healthR;
            jetNozzleR.pitchThrust = 0f;
            jetNozzleR.rollThrust = 0f;
        }

        float dragMult = stopFold.DragMultiplier;
        if (aeroParts != null && Mathf.Abs(dragMult - lastAppliedDragMult) > 0.004f)
        {
            lastAppliedDragMult = dragMult;
            for (int i = 0; i < aeroParts.Length; i++)
            {
                AeroPart part = aeroParts[i];
                if (part == null || part.IsDetached()) continue;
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
        Sv78Net.Request(aircraft, Sv78Net.BrakeTiltAction, (byte)Mathf.RoundToInt(clamped));
    }

    private static float Shape(float input, float deadzone)
    {
        float amount = Mathf.InverseLerp(deadzone, 1f, Mathf.Abs(input));
        return Mathf.Sign(input) * amount * Mathf.Lerp(0.8f, 1f, amount);
    }

    private void Seed()
    {
        // A snapshot can set RequestMode before Start. Seed the physical pose exactly once and keep that request.
        bool fast = ForwardSpeed() > CruiseSeedSpeed && aircraft.radarAlt > HoverAlt;
        stopFold.Reset(fast ? Sv78StopFoldPhase.StopFoldJetCruise : Sv78StopFoldPhase.VtolHover);
        seeded = true;
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.angle = stopFold.TiltDeg;
            propulsion.swivelLimit = Mathf.Max(CruiseSwivelLimit, stopFold.TiltDeg);
        }
        if (inputs != null)
            inputs.customAxis1 = 1f - Mathf.Clamp01(stopFold.TiltDeg / Mathf.Max(1f, propulsion != null ? propulsion.swivelLimit : CruiseSwivelLimit));
        if (!hinted && GameManager.IsLocalAircraft(aircraft))
        {
            hinted = true;
            Sv78Control.Say("SV-78 SHEARWATER: XVS / DAIRCM / DRFM-ACS ONLINE. CONTROLS IN RADIAL FLIGHT MENU", 6f);
        }
    }
}
