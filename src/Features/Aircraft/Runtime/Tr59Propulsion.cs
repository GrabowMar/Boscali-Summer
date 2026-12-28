using System;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Flies the TR-59 on its two proprotors and its tail pushers: tilts the pods by speed, hands the thrust from one to the other,
/// holds the hover and steadies the conversion. Whoever simulates the aircraft runs it; the tilt reaches the others with the synced
/// inputs (customAxis1), which is all they need for the picture.</summary>
[DefaultExecutionOrder(-100)]
internal sealed class Tr59Propulsion : MonoBehaviour, INozzleGauge
{
    /// <summary>The game's landing pattern banks up to 100 degrees at 90 m/s, where this wing holds height to about 50.</summary>
    internal const float AiBankLimit = 50f;
    private const float GaugeRangeDeg = 90f;
    private const float CruiseSeedSpeed = 72f;
    private const float HoverMaxTilt = 38f;
    private const float HoverForwardSpeed = 30f, HoverReverseSpeed = 16f, HoverSideSpeed = 22f;
    private const float HoverAttitudeP = 34f, HoverAttitudeD = 12f, HoverMaxTiltAccel = 34f;
    private const float HoverYawRate = 1.7f, HoverYawGain = 6f, HoverMaxYawAccel = 9f;
    private const float HoverDirectShare = .38f;
    private const float StickDeadzone = .055f, ThrottleDeadband = .07f;
    private const float HoverClimbSpeed = 16f, HoverDescentSpeed = 10f;
    private const float HoverVertGain = 1.8f, HoverHorizGain = 2.8f;
    private const float HoverReserve = .94f, HoverMinHorizAccel = 1.4f;
    private const float HoldLatchSpeed = .65f, HoldLatchClimb = .65f;
    private const float HoldPosGain = .7f, HoldPosMaxSpeed = 3f, HoldAltGain = .5f, HoldAltMaxSpeed = 2f;
    private const float AxisLockFrom = .2f, AxisLockTo = .4f;

    private static readonly string[] ModeNames = { "AUTO", "HOVER", "TILT", "AIRPLANE" };

    private readonly Tr59TiltRotorState state = new Tr59TiltRotorState();

    [SerializeField] private Transform rotorNozzleL, rotorNozzleR, pusherNozzle;
    [SerializeField] private UnitPart podL, podR, tail, generators;

    private Aircraft aircraft;
    private DuctedThrustSystem propulsion;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    private ControlInputs inputs;
    private PilotBaseState commandSource;
    private AeroPart[] aeroParts;
    private Rigidbody[] partBodies, uniqueBodies;
    private int uniqueBodyCount;

    private Vector3 stick, rotorMix;
    private Vector2 attitudeTrim;
    private GlobalPosition holdPoint;
    private bool seeded, holdingPlanar, holdingAltitude, convertingForward, boundGauge;
    private PhysicalHUDAppManager boundHud;
    private float pilotThrottle, collectiveTrim, mixAuthority, collectiveCommand, holdAltitude, lastHoverStep, hoverVectorDeg;

    public float GetNozzleAngle() => state.TiltDeg;

    internal Tr59FlightRequestMode RequestMode { get; private set; } = Tr59FlightRequestMode.Auto;
    internal Tr59TiltPhase Phase => state.Phase;
    internal float TiltDeg => state.TiltDeg;
    internal float RotorRpmRatio => state.RotorRpmRatio;
    internal float PusherRpmRatio => state.PusherRpmRatio;
    internal float FlaperonDroop01 => state.FlaperonDroop01;
    internal bool PodLost(int side) => Lost(side == 0 ? podL : podR);
    internal bool TailLost => Lost(tail);

    internal bool OnGround => aircraft != null && (aircraft.IsLanded() || aircraft.radarAlt <= 1.25f &&
        (aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended));

    internal void Bind(Transform left, Transform right, Transform pushers, UnitPart leftPod, UnitPart rightPod, UnitPart tailPart, UnitPart generatorPart)
    {
        rotorNozzleL = left;
        rotorNozzleR = right;
        pusherNozzle = pushers;
        podL = leftPod;
        podR = rightPod;
        tail = tailPart;
        generators = generatorPart;
    }

