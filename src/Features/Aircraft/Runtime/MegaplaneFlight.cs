using BoscaliSummer.Core.Math;
using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The Groza's flight model: turns stick and throttle into bank, climb and speed, holds altitude, feels lost engines and
/// wings, runs the lift fans and flies the final fall.
/// </summary>
internal sealed class MegaplaneFlight : MonoBehaviour
{
    internal const float MinSpeed = 70f, MaxSpeed = 180f;

    private const float MaxBank = 32f, MaxClimb = 22f;
    private const float RollRate = 8f, RollAccel = 8f, ClimbRamp = 3f;
    private const float SpeedGain = .28f, Accel = 2.4f, Decel = 1.2f, RollDecel = 3f;
    private const float VertGain = .9f, VertAccel = 3f, SideGain = 1f, LateralAccel = 7f;
    private const float AttitudeKp = 1.1f, AttitudeKd = 2.1f;
    private const float RudderRate = 2.5f, EnergyTrade = .5f;
    private const float CrashFade = 8f, SinkDrag = 9.81f / 3600f;
    internal const float LiftMinSpeed = 45f, LiftClimb = 20f;
    private const float LiftSpool = 1f / 4f, DoorOpen = -70f, VaneOpen = 60f, FanRate = 1300f;

    private Aircraft aircraft;
    private Rigidbody rb;
    private AeroPart[] podOwners;
    private bool[] portPod;
    private MegaplaneNoseFan[] noseFans;
    private readonly List<(Transform Leaf, Quaternion Shut, Vector3 Axis, float Turn)> liftLeaves = new();
    private readonly List<(Transform Fan, Quaternion Home, float Sign)> liftFans = new();
    private readonly List<(Renderer Skin, bool Shut)> liftSkins = new();
    private float doorsAt = -1f, fanTurn;
    private MegaplaneDamage damage;
    private MegaplaneReactor reactor;
    private bool holding;
    private float heading, altitude, bank, rollRate, climbCmd, crash;

    internal float Heading => heading;
    internal float HoldAltitude => altitude;
    internal float Thrust { get; private set; } = 1f;
    internal static float PodHealth(AeroPart owner) => owner == null || owner.IsDetached() ? 0f : Mathf.Clamp01(owner.hitPoints * .01f);
    internal float Lift { get; private set; }
    internal int LiftBanks { get; private set; }
    internal float NoseAssist { get; private set; }                // the lift the bow thrusters give in a low, slow climb out
    internal float NoseThrust { get; private set; }                // how hard they burn, whatever for
    internal float ForwardSpeed { get; private set; }
    private const float AssistPitch = 3f, AssistClimb = 3f;
    private const float StickOut = .3f, StickIn = .08f, StayOut = 1.2f;
    private float noseSide = 1f, noseUntil = -1f;
    internal MegaplaneNoseFan[] NoseFans => noseFans;

