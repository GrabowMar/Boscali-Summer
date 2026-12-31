using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What the UC-48 does beyond the game's parts: flaps and lift propellers that blow the wing, spoilers, reverse thrust,
/// nose steering, and the poses of all its joints. Every peer works the poses out from what the game already syncs.</summary>
internal sealed class Uc48Flight : MonoBehaviour
{
    private const float LiftTurnsPerSecond = 40f, DoorSeconds = 2f, StockDiscRadius = 1.262f;
    // Flap lift sits behind the quarter chord. Less, and full forward stick no longer levels off; more, and the nose comes up late at take-off.
    private const float BlownLiftAft = .22f;
    // Flaps up, level flight would take half the back stick and leave the elevator nothing to pull with.
    private const float TailTrimDeg = 6f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Uc48Rig rig;
    [SerializeField] private LandingGear nose;
    [SerializeField] private AeroPart[] inner, outer, nacelles; // left, right
    [SerializeField] private ConstantSpeedProp[] props;
    [SerializeField] private Transform[] ailerons, elevators, tailplanes, linkUp, linkLow, balls; // left, right
    [SerializeField] private Transform rudder, centre;
    [SerializeField] private Renderer[] liftBlades, liftDiscs, farBlades;

    private readonly float[] drives = new float[Uc48Domain.DriveCount];
    private readonly float[] spoiler = new float[2], linkRest = new float[2];
    private Quaternion[] hingeRest, ballRest;
    private Vector3[] ballStarboard, ballUp;
    private BayDoor tail;
    private WeaponManager weapons;
    private bool started, awake, blurred;
    private float unfold, spin, turns, parkedBlend = 1f, sideDoor, airspeed;