    private static bool Lost(UnitPart part) => part == null || part.IsDetached();
    private static float Health(UnitPart part) => Lost(part) ? 0f : Mathf.Clamp01(part.hitPoints / 100f);

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        engine = GetComponentInChildren<Turbofan>(true);
        if (propulsion != null) nozzles = propulsion.nozzles;
        aeroParts = GetComponentsInChildren<AeroPart>(true);
        partBodies = new Rigidbody[aeroParts.Length];
        uniqueBodies = new Rigidbody[aeroParts.Length];
        if (aircraft != null)
        {
            inputs = aircraft.GetInputs();
            aircraft.onInitialize += OnAircraftInitialized;
        }
        state.Reset(Tr59TiltPhase.VtolHover, false); // pods up from the first frame, also in the hangar
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.angle = state.TiltDeg;
            propulsion.swivelLimit = GaugeRangeDeg;
        }
        if (inputs != null) inputs.customAxis1 = 0f;
    }

    private void Start()
    {
        if (!seeded && aircraft != null) Seed();
        if (nozzles == null) return;
        foreach (JetNozzle nozzle in nozzles)
            if (nozzle != null && nozzle.part != null) nozzle.part.OnDetach += OnNozzlePartDetached;
    }

    private void OnAircraftInitialized()
    {
        if (!seeded) Seed();
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= OnAircraftInitialized;
        if (nozzles == null) return;
        foreach (JetNozzle nozzle in nozzles)
            if (nozzle != null && nozzle.part != null) nozzle.part.OnDetach -= OnNozzlePartDetached;
    }

    private void OnNozzlePartDetached(UnitPart part)
    {
        foreach (JetNozzle nozzle in nozzles)
        {
            if (nozzle == null || nozzle.part != part) continue;
            nozzle.thrustProportion = nozzle.pitchThrust = nozzle.rollThrust = 0f;
            if (aircraft != null && nozzle.irSource != null) aircraft.RemoveIRSource(nozzle.irSource);
        }
    }

    private void Seed()
    {
        bool fast = ForwardSpeed() > CruiseSeedSpeed && aircraft.radarAlt > 1.5f;
        state.Reset(fast ? Tr59TiltPhase.AirplaneCruise : Tr59TiltPhase.VtolHover, aircraft.Ignition);
        seeded = true;
        ShowTilt();
    }

    private void ShowTilt()
    {
        if (propulsion != null)
        {
            propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            propulsion.swivelLimit = Mathf.Max(GaugeRangeDeg, state.TiltDeg);
            propulsion.angle = state.TiltDeg;
        }
        if (inputs != null) inputs.customAxis1 = 1f - Mathf.Clamp01(state.TiltDeg / GaugeRangeDeg);
    }

    // The donor's nozzle gauge looks for its engine by the donor's name; without this it stands still at 0.
    private void LateUpdate()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
        PhysicalHUDAppManager hud = SceneSingleton<PhysicalHUDAppManager>.i;
        if (hud == null || hud.Aircraft != aircraft || hud == boundHud && boundGauge) return;
        boundHud = hud;
        boundGauge = false;
        if (hud.Apps == null) return;
        foreach (PhysicalHUDApp app in hud.Apps)
        {
            if (!(app is PhysicalNozzleGauge gauge)) continue;
            gauge.sourceName = aircraft.gameObject.name;
            gauge.inputRange = -GaugeRangeDeg;
            gauge.system = this;
            if (inputs != null) gauge.inputs = inputs;
            gauge.lastDisplayedAngle = int.MinValue;
            gauge.lastChange = Time.timeSinceLevelLoad;
            boundGauge = true;
        }
    }

    private static void Say(string text)
    {
        if (SceneSingleton<GameplayUI>.i != null) SceneSingleton<GameplayUI>.i.GameMessage(text, 4f);
    }

    /// <summary>The key for auto hover: from the cruise into the hover and back.</summary>
    internal void ToggleHoverOrCruise()
    {
        RequestMode = state.Phase == Tr59TiltPhase.AirplaneCruise || RequestMode == Tr59FlightRequestMode.Airplane
            ? Tr59FlightRequestMode.Hover
            : RequestMode == Tr59FlightRequestMode.Hover ? Tr59FlightRequestMode.Auto : Tr59FlightRequestMode.Airplane;
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        if (GameManager.IsLocalAircraft(aircraft)) Say("TR-59 FLIGHT MODE: " + ModeNames[(int)RequestMode]);
    }

    internal void CaptureCommand(Vector3 rawAxes)
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null ||
            !(aircraft.pilots[0].currentState is PilotPlayerState player)) return;

        commandSource = player;
        stick = new Vector3(Shape(rawAxes.z, StickDeadzone), Shape(rawAxes.y, StickDeadzone), Shape(rawAxes.x, StickDeadzone));
        stick.y *= Mathf.Abs(stick.y) * .5f + .5f;
        float throttle = player.simulatedThrottle;
        if (PlayerSettings.throttleUseNegative) throttle = .5f * (throttle + 1f);
        if (player.collective && PlayerSettings.invertCollective) throttle = 1f - throttle;
        pilotThrottle = Mathf.Clamp01(throttle);

        if (aircraft.disabled || !aircraft.Ignition || aircraft.IsAutoHoverEnabled()) return;
        ControlsFilter filter = aircraft.GetControlsFilter();
        if (filter == null || filter.flyByWire == null || !filter.flyByWire.Enabled) return;
        if (state.Phase == Tr59TiltPhase.VtolHover || state.Phase == Tr59TiltPhase.TiltTransition && state.TiltDeg > 35f && aircraft.speed < 58f)
        {
            filter.flyByWire.pitchAdjuster = 0f;
            filter.flyByWire.i = 0f;
            filter.flyByWire.rollTrim = 0f;
        }
        else if (convertingForward && aircraft.flightAssist && aircraft.rb != null && inputs != null &&
                 pilotThrottle >= .45f && stick.z == 0f && transform.up.y > .7f)
        {
            float speed = Mathf.Max(1f, aircraft.speed);
            float pitch = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float trim = Mathf.Clamp(95000f / (speed * speed) - 2.4f, 0f, 10f);
            float rateCommand = aircraft.rb.linearVelocity.y * .035f + (pitch - trim) * .045f;
            inputs.pitch = Mathf.Clamp(rateCommand, -.45f, .45f) * Mathf.InverseLerp(140f, 92f, speed);
        }
    }

    private bool HasPlayerCommand =>
        commandSource != null && aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 &&
        aircraft.pilots[0] != null && aircraft.pilots[0].currentState == commandSource;

    private float ForwardSpeed()
    {
        if (aircraft.rb == null) return aircraft.speed;
        Vector3 velocity = aircraft.rb.linearVelocity - SurfaceVelocity(aircraft.radarAlt);
        Vector3 axis = transform.forward;
        if (state.Phase != Tr59TiltPhase.AirplaneCruise) axis = Vector3.ProjectOnPlane(axis, Vector3.up).normalized;
        return Mathf.Max(0f, Vector3.Dot(axis, velocity));
    }

    private float RotorHealth => .5f * (Health(podL) + Health(podR)) * GeneratorHealth;
    private float GeneratorHealth => Lost(generators) ? 0f : 1f;
    private float HoverStability => Health(podL) > .05f && Health(podR) > .05f ? 1f : .45f;

    private float ThrustNow()
    {
        float full = propulsion.thrustAtAirspeed != null ? propulsion.thrustAtAirspeed.Evaluate(aircraft.speed) : Tr59Domain.HoverMaxThrustN;
        return full * RotorHealth;
    }

    private void FixedUpdate()
    {
        mixAuthority = 0f;
        if (aircraft == null || propulsion == null || aircraft.disabled) return;
        if (!seeded) Seed();
        if (propulsion.mode != DuctedThrustSystem.DuctedThrustMode.Manual) propulsion.mode = DuctedThrustSystem.DuctedThrustMode.Manual;

        float dt = Time.fixedDeltaTime;
        if (!aircraft.LocalSim)
        {
            // Another machine flies it: the tilt comes in with its inputs.
            float shown = inputs != null ? GaugeRangeDeg * (1f - Mathf.Clamp01(inputs.customAxis1)) : state.TiltDeg;
            state.Step(shown >= Tr59TiltRotorState.HoverTiltDeg - 8f ? Tr59TiltPhase.VtolHover : shown <= .5f ? Tr59TiltPhase.AirplaneCruise : Tr59TiltPhase.TiltTransition,
                dt, aircraft.speed, Mathf.Max(shown, Tr59Domain.MinGroundTiltDeg), shown, OnGround, aircraft.Ignition);
            ShareThrust();
            return;
        }

        bool local = GameManager.IsLocalAircraft(aircraft), hovering = aircraft.IsAutoHoverEnabled();
        bool manual = local && HasPlayerCommand && !hovering;
        bool aiFlown = !local && aircraft.Player == null && aircraft.Ignition && !hovering;
        if (!manual)
        {
            stick = Vector3.zero;
            hoverVectorDeg = 0f;
        }
        bool onGround = OnGround;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        float forwardSpeed = ForwardSpeed();
        Tr59TiltPhase target = Tr59ModeScheduler.ResolveTarget(RequestMode, state.Phase, forwardSpeed, aircraft.radarAlt, gearDown, onGround);

        float hoverTilt = Tr59TiltRotorState.HoverTiltDeg;
        if (target == Tr59TiltPhase.VtolHover)
        {
            if (state.Phase == Tr59TiltPhase.VtolHover && manual) hoverTilt = HoverTiltTarget();
            else if (forwardSpeed > 38f) hoverTilt = Tr59TiltRotorState.MaxBrakeTiltDeg;
            else if (aiFlown && inputs != null) hoverTilt = Tr59ModeScheduler.AiHoverTiltDeg(onGround, inputs.throttle);
            if (hovering && aircraft.speed > 4f && aircraft.radarAlt > 2f)
                hoverTilt = Mathf.Max(hoverTilt, Mathf.Lerp(Tr59TiltRotorState.HoverTiltDeg, Tr59TiltRotorState.MaxBrakeTiltDeg, Mathf.InverseLerp(4f, 30f, aircraft.speed)));
        }
        float ready = Mathf.Max(.65f, engine != null ? engine.GetThrustRatio() : 1f);
        float floor = Tr59ModeScheduler.TiltFloorDeg(forwardSpeed, aircraft.GetMass() * Physics.gravity.magnitude, ThrustNow() * ready, onGround);
        bool wasHovering = state.Phase == Tr59TiltPhase.VtolHover;
        state.Step(target, dt, forwardSpeed, hoverTilt, floor, onGround, aircraft.Ignition);
        if (!manual || target == Tr59TiltPhase.VtolHover || forwardSpeed >= 138f) convertingForward = false;
        else if (wasHovering && state.Phase == Tr59TiltPhase.TiltTransition) convertingForward = true;

        // The three nozzles push through the live centre of gravity, so tilting never pitches the aircraft by itself.
        Vector3 centre = CentreOfMass(out bool hasCentre);
        Vector3 local3 = hasCentre ? transform.InverseTransformPoint(centre) : new Vector3(0f, -.70f, 0f);
        Quaternion tilted = aircraft.transform.rotation * Quaternion.AngleAxis(-state.TiltDeg, Vector3.right);
        if (!Lost(podL)) Aim(rotorNozzleL, local3, tilted);
        if (!Lost(podR)) Aim(rotorNozzleR, local3, tilted);
        if (!Lost(tail)) Aim(pusherNozzle, new Vector3(local3.x, local3.y, transform.InverseTransformPoint(pusherNozzle.position).z), aircraft.transform.rotation);
        ShareThrust();
        ShowTilt();

        if (!aircraft.Ignition) return;
        Rigidbody body = aircraft.rb != null ? aircraft.rb : aircraft.CockpitRB();
        if (state.Phase == Tr59TiltPhase.AirplaneCruise || body == null)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }
        if (!hasCentre) centre = body.worldCenterOfMass;
        if (state.Phase == Tr59TiltPhase.VtolHover)
        {
            if (manual) ApplyHoverFlight(body, centre, body.linearVelocity - SurfaceVelocity(aircraft.radarAlt), aircraft.radarAlt);
            else SteadyHover(body, centre);
            return;
        }
        collectiveTrim = 0f;
        attitudeTrim = Vector2.zero;
        if (hovering)
        {
            SteadyHover(body, centre);
            if (aircraft.radarAlt < 42f && body.linearVelocity.y < -4f && inputs != null) inputs.throttle = Mathf.Max(inputs.throttle, .72f);
        }
        else SteadyConversion(body, centre, forwardSpeed, manual, aiFlown);
    }

    private void ShareThrust()
    {
        if (nozzles == null || nozzles.Length < 3) return;
        float turning = Mathf.InverseLerp(.05f, .35f, state.RotorRpmRatio) * GeneratorHealth;
        float rotors = Tr59Thrust.RotorShare(state.TiltDeg), roll = .22f * Mathf.Sin(state.TiltDeg * Mathf.Deg2Rad);
        for (int i = 0; i < 2; i++)
        {
            if (nozzles[i] == null) continue;
            float drive = Health(i == 0 ? podL : podR) * turning;
            nozzles[i].thrustProportion = .5f * rotors * drive;
            nozzles[i].rollThrust = (i == 0 ? roll : -roll) * drive;
            nozzles[i].pitchThrust = 0f;
        }
        if (nozzles[2] == null) return;
        nozzles[2].thrustProportion = (1f - rotors) * Health(tail) * GeneratorHealth * Mathf.InverseLerp(.05f, .30f, state.PusherRpmRatio);
        nozzles[2].rollThrust = nozzles[2].pitchThrust = 0f;
    }

    private void Aim(Transform nozzle, Vector3 at, Quaternion turn)
    {
        if (nozzle == null) return;
        Vector3 now = transform.InverseTransformPoint(nozzle.position);
        if (Mathf.Abs(now.y - at.y) > .005f || Mathf.Abs(now.z - at.z) > .005f)
            nozzle.position = transform.TransformPoint(new Vector3(now.x, at.y, at.z));
        nozzle.rotation = turn;
    }

    // ---- the aircraft as one body, whatever its parts are made of ----

    private Vector3 CentreOfMass(out bool found)
    {
        RefreshBodies();
        Vector3 sum = Vector3.zero;
        float mass = 0f;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            sum += rb.worldCenterOfMass * rb.mass;
            mass += rb.mass;
        }
        found = mass > 1f;
        return found ? sum / mass : transform.position;
    }

    private void Turn(Rigidbody primary, Vector3 centre, Vector3 acceleration)
    {
        bool any = false;
        for (int i = 0; i < uniqueBodyCount; i++)
        {
            Rigidbody rb = uniqueBodies[i];
            if (rb == null) continue;
            rb.AddTorque(acceleration, ForceMode.Acceleration);
            rb.AddForce(Vector3.Cross(acceleration, rb.worldCenterOfMass - centre), ForceMode.Acceleration);
            any = true;
        }
        if (!any) primary.AddTorque(acceleration, ForceMode.Acceleration);
    }

    private void RefreshBodies()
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
        foreach (Rigidbody rb in partBodies)
            if (rb != null && Array.IndexOf(uniqueBodies, rb, 0, uniqueBodyCount) < 0) uniqueBodies[uniqueBodyCount++] = rb;
    }

    // ---- flying ----

    // Nobody on the stick: upright, and against the way it still drifts when the game holds the hover.
    private void SteadyHover(Rigidbody body, Vector3 centre)
    {
        if (engine == null) return;
        float byThrust = Mathf.InverseLerp(.05f, .40f, engine.GetThrustRatio());
        float byTilt = state.Phase == Tr59TiltPhase.TiltTransition
            ? Mathf.Max(.45f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 70f, state.TiltDeg)))
            : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, state.TiltDeg));
        float authority = byThrust * byTilt * HoverStability;
        if (authority <= .01f) return;

        Vector3 up = transform.up, wanted = Vector3.up;
        if (aircraft.IsAutoHoverEnabled() && aircraft.radarAlt > 1.5f)
        {
            Vector3 drift = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            float speed = drift.magnitude;
            if (speed > 4f)
            {
                Vector3 against = -drift / speed;
                wanted = (Vector3.up + against * Mathf.Tan(Mathf.InverseLerp(4f, 40f, speed) * 14f * Mathf.Deg2Rad)).normalized;
                body.AddForce(against * (Mathf.Clamp((speed - 3.5f) * .14f, 0f, 4.5f) * authority), ForceMode.Acceleration);
            }
        }
        float yaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 rock = body.angularVelocity - up * yaw;
        Vector3 level = Vector3.ClampMagnitude(Vector3.Cross(up, wanted) * 20f - rock * 7.5f, 26f);
        Turn(body, centre, (level + up * Mathf.Clamp(-yaw * 5f, -6f, 6f)) * authority);
    }

    private void SteadyConversion(Rigidbody body, Vector3 centre, float forwardSpeed, bool manual, bool aiFlown)
    {
        if (engine == null || forwardSpeed >= 78f) return;
        float authority = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(54f, 78f, forwardSpeed)))
            * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, state.TiltDeg))
            * Mathf.InverseLerp(.05f, .40f, engine.GetThrustRatio()) * HoverStability;
        if (authority <= .01f) return;

        Vector3 up = transform.up, heading = Heading(), right = Vector3.Cross(Vector3.up, heading);
        float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, -8f, 14f);
        float incidence = 6.5f * Mathf.InverseLerp(22f, 54f, forwardSpeed);
        if (manual) pitch = Mathf.Clamp(incidence - stick.z * 11f - body.linearVelocity.y * .4f, -12f, 16f);
        else if (aiFlown && inputs != null && inputs.throttle > .9f)
            // The autopilot leaves the nose flat after a lift-off: too little for the wing, and it sinks back onto the runway.
            pitch = Mathf.Clamp(Mathf.Max(pitch, incidence - body.linearVelocity.y * .4f), -8f, 14f);
        Vector3 wanted = Vector3.Cross((heading + Vector3.up * Mathf.Tan(pitch * Mathf.Deg2Rad)).normalized, right).normalized;
        if (manual) wanted = Quaternion.AngleAxis(-stick.x * 32f, heading) * wanted;
        else if (aiFlown)
        {
            // The bank the autopilot flies stands, up to its limit. Levelling the wings kept it from turning.
            float bank = Vector3.SignedAngle(right, transform.right, heading);
            wanted = Quaternion.AngleAxis(Mathf.Clamp(bank, -AiBankLimit, AiBankLimit), heading) * wanted;
        }
        float yaw = Vector3.Dot(body.angularVelocity, up);
        Vector3 rock = body.angularVelocity - up * yaw;
        Vector3 turn = Vector3.ClampMagnitude(Vector3.Cross(up, wanted) * 16f - rock * 6f, 22f);
        if (manual)
        {
            float rate = Mathf.Lerp(HoverYawRate, .4f, Mathf.InverseLerp(0f, 58f, forwardSpeed));
            turn += up * Mathf.Clamp((stick.y * rate - yaw) * 4f, -6f, 6f);
        }
        Turn(body, centre, turn * authority);
    }

    private Vector3 Heading()
    {
        Vector3 heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (heading.sqrMagnitude < .001f) heading = Vector3.Cross(transform.right, Vector3.up);
        return heading.normalized;
    }

    private float HoverTiltTarget()
    {
        if (aircraft.radarAlt <= .35f) return 90f - Mathf.Clamp01(stick.z) * 18f * Mathf.InverseLerp(6.5f, 3f, aircraft.speed);
        if (stick.z < -.15f && aircraft.speed > 16f) return Mathf.Lerp(90f, Tr59TiltRotorState.MaxBrakeTiltDeg, Mathf.Clamp01(-stick.z));
        return 90f - hoverVectorDeg;
    }

    // A player's hover: the stick asks for a speed over the ground, let go it holds the place, and the throttle asks for a climb.
    private void ApplyHoverFlight(Rigidbody body, Vector3 centre, Vector3 relativeVelocity, float altitude)
    {
        float nominalThrust = ThrustNow();
        if (nominalThrust <= 100f)
        {
            collectiveTrim = 0f;
            attitudeTrim = Vector2.zero;
            return;
        }
        bool airborne = altitude > .35f;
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
        Vector3 up = transform.up, heading = Heading(), right = Vector3.Cross(Vector3.up, heading);
        float g = Physics.gravity.magnitude, mass = Mathf.Max(1f, aircraft.GetMass());

        if (!airborne && pilotThrottle <= .5f + ThrottleDeadband)
        {
            hoverVectorDeg = 0f;
            rotorMix = Vector3.zero;
            mixAuthority = 1f;
            collectiveCommand = pilotThrottle * Mathf.Min(.65f, g * mass / nominalThrust);
            ApplyHoverMix();
            return;
        }

        var command = new Vector3(stick.x, 0f, stick.z);
        float side = Mathf.Abs(command.x), ahead = Mathf.Abs(command.z);
        command.x *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, side / Mathf.Max(ahead, .001f));
        command.z *= Mathf.InverseLerp(AxisLockFrom, AxisLockTo, ahead / Mathf.Max(side, .001f));
        command = Vector3.ClampMagnitude(command, 1f);
        Vector3 wantedVelocity = heading * (command.z * (command.z >= 0f ? HoverForwardSpeed : HoverReverseSpeed)) + right * (command.x * HoverSideSpeed);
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
            wantedVelocity = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - position, Vector3.up) * HoldPosGain, HoldPosMaxSpeed);
        }

        float maxTilt = Mathf.Lerp(10f, HoverMaxTilt, Mathf.InverseLerp(.35f, 5f, altitude)) * Mathf.Lerp(1f, .55f, Mathf.InverseLerp(26f, 55f, aircraft.speed));
        float reserved = nominalThrust * HoverReserve / mass;
        float budget = Mathf.Sqrt(Mathf.Max(0f, reserved * reserved - g * g));
        float maxPush = Mathf.Min(Mathf.Tan(maxTilt * Mathf.Deg2Rad) * g, Mathf.Max(HoverMinHorizAccel, budget));
        Vector3 push = Vector3.ClampMagnitude((wantedVelocity - planarVelocity) * HoverHorizGain, maxPush);
        Vector3 wantedThrust = (Vector3.up * g + push).normalized;

        hoverVectorDeg = airborne ? Mathf.Clamp(Vector3.Dot(heading, push) * 1.4f, 0f, 14f) : 0f;
        Vector3 wantedUp = Quaternion.AngleAxis(-Mathf.Clamp(90f - state.TiltDeg, 0f, 16f), right) * wantedThrust;

        float approach = Vector3.Dot(planarVelocity, heading);
        float fast = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(30f, 65f, approach));
        if (airborne && fast > 0f)
        {
            float flareLimit = Mathf.Clamp(50000f / (approach * approach) - 3f - relativeVelocity.y * .3f, -6f, 10f);
            float flare = Mathf.Atan2(-Vector3.Dot(wantedUp, heading), wantedUp.y) * Mathf.Rad2Deg;
            wantedUp = Quaternion.AngleAxis(Mathf.Max(0f, flare - flareLimit) * fast, right) * wantedUp;
            hoverVectorDeg = Mathf.Lerp(hoverVectorDeg, 90f - Tr59TiltRotorState.MaxBrakeTiltDeg, fast);
            float discDrag = .5f * aircraft.airDensity * approach * approach * 5.6f;
            body.AddForceAtPosition(-heading * (Mathf.Min(discDrag, mass * 6f) * fast * RotorHealth), centre);
        }

        float authority = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(45f, 75f, state.TiltDeg));
        if (authority <= 0f) return;
        float yaw = Vector3.Dot(body.angularVelocity, up);
        rotorMix = new Vector3(0f, stick.y, 0f);
        if (engine != null && (altitude > .12f || pilotThrottle > .08f || Vector3.Angle(up, wantedUp) > 2f))
        {
            Vector3 rock = body.angularVelocity - up * yaw;
            Vector3 error = Vector3.Cross(up, wantedUp);
            if (Vector3.Dot(up, wantedUp) < 0f && error.sqrMagnitude < .05f) error = transform.forward;
            Vector3 level = Vector3.ClampMagnitude(error * HoverAttitudeP - rock * HoverAttitudeD, HoverMaxTiltAccel);
            float yawAccel = Mathf.Clamp((stick.y * HoverYawRate - yaw) * HoverYawGain, -HoverMaxYawAccel, HoverMaxYawAccel);
            float byThrust = Mathf.InverseLerp(.05f, .50f, engine.GetThrustRatio());
            float gain = Mathf.Lerp(.14f, .07f, Mathf.InverseLerp(8f, 32f, aircraft.speed));
            float trimShare = Mathf.InverseLerp(10f, 28f, aircraft.speed) * byThrust;
            var trimError = new Vector2(Vector3.Dot(error, transform.right), -Vector3.Dot(error, transform.forward));
            attitudeTrim = Vector2.ClampMagnitude(Vector2.Lerp(attitudeTrim, trimError * 1.1f, .6f * dt), .30f);
            rotorMix.x = Mathf.Clamp(Vector3.Dot(level, transform.right) * gain + attitudeTrim.x * trimShare, -1f, 1f);
            rotorMix.y = Mathf.Clamp(yawAccel * .16f, -1f, 1f);
            rotorMix.z = Mathf.Clamp(-Vector3.Dot(level, transform.forward) * gain + attitudeTrim.y * trimShare, -1f, 1f);
            Turn(body, centre, (level + up * yawAccel) * ((altitude > .12f ? .85f : .65f) * authority * byThrust * HoverStability));

            float strength = push.magnitude;
            if (strength > .01f && altitude > .12f)
            {
                Vector3 along = push / strength;
                float byLean = Vector3.Dot(Vector3.ProjectOnPlane(up, Vector3.up) * (g / Mathf.Max(.5f, up.y)), along);
                body.AddForce(along * (Mathf.Clamp(strength - byLean, 0f, strength) * HoverDirectShare * authority * byThrust * HoverStability), ForceMode.Acceleration);
            }
        }
        else attitudeTrim = Vector2.zero;

        float descent = Mathf.Lerp(.85f, HoverDescentSpeed, Mathf.InverseLerp(.4f, 18f, altitude));
        float climbStick = Shape((pilotThrottle - .5f) * 2f, ThrottleDeadband * 2f);
        float wantedClimb = climbStick * (climbStick >= 0f ? HoverClimbSpeed : descent);
        if (climbStick != 0f) holdingAltitude = false;
        else if (airborne && !holdingAltitude && Mathf.Abs(relativeVelocity.y) < HoldLatchClimb)
        {
            holdingAltitude = true;
            holdAltitude = position.y;
        }
        if (holdingAltitude)
        {
            holdAltitude += surfaceVelocity.y * dt;
            wantedClimb = Mathf.Clamp((holdAltitude - position.y) * HoldAltGain, -HoldAltMaxSpeed, HoldAltMaxSpeed);
        }
        float climbError = wantedClimb - relativeVelocity.y;
        float lean = (90f - state.TiltDeg) * Mathf.Deg2Rad;
        float upward = Mathf.Max(.45f, up.y * Mathf.Cos(lean) + transform.forward.y * Mathf.Sin(lean)) * Tr59Thrust.RotorShare(state.TiltDeg);
        float perAccel = mass / (nominalThrust * upward);
        float excess = airborne && engine != null ? engine.GetThrustRatio() / perAccel - g : 0f;
        float demand = (g + Mathf.Clamp(climbError * HoverVertGain - excess, -9f, 10f)) * perAccel;
        if (airborne && demand + collectiveTrim > 0f && demand + collectiveTrim < 1f)
            collectiveTrim = Mathf.Clamp(collectiveTrim + climbError * .055f * dt, -.2f, .2f);
        mixAuthority = authority;
        collectiveCommand = Mathf.Lerp(pilotThrottle, Mathf.Clamp01(demand + collectiveTrim), authority);
        ApplyHoverMix();
    }

    internal void ApplyHoverMix()
    {
        if (mixAuthority <= 0f || aircraft == null || aircraft.disabled || aircraft.IsAutoHoverEnabled() || !HasPlayerCommand || inputs == null) return;
        inputs.pitch = Mathf.Lerp(inputs.pitch, rotorMix.x, mixAuthority);
        if (aircraft.radarAlt > .35f) inputs.yaw = Mathf.Lerp(inputs.yaw, rotorMix.y, mixAuthority);
        inputs.roll = Mathf.Lerp(inputs.roll, rotorMix.z, mixAuthority);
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
}