    // The Groza's controls request speed, bank and climb directly. The conventional
    // wingman controller assumes a throttle-to-thrust and pitch-to-load-factor model.
    internal static bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity)
    {
        if (!tanker.TryGetComponent(out MegaplaneFlight flight) || flight.rb == null) return false;
        Vector3 flat = Vector3.ProjectOnPlane(velocity, Vector3.up);
        float speed = flat.magnitude;
        if (speed < 1f) return false;
        Vector3 track = flat / speed;
        Vector3 error = position - tanker.transform.position;
        float along = Vector3.Dot(error, track);
        float side = Vector3.Dot(error, Vector3.Cross(Vector3.up, track));

        // Leave enough distance to bleed the closing speed before the service slot.
        float limit = Mathf.Sqrt(2f * Decel * Mathf.Abs(along));
        float closing = Mathf.Clamp(along / 8f, -limit, limit);
        float climb = Mathf.Clamp(velocity.y + error.y / 5f, -MaxClimb, MaxClimb);
        float desired = Mathf.Min(speed + closing, SkywellZone.MaxTankerSpeed + SkywellZone.ExteriorSpeedMargin);
        float heading = Mathf.Atan2(track.x, track.z) * Mathf.Rad2Deg +
            Mathf.Atan2(Mathf.Clamp(side / 8f, -30f, 30f), speed) * Mathf.Rad2Deg;
        float turn = Mathf.DeltaAngle(flight.heading, heading) * 0.45f;
        float turnFromBank = Scalar.Pull * Mathf.Tan(flight.bank * Mathf.Deg2Rad) * Mathf.Rad2Deg / Mathf.Max(speed, 30f);
        ControlInputs input = tanker.GetInputs();
        input.throttle = Mathf.InverseLerp(MinSpeed, MaxSpeed, desired + EnergyTrade * climb);
        input.pitch = -climb / MaxClimb;
        input.roll = Mathf.Clamp(turn / 4f, -0.75f, 0.75f);
        input.yaw = Mathf.Clamp((turn - turnFromBank) / RudderRate, -1f, 1f);
        input.brake = 0f;
        tanker.FilterInputs();
        return true;
    }

    private void OnEnable() => MegaplaneTemplate.LiveCount++;

    private void OnDisable() => MegaplaneTemplate.LiveCount = Mathf.Max(0, MegaplaneTemplate.LiveCount - 1);

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        rb = GetComponent<Rigidbody>();
        reactor = GetComponent<MegaplaneReactor>();
        noseFans = GetComponentsInChildren<MegaplaneNoseFan>(true);
        var podOwnerList = new List<AeroPart>(8);
        var portList = new List<bool>(8);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("Pod_") && !t.name.EndsWith("_Nozzle"))
            {
                podOwnerList.Add(t.GetComponentInParent<AeroPart>(true));
                portList.Add(t.name.StartsWith("Pod_L"));
            }
            else if (t.name.StartsWith("Lift")) FitLift(t);
        }
        podOwners = podOwnerList.ToArray();
        portPod = portList.ToArray();
    }

    // Doors hinge at their aft edge and lift the fore one, louvres turn about their middle. The fans stand two by two: neighbours turn
    // against each other. In flight one closed sheet, LiftShut_, stands in for the whole bank.
    private void FitLift(Transform t)
    {
        if (t.name.StartsWith("LiftDoor_")) liftLeaves.Add((t, t.localRotation, MegaplaneSurfaces.Hinge(t, Vector3.right), DoorOpen));
        else if (t.name.StartsWith("LiftVane_")) liftLeaves.Add((t, t.localRotation, MegaplaneSurfaces.Hinge(t, Vector3.right), VaneOpen));
        else if (t.name.StartsWith("LiftFan_")) liftFans.Add((t, t.localRotation, t.name.EndsWith("_0") || t.name.EndsWith("_3") ? 1f : -1f));
        else if (t.name.StartsWith("LiftGlow_")) LiftBanks++;
        if (t.TryGetComponent(out Renderer skin)) liftSkins.Add((skin, t.name.StartsWith("LiftShut_")));
    }

    private void Update()
    {
        if (aircraft == null) return;
        bool on = aircraft.NetworkgearDeployed && !aircraft.disabled && LiftBanks > 0;
        Lift = Mathf.MoveTowards(Lift, on ? 1f : 0f, LiftSpool * Time.deltaTime);
        float open = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Lift * 3f));
        if (open != doorsAt)
        {
            if (doorsAt <= 0f || open <= 0f)
                foreach ((Renderer skin, bool shut) in liftSkins) if (skin != null) skin.forceRenderingOff = shut == open > 0f;
            doorsAt = open;
            foreach ((Transform leaf, Quaternion shut, Vector3 axis, float turn) in liftLeaves)
                if (leaf != null) leaf.localRotation = shut * Quaternion.AngleAxis(turn * open, axis);
        }
        if (Lift > 0f)
        {
            fanTurn = Mathf.Repeat(fanTurn + FanRate * Lift * Time.deltaTime, 360f);
            foreach ((Transform fan, Quaternion home, float sign) in liftFans)
                if (fan != null && fan.IsChildOf(transform)) fan.localRotation = home * Quaternion.AngleAxis(sign * fanTurn, Vector3.up);
        }

        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        ForwardSpeed = Vector3.Dot(rb.linearVelocity, forward);
        ControlInputs input = aircraft.GetInputs();
        float speedWindow = Mathf.InverseLerp(30f, 45f, ForwardSpeed) * Mathf.InverseLerp(107f, 78f, ForwardSpeed);
        float demand = !aircraft.disabled && aircraft.NetworkgearDeployed
            ? speedWindow * Mathf.InverseLerp(.16f, .57f, input.throttle) * Mathf.InverseLerp(.08f, .55f, -input.pitch)
            : 0f;
        // The bow thrusters come out whenever the pilot pulls up or pushes down, and stay a moment longer, so that a restless stick does not
        // slam their doors. Only the low, slow climb out gains height by them.
        float stick = aircraft.disabled ? 0f : -input.pitch;
        if (Mathf.Abs(stick) > StickOut || demand > .02f)
        {
            noseSide = Mathf.Sign(stick);
            noseUntil = Time.time + StayOut;
        }
        bool ready = !aircraft.disabled && Time.time < noseUntil;
        float push = ready ? noseSide * Mathf.Max(demand, Mathf.InverseLerp(StickIn, .8f, stick * noseSide)) : 0f;
        NoseAssist = NoseThrust = 0f;
        foreach (MegaplaneNoseFan fan in noseFans)
        {
            if (fan == null) continue;
            fan.Step(push, ready, Time.deltaTime);
            NoseThrust += .5f * fan.Power;
            NoseAssist += .5f * Mathf.Min(fan.Power, demand);
        }
    }

    private void FixedUpdate()
    {
        if (aircraft == null || rb == null || !aircraft.LocalSim || rb.isKinematic) { holding = false; return; }
        if (damage == null) damage = GetComponent<MegaplaneDamage>();

        float airframeMass = damage != null ? damage.AirframeMass : aircraft.definition.mass;
        if (rb.mass != airframeMass) rb.mass = airframeMass;
        float dt = Time.fixedDeltaTime;
        float wingL = damage != null ? damage.LiftL : 1f, wingR = damage != null ? damage.LiftR : 1f;
        float pitchAuth = damage != null ? damage.PitchAuthority : 1f, yawAuth = damage != null ? damage.YawAuthority : 1f;
        Vector3 v = rb.linearVelocity;
        float flatSpeed = Mathf.Max(new Vector2(v.x, v.z).magnitude, 30f);
        // Native aircraft keep flying until they hit the ground; an untrimmable hull falls the same way a dead one does.
        if (aircraft.disabled || damage != null && damage.Crippled) { Crash(dt, wingL, wingR, flatSpeed); return; }
        crash = 0f;
        if (!holding)
        {
            heading = transform.eulerAngles.y;
            altitude = aircraft.GlobalPosition().y;
            bank = Mathf.DeltaAngle(0f, -transform.eulerAngles.z);
            holding = true;
        }
        float left = 0f, right = 0f;
        int podsL = 0, podsR = 0;
        for (int i = 0; i < podOwners.Length; i++)
        {
            if (portPod[i]) { podsL++; left += PodHealth(podOwners[i]); }
            else { podsR++; right += PodHealth(podOwners[i]); }
        }
        Thrust = podOwners.Length == 0 ? 1f : (left + right) / podOwners.Length;
        if (reactor != null) Thrust *= reactor.AvailablePower;
        float asymThrust = (podsL > 0 ? left / podsL : 1f) - (podsR > 0 ? right / podsR : 1f);

        ControlInputs input = aircraft.GetInputs();
        float wing = (wingL + wingR) * .5f;
        float climbAuthority = Mathf.Clamp01(Thrust * 2f - .5f) * wing * wing * (.3f + .7f * pitchAuth);
        float lift = Lift * Thrust;
        float maxClimb = Mathf.Lerp(MaxClimb, LiftClimb, lift);
        float minSpeed = Mathf.Lerp(MinSpeed, LiftMinSpeed, lift) / Mathf.Sqrt(Mathf.Max(wing, .3f));
        if (Thrust < .5f) altitude -= (.5f - Thrust) * 24f * dt;
        if (wing < .98f) altitude -= (.98f - wing) * 45f * dt;

        float noseLift = NoseAssist * climbAuthority;
        float climbTarget = Mathf.Abs(input.pitch) > .05f ? -input.pitch * maxClimb * climbAuthority : 0f;
        if (input.pitch < -.05f) climbTarget += noseLift * AssistClimb;
        climbCmd = Mathf.MoveTowards(climbCmd, climbTarget, ClimbRamp * dt);
        altitude += climbCmd * dt;

        float list = damage != null ? damage.List : 0f;

        float wallow = (1f - yawAuth) * 10f * Sway(31f) + (1f - yawAuth) * 3f * Mathf.Sin(Time.time * 2f * Mathf.PI * .15f);
        float rollAuth = .4f + .6f * Mathf.Min(wingL, wingR);
        float targetBank = Mathf.Clamp(input.roll, -1f, 1f) * MaxBank * rollAuth + list + wallow;
        float rate = RollRate * rollAuth;
        rollRate = Mathf.MoveTowards(rollRate, Mathf.Clamp((targetBank - bank) * 1.2f, -rate, rate), RollAccel * dt);
        bank += rollRate * dt;
        float turn = Scalar.Pull * Mathf.Tan(bank * Mathf.Deg2Rad) / flatSpeed * Mathf.Rad2Deg;
        turn += (input.yaw * RudderRate * yawAuth + asymThrust * 2.5f + (1f - yawAuth) * 2f * Sway(53f)) * Mathf.Clamp01(flatSpeed / 60f);
        if (damage != null) turn += damage.ForebodyYaw * Mathf.Clamp01(flatSpeed * flatSpeed / 14400f);

        float maxTurn = LateralAccel / flatSpeed * Mathf.Rad2Deg;
        turn = Mathf.Clamp(turn, -maxTurn, maxTurn);
        heading = Mathf.Repeat(heading + turn * dt, 360f);

        float topSpeed = MaxSpeed * (.3f + .7f * Thrust) * (.88f + .12f * yawAuth);
        if (damage != null) topSpeed *= 1f - damage.ForebodyDrag;
        float climb = Mathf.Clamp(climbCmd + (altitude - aircraft.GlobalPosition().y) * .1f, -maxClimb, maxClimb * Mathf.Max(climbAuthority, .05f) + noseLift * AssistClimb);
        // Trade height for speed in the target itself: an added acceleration would just be cancelled by the speed loop.
        float speed = Mathf.Lerp(minSpeed, Mathf.Max(topSpeed, minSpeed), Mathf.Clamp01(input.throttle));
        speed = Mathf.Clamp(speed - EnergyTrade * climb, minSpeed, Mathf.Max(MaxSpeed, minSpeed));
        // Down on its wheels with the throttle closed it brakes to a stop: this model never reads the wheel brakes,
        // and its speed floor kept it rolling off the end of the runway.
        bool rolling = aircraft.NetworkgearDeployed && aircraft.radarAlt < 1f && input.throttle < .05f;
        if (rolling) { speed = 0f; climb = 0f; altitude = aircraft.GlobalPosition().y; }
        Vector3 flat = Quaternion.Euler(0, heading, 0) * Vector3.forward;
        Vector3 error = flat * speed + Vector3.up * climb - v;

        float along = Mathf.Clamp(Vector3.Dot(error, flat) * SpeedGain, rolling ? -RollDecel : -Decel, Accel * Mathf.Max(Thrust, .2f));
        float up = Mathf.Clamp(error.y * VertGain, -VertAccel, VertAccel);
        Vector3 side = error - flat * Vector3.Dot(error, flat) - Vector3.up * error.y;
        Vector3 accel = flat * along + Vector3.up * up + Vector3.ClampMagnitude(side * SideGain, LateralAccel);
        rb.AddForce(accel - Physics.gravity, ForceMode.Acceleration);

        float slow = Mathf.InverseLerp(MaxSpeed, minSpeed, flatSpeed);
        float porpoise = (1f - pitchAuth) * 7f * Mathf.Sin(Time.time * 2f * Mathf.PI * .07f);
        float slip = (1f - yawAuth) * 9f * Sway(71f) + asymThrust * 4f;
        float pitch = -Mathf.Asin(Mathf.Clamp(v.y / Mathf.Max(v.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg - Mathf.Lerp(1f, 5f, slow) + porpoise;
        // Nose up on its wheels it pressed its tail booms into the runway and was thrown off it: they need the height first.
        if (aircraft.NetworkgearDeployed) pitch = Mathf.Max(pitch, -1f - .7f * aircraft.radarAlt);
        if (rolling) Steer(0f, heading, 0f, AttitudeKp, AttitudeKd);
        else Steer(pitch - noseLift * AssistPitch + Sway(0f) * .3f, heading + slip, bank + Sway(7f) * .6f, AttitudeKp, AttitudeKd);
    }

    private void Crash(float dt, float wingL, float wingR, float flatSpeed)
    {
        crash += dt;
        float support = Mathf.Clamp01(1f - crash / CrashFade) * .85f;
        Vector3 v = rb.linearVelocity;
        rb.AddForce(-Physics.gravity * support + Vector3.up * (v.y < 0f ? v.y * v.y * SinkDrag : 0f), ForceMode.Acceleration);
        // The more lopsided the wreck, the harder it rolls into the dead wing and the steeper it noses over;
        // the attitude hold slackens as it goes, so a long fall ends tumbling rather than gliding.
        float asym = Mathf.Clamp01(Mathf.Abs(wingL - wingR) * 3f);
        float side = Mathf.Abs(wingL - wingR) > .02f ? (wingL < wingR ? -1f : 1f) : (aircraft.NetId & 1) == 0 ? 1f : -1f;
        bank = Mathf.MoveTowards(bank, side * Mathf.Min(Mathf.Lerp(55f, 135f, asym), 5f + crash * (2f + 10f * asym)), RollRate * (1f + asym) * dt);
        float turnBank = Mathf.Clamp(bank, -80f, 80f);
        heading = Mathf.Repeat(heading + Mathf.Clamp(Scalar.Pull * Mathf.Tan(turnBank * Mathf.Deg2Rad) / flatSpeed * Mathf.Rad2Deg, -3f, 3f) * dt, 360f);
        float pitch = Mathf.Lerp(0f, 25f + 35f * asym, crash / Mathf.Lerp(20f, 10f, asym)) + Sway(13f) * 6f;
        float slack = Mathf.Lerp(1f, .4f, crash / 15f);
        Steer(pitch, heading, bank, AttitudeKp * .6f * slack, AttitudeKd * .8f * slack);
    }

    private void Steer(float pitch, float yaw, float roll, float kp, float kd)
    {
        Quaternion error = Quaternion.Euler(pitch, yaw, -roll) * Quaternion.Inverse(rb.rotation);
        error.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        Vector3 torque = float.IsNaN(axis.x) ? Vector3.zero : axis * (angle * Mathf.Deg2Rad * kp);
        rb.AddTorque(torque - rb.angularVelocity * kd, ForceMode.Acceleration);
    }

    private static float Sway(float seed) => (Mathf.PerlinNoise(Time.time * .07f + seed, seed * 3.1f) - .5f) * 2f;
}

// Every leg rides straight up into its well as one rigid piece (nomodkit mods/boscalisummer/aircraft/megaplane/tools/gear.py):
// the doors open, then the legs come down in a wave from the nose aft.
internal sealed class MegaplaneGear : MonoBehaviour
{
    private const float LegRate = 1f / 9f, DoorRate = 1f / 3f, Stroke = 5.47f;
    private const float Wave = .4f;   // the last leg starts this share of the whole time after the first
    private Aircraft aircraft;
    private Transform[] legs, doors;
    private Vector3[] legDown, doorAxis;
    private float[] legStart, doorSign;
    private Quaternion[] doorRest;
    private Renderer[] behindDoors;
    private bool posed;

    internal float Leg { get; private set; }
    internal float Door { get; private set; }
    internal int Legs => legs?.Length ?? 0;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        var legList = new List<Transform>(20);
        var doorList = new List<Transform>(8);
        var hidden = new List<Renderer>(64);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("Gear_")) legList.Add(t);
            else if (t.name.StartsWith("GearDoor_")) doorList.Add(t);
            else if (!t.name.StartsWith("GearWell_")) continue;
            if (!t.name.StartsWith("GearDoor_")) hidden.AddRange(t.GetComponentsInChildren<Renderer>(true));
        }
        legs = legList.ToArray();
        doors = doorList.ToArray();
        behindDoors = hidden.ToArray();
        legDown = new Vector3[legs.Length];
        legStart = new float[legs.Length];
        float fore = float.MinValue, aft = float.MaxValue;
        for (int i = 0; i < legs.Length; i++)
        {
            legDown[i] = legs[i].localPosition;
            legStart[i] = transform.InverseTransformPoint(legs[i].position).z;
            fore = Mathf.Max(fore, legStart[i]);
            aft = Mathf.Min(aft, legStart[i]);
        }
        for (int i = 0; i < legs.Length; i++) legStart[i] = Wave * Mathf.InverseLerp(fore, aft, legStart[i]);
        doorRest = new Quaternion[doors.Length];
        doorAxis = new Vector3[doors.Length];
        doorSign = new float[doors.Length];
        for (int i = 0; i < doors.Length; i++)
        {
            doorRest[i] = doors[i].localRotation;
            doorAxis[i] = MegaplaneSurfaces.Hinge(doors[i], Vector3.forward);
            // GearDoor_<row><O or I>_<side>: outer leaves drop outboard, inner ones towards the keel.
            doorSign[i] = (doors[i].name.EndsWith("_L") ? -1f : 1f) * (doors[i].name.Contains("I_") ? -1f : 1f);
        }
    }

    private void Update()
    {
        if (aircraft == null || legs.Length == 0) return;
        bool down = aircraft.NetworkgearDeployed;
        float leg = Leg, door = Door, dt = Time.deltaTime;
        if (!posed) Leg = Door = down ? 1f : 0f;
        else if (down)
        {
            Door = Mathf.MoveTowards(Door, 1f, DoorRate * dt);
            if (Door >= 1f) Leg = Mathf.MoveTowards(Leg, 1f, LegRate * dt);
        }
        else
        {
            Leg = Mathf.MoveTowards(Leg, 0f, LegRate * dt);
            if (Leg <= 0f) Door = Mathf.MoveTowards(Door, 0f, DoorRate * dt);
        }
        if (posed && leg == Leg && door == Door) return;
        bool shut = Door <= 0f;
        if (!posed || shut != door <= 0f)
            foreach (Renderer r in behindDoors) if (r != null) r.forceRenderingOff = shut;
        posed = true;
        for (int i = 0; i < legs.Length; i++)
            if (legs[i] != null) legs[i].localPosition = legDown[i] + Vector3.up * (Stroke * (1f - Mathf.SmoothStep(0f, 1f, (Leg - legStart[i]) / (1f - Wave))));
        float open = 90f * Mathf.SmoothStep(0f, 1f, Door);
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null) doors[i].localRotation = doorRest[i] * Quaternion.AngleAxis(doorSign[i] * open, doorAxis[i]);
    }
}