    internal float Flap { get; private set; }
    internal float Spin => spin;
    internal float Airspeed => airspeed;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, LandingGear noseLeg,
        ConstantSpeedProp[] propellers)
    {
        aircraft = owner;
        nose = noseLeg;
        props = propellers;
        rig = owner.gameObject.AddComponent<Uc48Rig>();
        rig.Configure(Uc48Visuals.Rig, nodes);
        AeroPart[] Pair(string name) => new[] { parts[name + "_L"], parts[name + "_R"] };
        Transform[] Nodes(string name) => new[] { nodes[name + "_L"], nodes[name + "_R"] };
        inner = Pair("Wing_Inner");
        outer = Pair("Wing_Outer");
        nacelles = Pair("Nacelle");
        ailerons = Array.ConvertAll(Pair("Flap_Out"), p => p.liftNormal);
        elevators = Array.ConvertAll(Pair("Elevator"), p => p.liftNormal);
        tailplanes = Array.ConvertAll(Pair("Tailplane"), p => p.liftNormal);
        rudder = parts["Rudder"].liftNormal;
        linkUp = Nodes("MainLinkUp");
        linkLow = Nodes("MainLinkLow");
        balls = Nodes("Ball");
        centre = parts["Fuselage_Mid"].centerOfMass;

        var blades = new List<Renderer>(40);
        var discs = new List<Renderer>(8);
        var far = new List<Renderer>(8);
        MeshFilter stockDisc = props[0].propDisc;
        foreach (string side in new[] { "L", "R" })
        {
            for (int k = 1; k <= Uc48Domain.LiftPropsPerSide; k++)
            {
                Transform hub = nodes["LiftHub_" + side + k];
                for (int b = 1; b <= 5; b++) blades.Add(nodes["LiftBlade_" + side + k + "_" + b].GetComponent<Renderer>());
                Transform disc = Fs76Template.Pivot("LiftDisc_" + side + k, hub, hub.position, owner.transform.rotation);
                float size = Uc48Domain.LiftPropRadius / StockDiscRadius;
                disc.localScale = new Vector3(size, size, .5f);
                disc.gameObject.AddComponent<MeshFilter>().sharedMesh = props[0].propDiscMeshes[2];
                MeshRenderer shown = disc.gameObject.AddComponent<MeshRenderer>();
                shown.sharedMaterials = stockDisc.GetComponent<Renderer>().sharedMaterials;
                shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                shown.enabled = false;
                discs.Add(shown);
            }
            for (int b = 1; b <= 4; b++) far.Add(nodes["PropBlade_" + side + "_" + b + "_LOD"].GetComponent<Renderer>());
        }
        liftBlades = blades.ToArray();
        liftDiscs = discs.ToArray();
        farBlades = far.ToArray();
    }

    private void Awake()
    {
        hingeRest = new[]
        {
            ailerons[0].localRotation, ailerons[1].localRotation, elevators[0].localRotation, elevators[1].localRotation, rudder.localRotation,
        };
        ballRest = Array.ConvertAll(balls, b => b.localRotation);
        ballStarboard = Array.ConvertAll(balls, b => b.InverseTransformDirection(transform.right));
        ballUp = Array.ConvertAll(balls, b => Vector3.ProjectOnPlane(b.InverseTransformDirection(transform.up), Vector3.up).normalized);
        for (int i = 0; i < 2; i++) linkRest[i] = Uc48Domain.LinkAngle(LinkGap(i));
        aircraft.onSetPhysicsLod += Balance;
        foreach (ConstantSpeedProp prop in props)
        {
            ConstantSpeedProp own = prop;
            own.OnBladeDamage += () => ShortenBlades(own);
        }
    }

    // The table's rule: both pivots measured along the leg, which stands square to the fuselage.
    private float LinkGap(int side) => linkUp[side] == null || linkLow[side] == null
        ? Uc48Domain.LinkM : Vector3.Dot(linkUp[side].position - linkLow[side].position, transform.up);

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= Balance;
    }

    // Jointed physics takes the middle of the root's hulls for its centre of mass.
    private void Balance()
    {
        if (!aircraft.simplePhysics && aircraft.rb != null && centre != null)
            aircraft.rb.centerOfMass = aircraft.rb.transform.InverseTransformPoint(centre.position);
    }

    private static void ShortenBlades(ConstantSpeedProp prop)
    {
        foreach (ConstantSpeedProp.PropBlade blade in prop.blades)
            if (blade.renderer != null) blade.renderer.transform.localScale = new Vector3(1f, 1f, Mathf.Max(blade.GetLengthRatio(), .1f));
    }

    private bool Grounded => aircraft.radarAlt < .5f;

    private void FixedUpdate()
    {
        if (aircraft.rb == null) return;
        ControlInputs inputs = aircraft.GetInputs();
        bool localSim = aircraft.LocalSim;
        Vector3 wind = localSim ? aircraft.GetWindVelocity() : Vector3.zero;
        airspeed = localSim ? (aircraft.rb.linearVelocity - wind).magnitude : aircraft.speed;
        bool grounded = Grounded, working = aircraft.Ignition && !aircraft.disabled;
        float dt = Time.fixedDeltaTime;

        awake = working && Uc48Domain.LiftPropsWanted(grounded, airspeed, inputs.throttle, awake);
        float flapTarget = Uc48Domain.FlapTarget(airspeed, inputs.throttle, grounded);
        if (!started)
        {
            started = true;
            Flap = flapTarget;
            spin = unfold = awake ? 1f : 0f;
            parkedBlend = grounded ? 1f : 0f;
        }
        Flap = Mathf.MoveTowards(Flap, flapTarget, dt / Uc48Domain.FlapSeconds);
        foreach (Transform t in tailplanes) if (t != null) t.localRotation = Quaternion.Euler(TailTrimDeg * (1f - Flap), 0f, 0f);
        unfold = Mathf.MoveTowards(unfold, awake || spin > 0f ? 1f : 0f, dt / Uc48Domain.UnfoldSeconds);
        spin = Mathf.MoveTowards(spin, awake && unfold >= 1f ? 1f : 0f, dt / Uc48Domain.SpoolSeconds);
        parkedBlend = Mathf.MoveTowards(parkedBlend, grounded && aircraft.speed < 2f ? 1f : 0f, dt);
        bool dump = Uc48Domain.LiftDump(grounded, inputs.throttle, aircraft.speed);
        for (int i = 0; i < 2; i++)
            spoiler[i] = Mathf.MoveTowards(spoiler[i], Uc48Domain.SpoilerTarget(i == 0 ? -1 : 1, inputs.roll, Flap, dump), 4f * dt);

        if (!localSim) return;
        if (nose != null) nose.steeringLock = grounded ? Uc48Domain.NoseSteerLock(aircraft.speed) : 0f;
        float density = aircraft.airDensity, reverse = Uc48Domain.ReverseThrust(grounded, inputs.throttle, inputs.brake, aircraft.speed);
        float lift = Uc48Domain.LiftPropsPerSide * Uc48Domain.LiftPropThrust(airspeed) * spin * density / 1.225f;
        for (int i = 0; i < 2; i++)
        {
            bool turning = props[i] != null && props[i].IsOperable() && !nacelles[i].IsDetached();
            Blow(inner[i], Uc48Domain.InnerPanel, turning ? props[i].GetThrust() : 0f, 1f, wind, density);
            float share = 1f - spoiler[i] * (dump ? Uc48Domain.SpoilerDumpLoss : Uc48Domain.SpoilerRollLoss);
            Blow(outer[i], Uc48Domain.OuterPanel, lift, share, wind, density);
            if (lift > 0f && !outer[i].IsDetached() && outer[i].rb != null)
                outer[i].rb.AddForceAtPosition(outer[i].transform.forward * lift, outer[i].transform.position);
            if (reverse > 0f && turning && props[i].RPM > 300f && nacelles[i].rb != null)
                nacelles[i].rb.AddForceAtPosition(nacelles[i].transform.forward * -reverse, nacelles[i].transform.position);
        }
    }

    // Lift and drag that the flaps and the wash add to one wing panel.
    private void Blow(AeroPart part, float area, float thrust, float share, Vector3 wind, float density)
    {
        // ExtraLift and ExtraDrag are both zero when flaps are fully retracted.
        if (Flap <= 0f || part == null || part.IsDetached() || part.rb == null) return;
        Transform t = part.transform;
        Vector3 v = t.InverseTransformDirection(part.rb.GetPointVelocity(t.position) - wind);
        if (v.z < 1f) return;
        float speed2 = v.y * v.y + v.z * v.z, q = .5f * density * speed2, alpha = -Mathf.Atan2(v.y, v.z) * Mathf.Rad2Deg;
        float tc = Mathf.Max(thrust, 0f) / Mathf.Max(q * area, 1f);
        float lift = Uc48Domain.ExtraLift(alpha, tc, Flap), drag = Uc48Domain.ExtraDrag(Uc48Domain.CleanLift(alpha), lift, tc, Flap);
        Vector3 along = new Vector3(0f, v.y, v.z) / Mathf.Sqrt(speed2);
        Vector3 force = q * area * (lift * share * Vector3.Cross(along, Vector3.right) - drag * along) * Mathf.Lerp(.5f, 1f, part.hitPoints / 100f);
        part.rb.AddForceAtPosition(t.TransformDirection(force), t.position - t.forward * BlownLiftAft);
    }

    private void LateUpdate()
    {
        if (aircraft.displayDetail < .1f) return;
        ShowBlades();
        float dt = Time.deltaTime;
        if (spin > 0f) turns = Mathf.Repeat(turns + spin * LiftTurnsPerSecond * dt, 1f);
        ControlInputs inputs = aircraft.GetInputs();

        if (weapons == null) weapons = aircraft.weaponManager;
        if (tail == null && weapons != null) tail = weapons.hardpointSets[Uc48Domain.HoldSet].hardpoints[0].bayDoors[0];
        bool guns = weapons != null && weapons.hardpointSets[Uc48Domain.DoorSet].mount.MountType != NuclearOption.SavedMission.MountType.Empty;
        sideDoor = Mathf.MoveTowards(sideDoor, guns ? 1f : 0f, dt / DoorSeconds);
        Set(Uc48Domain.Drive.CrewDoor, aircraft.MeanOpening);
        Set(Uc48Domain.Drive.SideOut, Mathf.Clamp01(sideDoor * 4f));
        Set(Uc48Domain.Drive.SideAft, Mathf.Clamp01((sideDoor - .25f) / .75f));

        float open = tail != null ? tail.openAmount : 0f;
        (float door, float legs, float ramp) down = Uc48Domain.TailDoors(open, true), level = Uc48Domain.TailDoors(open, false);
        Set(Uc48Domain.Drive.Door, down.door);
        Set(Uc48Domain.Drive.Legs, down.legs * parkedBlend);
        Set(Uc48Domain.Drive.Ramp, Mathf.Lerp(level.ramp, down.ramp, parkedBlend));

        Set(Uc48Domain.Drive.LinkL, Uc48Domain.LinkAngle(LinkGap(0)) - linkRest[0]);
        Set(Uc48Domain.Drive.LinkR, Uc48Domain.LinkAngle(LinkGap(1)) - linkRest[1]);
        Set(Uc48Domain.Drive.Flap, Flap);
        Set(Uc48Domain.Drive.AileronL, -Deflection(ailerons[0], 0) / Uc48Domain.AileronTravel);
        Set(Uc48Domain.Drive.AileronR, -Deflection(ailerons[1], 1) / Uc48Domain.AileronTravel);
        Set(Uc48Domain.Drive.SpoilerL, spoiler[0]);
        Set(Uc48Domain.Drive.SpoilerR, spoiler[1]);
        Set(Uc48Domain.Drive.Lift, turns);
        Set(Uc48Domain.Drive.Wake, unfold);
        float yaw = -Deflection(rudder, 4) / Uc48Domain.TailTravel;
        Set(Uc48Domain.Drive.Rudder, yaw);
        Set(Uc48Domain.Drive.Pedal, yaw);
        Set(Uc48Domain.Drive.Elevator, -Deflection(elevators[elevators[0] != null ? 0 : 1], elevators[0] != null ? 2 : 3) / Uc48Domain.TailTravel);
        Set(Uc48Domain.Drive.Stick, -inputs.pitch); // the stick's own positive is back
        Set(Uc48Domain.Drive.Yoke, inputs.roll * 60f);
        Set(Uc48Domain.Drive.Throttle, inputs.throttle);
        if (aircraft.displayDetail > 1f) Instruments();
        rig.Apply(drives);
    }

    private void Set(Uc48Domain.Drive drive, float value) => drives[(int)drive] = value;

    private void Needle(string name, float value) => drives[(int)Uc48Domain.Drive.FirstNeedle + Array.IndexOf(Uc48Domain.Needles, name)] = value;

    // Degrees the game has turned a surface's hinge about its own right axis.
    private float Deflection(Transform hinge, int index)
    {
        if (hinge == null) return 0f;
        Quaternion q = Quaternion.Inverse(hingeRest[index]) * hinge.localRotation;
        return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg);
    }

    private void ShowBlades()
    {
        bool blur = spin > .3f;
        if (blur != blurred)
        {
            blurred = blur;
            foreach (Renderer blade in liftBlades) if (blade != null) blade.enabled = !blur;
            foreach (Renderer disc in liftDiscs) if (disc != null) disc.enabled = blur;
        }
        // The game hides only the near blades of a turning propeller.
        for (int i = 0; i < farBlades.Length; i++)
        {
            ConstantSpeedProp prop = props[i / 4];
            if (farBlades[i] != null && prop != null) farBlades[i].enabled = prop.blades[i % 4].renderer.enabled;
        }
    }

    // Degrees clockwise; the scales are painted on the panel (SCALES in uc48_cockpit.py).
    private void Instruments()
    {
        static float Dial(float value, float v0, float a0, float v1, float a1) => Mathf.Lerp(a0, a1, Mathf.InverseLerp(v0, v1, value));
        Vector3 euler = aircraft.transform.eulerAngles;
        float climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f, altitude = Mathf.Max(aircraft.GlobalPosition().y, 0f);
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R", number = i == 0 ? "_1" : "_2";
            Needle("Needle_ASI" + side, Dial(airspeed * 3.6f, 0f, -160f, 500f, 160f));
            Needle("Needle_ALT" + side, altitude % 1000f * .36f);
            Needle("Needle_ALK" + side, altitude % 10000f * .036f);
            Needle("Needle_VSI" + side, Dial(climb, -20f, -250f, 20f, 70f));
            Needle("Card" + side, -euler.y);
            if (nacelles[i] != null && nacelles[i].TryGetComponent(out TurbineEngine engine) && props[i] != null)
            {
                float power = Mathf.Clamp01(engine.currentPower / engine.maxPower);
                Needle("Needle_TQ" + number, Dial(power * 100f, 0f, -135f, 120f, 95f));
                Needle("Needle_NP" + number, Dial(props[i].GetRPMRatio() * 100f, 0f, -135f, 120f, 95f));
                Needle("Needle_ITT" + number, Dial(engine.RPMRatio * 450f + power * 350f, 0f, -135f, 1000f, 95f));
            }
            if (balls[i] != null)
                balls[i].localRotation = ballRest[i] * Quaternion.AngleAxis(-Mathf.DeltaAngle(0f, euler.z), Vector3.up) *
                    Quaternion.AngleAxis(Mathf.DeltaAngle(0f, euler.x), ballStarboard[i]) * Quaternion.AngleAxis(euler.y, ballUp[i]);
        }
        Needle("Needle_FUEL", Dial(aircraft.GetFuelLevel() * 100f, 0f, -120f, 100f, 120f));
        Needle("Needle_FLAP", Dial(Flap * 100f, 0f, -120f, 100f, 60f));
    }
}
