using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>How the QV-7 flies: a hover law of its own while it stands on its thrust and while it tips over, the game's fly-by-wire once the
/// wings carry it. Works with directions, never with pitch and roll angles, because it points straight up. Upright forward is the belly side.</summary>
[DefaultExecutionOrder(-100)]
internal sealed class Qv7Flight : MonoBehaviour
{
    private const float ForwardMs = 24f, BackMs = 12f, SideMs = 14f, ClimbMs = 16f, SinkMs = 10f, HeadingRate = 55f;
    private const float StickDead = .055f, ThrottleDead = .14f;
    private const float VelocityGain = .9f, MostSideAccel = 4.5f, HoldGain = .5f, HoldMs = 3f, HoldLatchMs = .7f;
    private const float ClimbGain = 1.4f, TrimGain = .22f, MostTrim = .25f;
    private const float AngleGain = 5.5f, RateGain = 4.2f, MostTurnAccel = 3f;
    private const float ThrustSlew = 1.8f; // of full thrust per second: motors, not a turbine

    private static bool hinted;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart[] pods; // in the order of Qv7Domain.Corners
    [SerializeField] private AeroPart tail;
    [SerializeField] private Transform[] thrustAt;
    [SerializeField] private Turbofan turbine;
    [SerializeField] private JetNozzle exhaust;
    [SerializeField] private Transform cruiseEye, hoverEye;

    private readonly float[] thrust = new float[4];
    private readonly bool[] alive = new bool[4];
    private ControlInputs inputs;
    private Vector3 stick, heading = Vector3.forward, holdPoint, demand;
    private float pilotThrottle, share, trim, since, groundRadarAlt = Qv7Domain.SoleM;
    private bool wantsCruise, started, holding, holdingHeight, legsWanted = true, upright;