/// <summary>
/// Moves the Groza's visible ailerons, spoilers, rudders and elevators with the stick and pedals and the flaps with the
/// gear; damaged ones move slowly or stick. Looks only, adds no forces.
/// </summary>
internal sealed class MegaplaneSurfaces : MonoBehaviour
{
    private const float AileronMax = 12f, ElevatorMax = 10f, RudderMax = 10f, FlapInnerMax = 25f, FlapOuterMax = 20f, SpoilerMax = 45f;
    private const float SurfaceRate = 40f;
    private const float FlapSeconds = 9f;
    private Aircraft aircraft;
    private readonly Dictionary<Transform, AeroPart> actuatorOwners = new Dictionary<Transform, AeroPart>();
    private float flap;
    private readonly List<(Transform t, Quaternion rest, Vector3 axis, float sign)> ailerons = new List<(Transform, Quaternion, Vector3, float)>();
    private readonly List<(Transform t, Quaternion rest, Vector3 axis, float sign)> spoilers = new List<(Transform, Quaternion, Vector3, float)>();
    private readonly List<(Transform t, Quaternion rest, float sign)> rudders = new List<(Transform, Quaternion, float)>();
    private readonly List<(Transform t, Quaternion rest, Vector3 axis)> flapsInner = new List<(Transform, Quaternion, Vector3)>();
    private readonly List<(Transform t, Quaternion rest, Vector3 axis)> flapsOuter = new List<(Transform, Quaternion, Vector3)>();
    private readonly List<(Transform t, Quaternion rest, float sign)> elevators = new List<(Transform, Quaternion, float)>();

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            float side = n.EndsWith("_L") ? -1f : n.EndsWith("_R") ? 1f : 0f;
            if (n.StartsWith("Aileron_")) ailerons.Add((t, t.localRotation, Hinge(t, Vector3.right), side));
            else if (n.StartsWith("Spoilers_") || n.StartsWith("Spoiler_")) spoilers.Add((t, t.localRotation, Hinge(t, Vector3.right), side));
            else if (n.StartsWith("Rudder_")) rudders.Add((t, t.localRotation, side));
            else if (n.StartsWith("Flap_Inner_")) flapsInner.Add((t, t.localRotation, Hinge(t, Vector3.right)));
            else if (n.StartsWith("Flap_Outer_")) flapsOuter.Add((t, t.localRotation, Hinge(t, Vector3.right)));
            else if (n == "Elevator") elevators.Add((t, t.localRotation, 1f));
            else continue;
            actuatorOwners.Add(t, t.GetComponentInParent<AeroPart>(true));
        }
    }

    internal static Vector3 Hinge(Transform surface, Vector3 straight)
    {
        Transform marker = surface.Find("Axis_" + surface.name);
        return marker != null && marker.localPosition.sqrMagnitude > .0001f ? marker.localPosition.normalized : straight;
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) return; // hydraulics died: surfaces freeze where they were
        ControlInputs input = aircraft.GetInputs();
        float dt = Time.deltaTime;
        flap = Mathf.MoveTowards(flap, aircraft.NetworkgearDeployed && !aircraft.disabled ? 1f : 0f, dt / FlapSeconds);
        float roll = Mathf.Clamp(input.roll, -1f, 1f), pitch = Mathf.Clamp(input.pitch, -1f, 1f), yaw = Mathf.Clamp(input.yaw, -1f, 1f);

        float rate = SurfaceRate * dt;
        foreach ((Transform t, Quaternion rest, Vector3 axis, float sign) in ailerons) Deflect(t, rest, axis, AileronMax * roll * sign, rate);
        foreach ((Transform t, Quaternion rest, Vector3 axis, float sign) in spoilers)
        {
            Deflect(t, rest, axis, SpoilerMax * Mathf.Max(0f, roll * sign) + 8f * flap, rate);
        }
        foreach ((Transform t, Quaternion rest, float _) in rudders) Deflect(t, rest, Vector3.up, -RudderMax * yaw, rate);
        foreach ((Transform t, Quaternion rest, Vector3 axis) in flapsInner) Deflect(t, rest, axis, -FlapInnerMax * flap, rate);
        foreach ((Transform t, Quaternion rest, Vector3 axis) in flapsOuter) Deflect(t, rest, axis, -FlapOuterMax * flap, rate);
        foreach ((Transform t, Quaternion rest, float _) in elevators) Deflect(t, rest, Vector3.right, -ElevatorMax * pitch, rate);
    }

    private void Deflect(Transform t, Quaternion rest, Vector3 axis, float degrees, float step)
    {
        if (t == null || !t.IsChildOf(transform)) return;
        AeroPart owner = actuatorOwners[t];
        if (owner != null)
        {
            if (owner.IsDetached() || owner.hitPoints <= 0f) return;
            float response = Mathf.InverseLerp(0f, 85f, owner.hitPoints);
            degrees *= Mathf.Lerp(.25f, 1f, response);
            step *= Mathf.Lerp(.12f, 1f, response);
        }
        t.localRotation = Quaternion.RotateTowards(t.localRotation, rest * Quaternion.AngleAxis(degrees, axis), step);
    }
}

/// <summary>
/// Missile lookout of the Groza: the host scans for hostile missiles heading at it or friends close by and keeps them
/// tracked for the whole faction; it fires nothing itself.
/// </summary>
internal sealed class MegaplaneDefence : MonoBehaviour
{
    private const float Range = 9000f, EscortRange = 3000f, ApproachRadius = 1000f;
    private const float ScanInterval = .25f, TrackRefreshInterval = 1f;
    private Aircraft aircraft;
    private float nextScan;
    internal int Tracked { get; private set; }

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void Update()
    {
        if (aircraft == null || !aircraft.IsServer) return;
        FactionHQ hq = aircraft.NetworkHQ;
        if (aircraft.disabled || hq == null)
        {
            Tracked = 0;
            return;
        }
        float now = Time.timeSinceLevelLoad;
        if (now < nextScan) return;
        nextScan = now + ScanInterval;

        int tracked = 0;
        Vector3 at = aircraft.transform.position;
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        List<Missile> missiles = ThreatScan.ActiveMissiles();
        for (int i = 0; i < missiles.Count; i++)
        {
            Missile missile = missiles[i];
            if (missile == null || missile.disabled) continue;
            Vector3 offset = missile.transform.position - at;
            if (offset.sqrMagnitude > Range * Range) continue;
            FactionHQ owner = missile.NetworkHQ;
            if (owner == null || owner == hq || owner.faction == null ||
                FactionHelper.EmptyOrNoFactionOrNeutral(owner.faction.factionName)) continue;
            if (!ThreatensFormation(missile, hq, at, offset, velocity)) continue;

            TrackingInfo track = hq.GetTrackingData(missile.persistentID);
            if (track == null || now - track.lastSpottedTime >= TrackRefreshInterval)
                hq.RpcUpdateTrackingInfo(missile.persistentID);
            tracked++;
        }
        Tracked = tracked;
    }