    internal Qv7Phase Phase { get; private set; } = Qv7Phase.Stand;
    internal bool Landed { get; private set; }
    internal bool WantsCruise => wantsCruise;
    /// <summary>How high the nose points, in degrees.</summary>
    internal float NoseDeg => Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
    internal float BankDeg => Vector3.Angle(Vector3.ProjectOnPlane(transform.up, transform.forward), Vector3.ProjectOnPlane(Vector3.up, transform.forward));

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Turbofan engine, JetNozzle pipe)
    {
        aircraft = owner;
        turbine = engine;
        exhaust = pipe;
        tail = parts["Fuselage_Tail"];
        pods = System.Array.ConvertAll(Qv7Domain.Corners, c => parts["Pod" + c]);
        thrustAt = System.Array.ConvertAll(Qv7Domain.Corners, c => nodes["thrust_direction" + c]);
        cruiseEye = nodes["CamPoint"];
        hoverEye = nodes["HoverCamPoint"];
    }

    private void Awake()
    {
        inputs = aircraft.GetInputs();
        aircraft.onSpawnedInPosition += GroundStart;
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSpawnedInPosition -= GroundStart;
    }

    // As the Skylark: the game reads radarAlt right after this event and starts anything high above the ground in the air, legs in.
    private void GroundStart()
    {
        if (aircraft.NetworkspawningHangar == null) return;
        // A hangar that knows nothing of restRotation would lay it on its side: it is stood on its feet before the first step of the physics.
        if (NoseDeg < 45f) transform.rotation = Quaternion.LookRotation(Flat(transform.forward, heading), Vector3.up) * Quaternion.Euler(aircraft.definition.restRotation);
        if (aircraft.radarAlt > aircraft.definition.spawnOffset.y + 1f) aircraft.radarAlt = 0f;
    }

    /// <summary>The mode button: up on the propellers, or over and away.</summary>
    internal void Toggle()
    {
        wantsCruise = !wantsCruise;
        if (wantsCruise)
            Say(Phase == Qv7Phase.Stand || Height < Qv7Domain.SafeTipHeightM
                ? "TIP-OVER ARMED: CLIMB ABOVE " + Mathf.RoundToInt(Qv7Domain.SafeTipHeightM) + " M" : "MODE: FLIGHT");
        else
            Say(Phase != Qv7Phase.Cruise ? "MODE: HOVER"
                : Height < Qv7Domain.StandUpHeightM ? "HOVER ARMED: CLIMB ABOVE " + Mathf.RoundToInt(Qv7Domain.StandUpHeightM) + " M"
                : "HOVER ARMED: BRAKING TO " + Mathf.RoundToInt(Qv7Domain.PitchUpMs * 3.6f) + " KM/H");
    }

    private static void Say(string text) => SceneSingleton<AircraftActionsReport>.i.ReportText(text, 3f);

    /// <summary>The pilot's stick before the game's fly-by-wire turns it into rates.</summary>
    internal void CaptureCommand(Vector3 rawAxes)
    {
        stick = new Vector3(Shape(rawAxes.z, StickDead), Shape(rawAxes.y, StickDead), Shape(rawAxes.x, StickDead));
        float throttle = inputs.throttle;
        if (aircraft.pilots.Length > 0 && aircraft.pilots[0].currentState is PilotPlayerState player)
        {
            throttle = player.simulatedThrottle;
            if (PlayerSettings.throttleUseNegative) throttle = .5f * (throttle + 1f);
        }
        pilotThrottle = Mathf.Clamp01(throttle);
    }

    /// <summary>After the fly-by-wire: in the hover the elevons and the turbine follow the hover law instead.</summary>
    internal void WriteInputs()
    {
        if (!aircraft.LocalSim || !Qv7Domain.Hovers(Phase) || aircraft.disabled) return;
        inputs.pitch = Mathf.Clamp(demand.x / MostTurnAccel, -1f, 1f);
        inputs.yaw = Mathf.Clamp(demand.y / MostTurnAccel, -1f, 1f);
        inputs.roll = Mathf.Clamp(-demand.z / MostTurnAccel, -1f, 1f);
        inputs.throttle = Landed && pilotThrottle < .05f ? 0f : Mathf.Clamp01(.35f + .65f * share);
    }

    private float Height => aircraft.radarAlt - groundRadarAlt;

    private void FixedUpdate()
    {
        if (aircraft.disabled || !aircraft.networked) return; // a wreck, or on show in the hangar
        Landed = aircraft.IsLanded();
        // The game may count from the ground or from the origin, which stands 5.45 m above it: the lowest reading tells.
        if (Landed) groundRadarAlt = Mathf.Clamp(aircraft.radarAlt, 0f, Qv7Domain.SoleM);
        if (!aircraft.LocalSim) return;
        Rigidbody body = aircraft.CockpitRB();
        if (body == null) return;

        float dt = Time.fixedDeltaTime, speed = aircraft.speed, nose = NoseDeg;
        if (!started)
        {
            started = true;
            heading = Flat(nose > 45f ? -transform.up : transform.forward, heading);
            wantsCruise = speed > Qv7Domain.PitchUpMs;
            if (wantsCruise) Phase = Qv7Phase.Cruise;
            legsWanted = aircraft.gearDeployed;
        }
        Qv7Phase was = Phase;
        Phase = Qv7Domain.Next(Phase, wantsCruise, Landed, Height, body.linearVelocity.y, speed, nose);
        if (Phase != was) Changed(was);
        Legs(speed);

        bool running = turbine != null && !turbine.part.IsDetached() && aircraft.Ignition;
        float power = running ? Mathf.InverseLerp(.25f, .85f, turbine.GetRPMRatio()) * Mathf.Clamp01(aircraft.airDensity / 1.225f + .1f) : 0f;
        for (int i = 0; i < 4; i++) alive[i] = pods[i] != null && !pods[i].IsDetached() && pods[i].hitPoints > 0f;
        inputs.customAxis1 = Mathf.Clamp01(nose / 90f);
        if (Landed) inputs.brake = 1f; // feet do not roll

        float most = Qv7Domain.PropThrust(speed) * power;
        if (Qv7Domain.Hovers(Phase)) Hover(body, most, nose, dt);
        else
        {
            demand = Vector3.zero;
            share = Mathf.MoveTowards(share, wantsCruise ? inputs.throttle : 0f, ThrustSlew * dt);
            Push(most * share, 0f, 0f, power, body);
        }
        if (share <= 0f && Qv7Domain.Brakes(Phase, wantsCruise, speed))
            for (int i = 0; i < 4; i++)
                if (alive[i]) pods[i].rb.AddForceAtPosition(transform.forward * (Qv7Domain.PropBrake(speed) * -.25f), thrustAt[i].position);
        exhaust.Thrust(Qv7Domain.ExhaustN * power * inputs.throttle, turbine != null ? turbine.GetRPMRatio() : 0f, turbine != null ? turbine.spoolRatio : 0f,
            inputs.throttle, false);
    }

    private void Changed(Qv7Phase was)
    {
        holding = holdingHeight = false;
        trim = 0f;
        since = Time.fixedTime;
        if (Phase == Qv7Phase.PitchUp) heading = Flat(transform.forward, heading);
        if (!GameManager.IsLocalAircraft(aircraft)) return;
        if (Phase == Qv7Phase.TipOver) Say("TIPPING OVER");
        else if (Phase == Qv7Phase.Cruise) Say("MODE: FLIGHT");
        else if (Phase == Qv7Phase.PitchUp) Say("STANDING UP");
        else if (Phase == Qv7Phase.Descend) Say("MODE: HOVER");
        else if (Phase == Qv7Phase.Rise && !hinted)
        {
            hinted = true;
            Say("THROTTLE CLIMBS AND SINKS, AUTO HOVER KEY TIPS IT OVER");
        }
    }

    // The gear key stays the pilot's; the aircraft only acts when its phase wants something new, and never folds a leg it stands on.
    private void Legs(float speed)
    {
        if (Landed && !aircraft.gearDeployed)
        {
            aircraft.SetGear(true);
            return;
        }
        bool wanted = Qv7Domain.LegsOut(Phase, Landed, speed, aircraft.gearDeployed);
        if (wanted == legsWanted) return;
        legsWanted = wanted;
        if (aircraft.gearDeployed != wanted) aircraft.SetGear(wanted);
    }

    private void Hover(Rigidbody body, float most, float nose, float dt)
    {
        float g = Physics.gravity.magnitude, mass = Mathf.Max(1f, aircraft.GetMass());
        Vector3 velocity = body.linearVelocity;
        bool airborne = !Landed && Height > Qv7Domain.LandedHeightM * .5f;
        bool free = Phase == Qv7Phase.Rise || Phase == Qv7Phase.Descend || Phase == Qv7Phase.Stand;
        if (airborne) heading = Quaternion.AngleAxis(stick.y * HeadingRate * dt, Vector3.up) * heading;
        else heading = Flat(-transform.up, heading);
        Vector3 right = Vector3.Cross(Vector3.up, heading);

        // where the nose should point, and with it the thrust
        Vector3 point;
        if (free)
        {
            Vector3 level = Vector3.ProjectOnPlane(velocity, Vector3.up);
            Vector3 wish = heading * (stick.z * (stick.z >= 0f ? ForwardMs : BackMs)) + right * (stick.x * SideMs);
            if (wish.sqrMagnitude > .01f || !airborne) holding = false;
            else if (!holding && level.magnitude < HoldLatchMs) { holding = true; holdPoint = body.position; }
            if (holding) wish = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(holdPoint - body.position, Vector3.up) * HoldGain, HoldMs);
            Vector3 push = airborne ? Vector3.ClampMagnitude((wish - level) * VelocityGain, MostSideAccel) : Vector3.zero;
            point = (Vector3.up * g + push).normalized;
        }
        else
        {
            float raise = Qv7Domain.NoseFor(Phase, aircraft.speed, Time.fixedTime - since) * Mathf.Deg2Rad;
            point = heading * Mathf.Cos(raise) + Vector3.up * Mathf.Sin(raise);
        }
        Vector3 back = Vector3.ProjectOnPlane(Vector3.up - heading, point); // up when level, away from the heading when upright

        // how hard to push
        float climb;
        if (Phase == Qv7Phase.TipOver) climb = 4f;
        else if (Phase == Qv7Phase.PitchUp) climb = 0f;
        else
        {
            float lever = Shape((pilotThrottle - .5f) * 2f, ThrottleDead);
            climb = lever >= 0f ? lever * ClimbMs : lever * Mathf.Lerp(.8f, SinkMs, Mathf.InverseLerp(1f, 30f, Height));
            if (lever != 0f || !airborne) holdingHeight = false;
            else if (!holdingHeight && Mathf.Abs(velocity.y) < HoldLatchMs) { holdingHeight = true; holdPoint.y = body.position.y; }
            if (holdingHeight) climb = Mathf.Clamp(holdPoint.y - body.position.y, -2f, 2f);
        }
        float error = climb - velocity.y;
        float lift = Phase == Qv7Phase.Rise || Phase == Qv7Phase.Descend || Phase == Qv7Phase.Stand ? 1f
            : Mathf.Clamp01(1f - Mathf.Pow(aircraft.speed / Qv7Domain.CruiseMs, 2f)); // the wings take over
        float along = Mathf.Max(.35f, transform.forward.y);
        float wanted = mass * (g * lift + Mathf.Clamp(error * ClimbGain, -5f, 6f)) / along;
        if (airborne) trim = Mathf.Clamp(trim + error * TrimGain * dt * .1f, -MostTrim, MostTrim);
        else trim = 0f;
        float goal = most > 1f ? Mathf.Clamp01(wanted / most + trim) : 0f;
        if (Phase == Qv7Phase.TipOver) goal = 1f; // over the hump on all it has
        else if (Qv7Domain.Brakes(Phase, wantsCruise, aircraft.speed)) goal = 0f;
        if (!airborne && pilotThrottle < .5f + ThrottleDead * .5f) goal = Mathf.Min(goal, pilotThrottle * .5f); // rests on its feet until told to climb
        share = Mathf.MoveTowards(share, goal, ThrustSlew * dt);

        // turn there: angle and rate, in the aircraft's own axes
        Quaternion turn = Quaternion.LookRotation(point, back) * Quaternion.Inverse(transform.rotation);
        turn.ToAngleAxis(out float degrees, out Vector3 axis);
        if (degrees > 180f) degrees -= 360f;
        Vector3 angle = float.IsInfinity(axis.x) ? Vector3.zero : axis * (degrees * Mathf.Deg2Rad);
        Vector3 accel = transform.InverseTransformDirection(angle * AngleGain - body.angularVelocity * RateGain);
        float hold = airborne ? 1f : Mathf.InverseLerp(.35f, .8f, most * share / (mass * g)); // on its feet the ground holds it, not the thrust
        demand = Vector3.ClampMagnitude(accel, MostTurnAccel) * hold;
        Push(most * share, demand.x * Qv7Domain.InertiaTilt, demand.y * Qv7Domain.InertiaTilt, most > 1f ? 1f : 0f, body);
        float twist = Mathf.Clamp(demand.z * Qv7Domain.InertiaHeading, -Qv7Domain.HeadingNm, Qv7Domain.HeadingNm) * Mathf.Clamp01(share * 1.5f);
        body.AddTorque(transform.forward * twist); // the propellers' own torque: one pair faster, the other slower
    }

    // Thrust at the four propellers; what they cannot turn is left to the petals of the exhaust.
    private void Push(float total, float momentRight, float momentUp, float power, Rigidbody body)
    {
        (float restRight, float restUp) = Qv7Domain.Mix(total, momentRight, momentUp, alive, thrust);
        for (int i = 0; i < 4; i++)
            if (thrust[i] > 0f) pods[i].rb.AddForceAtPosition(transform.forward * thrust[i], thrustAt[i].position);
        if (power <= 0f || tail.IsDetached()) return;
        const float arm = Qv7Domain.VaneArmM;
        Vector3 petals = Vector3.ClampMagnitude(new Vector3(-restUp / arm, restRight / arm, 0f), Qv7Domain.VaneN * power);
        if (petals.sqrMagnitude > 1f) tail.rb.AddForceAtPosition(transform.TransformDirection(petals), exhaust.thrustTransform.position);
    }

    private static Vector3 Flat(Vector3 direction, Vector3 otherwise)
    {
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        return flat.sqrMagnitude > .01f ? flat.normalized : otherwise;
    }

    private static float Shape(float input, float dead)
    {
        float amount = Mathf.InverseLerp(dead, 1f, Mathf.Abs(input));
        return Mathf.Sign(input) * amount * Mathf.Lerp(.7f, 1f, amount);
    }

    // The game lets the eye turn with the airframe, here straight into the sky. Upright the eye on the belly side takes over and looks level along
    // the heading; the picture stays level on the way over. As Ch56RotorSystem, because the game writes the pivot anew each frame.
    private void LateUpdate()
    {
        if (CameraStateManager.cameraMode != CameraMode.cockpit || !GameManager.IsLocalAircraft(aircraft)) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft) return;
        float nose = NoseDeg;
        upright = Qv7Domain.HoverEye(nose, upright);
        Transform eye = upright ? hoverEye : cruiseEye;
        if (upright)
        {
            Vector3 ahead = Flat(-transform.up, heading); // the belly's side
            eye.rotation = Quaternion.LookRotation(Quaternion.AngleAxis(8f, Vector3.Cross(Vector3.up, ahead)) * ahead, Vector3.up);
        }
        else eye.localRotation = Quaternion.identity;
        if (aircraft.cockpitViewPoint != eye) aircraft.cockpitViewPoint = eye;
        if (cam.cameraPivot != null && cam.cameraPivot.transform.parent != eye) cam.cameraPivot.transform.SetParent(eye, false);
    }
}