    private static bool ThreatensFormation(Missile missile, FactionHQ hq, Vector3 at, Vector3 offset, Vector3 velocity)
    {
        if (UnitRegistry.TryGetUnit(missile.targetID, out Unit target) && target != null && !target.disabled &&
            target is not Missile && target.NetworkHQ == hq &&
            (target.transform.position - at).sqrMagnitude <= EscortRange * EscortRange)
            return true;

        Vector3 missileVelocity = missile.rb != null ? missile.rb.linearVelocity : missile.startingVelocity;
        Vector3 relativeVelocity = missileVelocity - velocity;
        float speedSquared = relativeVelocity.sqrMagnitude;
        float closing = -Vector3.Dot(offset, relativeVelocity);
        if (speedSquared < 1f || closing <= 0f) return false;
        Vector3 closest = offset + relativeVelocity * (closing / speedSquared);
        return closest.sqrMagnitude <= ApproachRadius * ApproachRadius;
    }
}

internal static class MegaplaneHangars
{
    internal const float AirStartHeight = 1500f;
    internal const float NearViewClip = .2f;

    /// <summary>Speed of an aircraft too big for any hangar, which starts in the air instead; 0 for all others.</summary>
    internal static float AirStartMs(AircraftDefinition d) => d == null ? 0f
        : d.jsonKey == MegaplaneTemplate.Key ? (MegaplaneFlight.MinSpeed + MegaplaneFlight.MaxSpeed) * .5f
        : d.jsonKey == Ff12Domain.JsonKey ? Ff12Domain.StartMs
        : d.jsonKey == Hc90Domain.JsonKey ? Hc90Domain.AirStartSpeedMs : 0f;

    internal static void Include(Hangar hangar)
    {
        AircraftDefinition mega = MegaplaneTemplate.Definition;
        if (hangar == null || mega == null) return;
        if (MissionProfile.AllowsModule("megaplane"))
            MegaplaneStores.CompletePreset(mega);
        HangarSupplyHelper.IncludeInHangar(hangar, mega, "megaplane",
            aircraft => Array.Exists(aircraft, IsDarkreach));
    }

    private static bool IsDarkreach(AircraftDefinition d) => d != null && (d.jsonKey == "Darkreach" || d.unitName == "SFB-81 Darkreach");
}
