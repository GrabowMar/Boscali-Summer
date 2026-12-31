using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What the KM-24 does beyond the game's own parts: the push of the tail rotor, the blades that cone and feather, the gun and sight
/// that follow the turret, the rams and braces of legs, doors and hatches, and the controls and dials of the pilot.</summary>
internal sealed class Km24Systems : MonoBehaviour
{
    private static readonly Vector3 FanAxis = new Vector3(.42f, .18f, -.80f); // the fan on the pilot's corner post blows at the face

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private RotorShaft shaft;
    [SerializeField] private AeroPart tail;
    [SerializeField] private Transform tailRotor, tailHub;
    [SerializeField] private Transform[] cuffs;
    [SerializeField] private Quaternion[] cuffRest;
    [SerializeField] private Renderer mainBlur, tailBlur;
    [SerializeField] private Transform gunYaw, gunPitch, gunBarrels, sightYaw, sightPitch;
    [SerializeField] private Transform[] lookers, targets; // each looks at its target
    [SerializeField] private Vector3[] hints; // the up direction of each, in its parent's space
    [SerializeField] private Transform[] braceUpper, braceLower; // folding braces: two links that meet in a knee
    [SerializeField] private Vector3[] braceSide; // the knee bends across this axis, in the upper link's parent's space
    [SerializeField] private float[] braceUpperLength, braceLowerLength;
    [SerializeField] private Transform[] engineDoors; // left, right
    [SerializeField] private BayDoor[] troopDoors; // left: upper, lower; right: upper, lower
    [SerializeField] private Transform stick, gunnerStick, collective, sightGrips, fan;
    [SerializeField] private Transform[] needles;
    [SerializeField] private Quaternion[] needleRest;

    private MaterialPropertyBlock block;
    private Color blurColour = Color.white;
    private WeaponStation gunStation, troopStation;
    private Turret turret;
    private float nextSlow, lastShot, spin, barrelSpin, fanSpin, doorsOpen;
    private int lastAmmo = -1;

    internal float RotorRatio => shaft != null && !shaft.detached ? shaft.GetRPMRatio() : 0f;
    internal float TorqueRatio =>
        shaft == null || shaft.detached ? 0f : Mathf.Abs(shaft.GetTorque()) * Km24Domain.RotorRpm * Mathf.PI / 30f / Km24Domain.MainRotorMaxWatts;
    internal int Squad => troopStation != null ? troopStation.Ammo : 0;

    internal int GunRounds => gunStation != null ? gunStation.Ammo : -1;

    /// <summary>How far the doors of one side stand open, 0 left, 1 right: the wider of its two halves.</summary>
    internal float DoorOpen(int side)
    {
        float open = 0f;
        for (int i = side * 2; troopDoors != null && i < side * 2 + 2 && i < troopDoors.Length; i++)
            if (troopDoors[i] != null) open = Mathf.Max(open, troopDoors[i].openAmount);
        return open;
    }

    // ---- template time ----

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, RotorShaft rotor)
    {
        aircraft = owner;
        shaft = rotor;
        tail = parts["TailFin"];
        tailRotor = nodes["Rotor_Tail"];
        tailHub = nodes["Rotor_Tail_Thrust"];
        cuffs = new Transform[Km24Domain.RotorBlades];
        cuffRest = new Quaternion[cuffs.Length];
        for (int i = 0; i < cuffs.Length; i++)
        {
            cuffs[i] = nodes["Cuff_" + i];
            cuffRest[i] = cuffs[i].localRotation;
        }
        mainBlur = nodes["RotorBlur_Main"].GetComponent<Renderer>();
        tailBlur = nodes["RotorBlur_Tail"].GetComponent<Renderer>();
        mainBlur.enabled = tailBlur.enabled = false;
        gunYaw = nodes["ChinTurret_Yaw"];
        gunPitch = nodes["ChinTurret_Pitch"];
        gunBarrels = nodes["ChinTurret_Barrels"];
        sightYaw = nodes["EoTurret_Yaw"];
        sightPitch = nodes["EoTurret_Pitch"];
        engineDoors = new[] { nodes["NacelleDoor_L"], nodes["NacelleDoor_R"] };
        stick = nodes["Stick"];
        gunnerStick = nodes["Stick_2"];
        collective = nodes["Throttle"];
        sightGrips = nodes["SightGrips"];
        fan = nodes["CockpitFan"];
        needles = System.Array.ConvertAll(new[] { "Speed", "Height", "Rotor", "Climb", "Torque", "Fuel" }, n => nodes["Needle_" + n]);
        needleRest = System.Array.ConvertAll(needles, n => n.localRotation);

        var who = new List<Transform>(32);
        var at = new List<Transform>(32);
        var up = new List<Vector3>(32);
        void Look(Transform art, Transform target)
        {
            Transform host = art.parent;
            Vector3 way = (target.position - art.position).normalized;
            Vector3 best = host.right; // the axis the piece turns about lies across it: that one never lines up with it
            foreach (Vector3 axis in new[] { host.up, host.forward })
                if (Mathf.Abs(Vector3.Dot(axis, way)) < Mathf.Abs(Vector3.Dot(best, way)) - .02f) best = axis;
            Transform pivot = Km24Template.Pivot(art.name + "_Aim", host, art.position, Quaternion.LookRotation(way, best));
            art.SetParent(pivot, true);
            who.Add(pivot);
            at.Add(target);
            up.Add(host.InverseTransformDirection(best));
        }
        void Pair(string barrel, string rod)
        {
            Transform a = nodes[barrel], b = nodes[rod];
            Transform hostA = a.parent, hostB = b.parent;
            // Each looks at a point that stays with the other's mount, not at the other's turning pivot.
            Transform pinA = Km24Template.Pivot(barrel + "_Pin", hostA, a.position, hostA.rotation), pinB = Km24Template.Pivot(rod + "_Pin", hostB, b.position, hostB.rotation);
            Look(a, pinB);
            Look(b, pinA);
        }
        foreach (string leg in new[] { "LG_Left", "LG_Right" })
        {
            Look(nodes[leg + "_Arm"], nodes[leg + "_Wheel"].parent); // the arm swings with the wheel; the rod below hangs on the arm
            Pair(leg + "_DamperBarrel", leg + "_DamperRod");
            Pair(leg + "_Ram_Barrel", leg + "_Ram_Rod");
        }
        Pair("LG_Front_Ram_Barrel", "LG_Front_Ram_Rod");
        foreach (string pair in new[] { "DoorStrut_L", "DoorStrut_R", "NacelleStrut_L", "NacelleStrut_R", "HatchStrut_Front", "HatchStrut_Rear" })
            Pair(pair + "_Barrel", pair + "_Rod");
        lookers = who.ToArray();
        targets = at.ToArray();
        hints = up.ToArray();

        string[] legs = { "LG_Left", "LG_Right", "LG_Front" };
        braceUpper = new Transform[legs.Length];
        braceLower = new Transform[legs.Length];
        braceSide = new Vector3[legs.Length];
        braceUpperLength = new float[legs.Length];
        braceLowerLength = new float[legs.Length];
        for (int i = 0; i < legs.Length; i++)
        {
            Transform upper = nodes[legs[i] + "_BraceUpper"], lower = nodes[legs[i] + "_BraceLower"];
            Transform host = upper.parent;
            Vector3 a = upper.position, b = lower.position, knee = nodes[legs[i] + "_BraceKnee"].position;
            Vector3 side = Vector3.Cross(b - a, knee - a).normalized;
            braceSide[i] = host.InverseTransformDirection(side);
            braceUpperLength[i] = Vector3.Distance(a, knee);
            braceLowerLength[i] = Vector3.Distance(b, knee);
            Transform one = Km24Template.Pivot(upper.name + "_Aim", host, a, Quaternion.LookRotation(knee - a, side));
            Transform two = Km24Template.Pivot(lower.name + "_Aim", lower.parent, b, Quaternion.LookRotation(knee - b, side));
            upper.SetParent(one, true);
            lower.SetParent(two, true);
            braceUpper[i] = one;
            braceLower[i] = two;
        }
    }

    internal void BindTroopDoors(BayDoor[] doors) => troopDoors = doors;

    // ---- flight ----

    // The game takes the disc from the blade's length, which here stops at the hinge: a smaller disc washes down harder.
    private void Start()
    {
        if (shaft != null) shaft.rotorDiskArea = Mathf.PI * Km24Domain.RotorRadiusM * Km24Domain.RotorRadiusM;
    }

    private void FixedUpdate()
    {
        // The droop stop: in a hard recovery with the lever down the air pushes the game's blades into the intakes.
        if (shaft != null && shaft.rotors != null)
            foreach (SwashRotor blade in shaft.rotors)
            {
                if (blade == null || blade.flapAngle >= -Km24Domain.DroopStopRad) continue;
                blade.flapAngle = -Km24Domain.DroopStopRad;
                blade.flapAngularVelocity = Mathf.Max(0f, blade.flapAngularVelocity);
            }
        if (aircraft == null || !aircraft.LocalSim || shaft == null || tail == null || tail.rb == null || tail.IsDetached()) return;
        float torque = shaft.detached ? 0f : Mathf.Abs(shaft.GetTorque());
        float health = Mathf.InverseLerp(-20f, 50f, tail.hitPoints);
        float push = Km24Domain.TailRotorThrust(torque, aircraft.GetInputs().yaw, RotorRatio, health);
        tail.rb.AddForceAtPosition(aircraft.transform.right * -push, tailHub.position);
    }

    // ---- what one sees ----

    private void Awake()
    {
        block = new MaterialPropertyBlock();
        if (mainBlur != null && mainBlur.sharedMaterial != null) blurColour = mainBlur.sharedMaterial.GetColor(ShaderIds.BaseColor);
    }

    private void Update()
    {
        if (aircraft == null || shaft == null) return;
        if (Time.time >= nextSlow) Slow();
        float dt = Time.deltaTime, ratio = RotorRatio;
        ControlInputs inputs = aircraft.GetInputs();

        // The head turns with the game's hub. Each cuff hangs outwards along its own back axis: up is a turn about its right one.
        Quaternion blade = Quaternion.Euler(Km24Domain.ConingDeg(ratio, inputs.throttle), 0f, 0f) *
                           Quaternion.Euler(0f, 0f, -Km24Domain.FeatherDeg(inputs.throttle));
        for (int i = 0; i < cuffs.Length; i++)
            if (cuffs[i] != null) cuffs[i].localRotation = cuffRest[i] * blade;
        if (tailRotor != null)
        {
            spin = Mathf.Repeat(spin + ratio * Km24Domain.TailRotorRpm * 6f * dt, 360f);
            tailRotor.localRotation = Quaternion.Euler(-spin, 0f, 0f);
        }
        float alpha = Km24Domain.BlurAlpha(ratio * Mathf.Min(1f, Time.timeScale > .01f ? Time.timeScale : 1f));
        Blur(mainBlur, alpha);
        Blur(tailBlur, alpha);

        Gun(dt);
        bool open = Km24Domain.EngineDoorsOpen(aircraft.Ignition, ratio, aircraft.speed, aircraft.radarAlt) && !aircraft.disabled;
        doorsOpen = Mathf.MoveTowards(doorsOpen, open ? 1f : 0f, dt / 3f);
        engineDoors[0].localRotation = Quaternion.Euler(0f, 0f, -Km24Domain.EngineDoorDeg * doorsOpen);
        engineDoors[1].localRotation = Quaternion.Euler(0f, 0f, Km24Domain.EngineDoorDeg * doorsOpen);
        Cockpit(inputs, ratio, dt);
    }

    private void Blur(Renderer disc, float alpha)
    {
        if (disc == null) return;
        bool shown = alpha > .01f;
        if (disc.enabled != shown) disc.enabled = shown;
        if (!shown) return;
        Color colour = blurColour;
        colour.a *= alpha;
        block.SetColor(ShaderIds.BaseColor, colour);
        disc.SetPropertyBlock(block);
    }

    // The mount turns out of sight at the same place; the art follows it, and so does the sight, which reaches further than the gun.
    private void Gun(float dt)
    {
        float turn = 0f, raise = 0f;
        if (turret != null)
        {
            turn = Mathf.DeltaAngle(0f, turret.transform.localEulerAngles.y);
            if (turret.elevationTransform != null) raise = Mathf.DeltaAngle(0f, turret.elevationTransform.localEulerAngles.x);
            if (lastAmmo >= 0 && gunStation.Ammo < lastAmmo) lastShot = Time.time;
            lastAmmo = gunStation.Ammo;
        }
        gunYaw.localRotation = sightYaw.localRotation = Quaternion.Euler(0f, turn, 0f);
        gunPitch.localRotation = sightPitch.localRotation = Quaternion.Euler(raise, 0f, 0f);
        sightGrips.localRotation = Quaternion.Euler(0f, turn * .25f, 0f);
        if (lastShot <= 0f || Time.time - lastShot > 1.2f) return;
        float speed = 1f - Mathf.Clamp01((Time.time - lastShot - .2f) / 1f);
        barrelSpin = Mathf.Repeat(barrelSpin + 2200f * speed * dt, 360f);
        gunBarrels.localRotation = Quaternion.Euler(0f, 0f, barrelSpin);
    }

    private void Cockpit(ControlInputs inputs, float ratio, float dt)
    {
        Quaternion lean = Quaternion.Euler(12f * Mathf.Clamp(inputs.pitch, -1f, 1f), 0f, -12f * Mathf.Clamp(inputs.roll, -1f, 1f));
        float ease = 1f - Mathf.Exp(-14f * Mathf.Min(dt, .1f));
        stick.localRotation = Quaternion.Slerp(stick.localRotation, lean, ease);
        gunnerStick.localRotation = Quaternion.Slerp(gunnerStick.localRotation, lean, ease);
        collective.localRotation = Quaternion.Slerp(collective.localRotation,
            Quaternion.Euler(Mathf.Lerp(12f, -10f, Mathf.Clamp01(inputs.throttle)), 0f, 0f), ease);
        if (aircraft.Ignition)
        {
            fanSpin = Mathf.Repeat(fanSpin + 1300f * dt, 360f);
            fan.localRotation = Quaternion.AngleAxis(fanSpin, FanAxis);
        }

        float climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        Needle(0, aircraft.speed * 3.6f, 0f, 360f, ease);
        Needle(1, aircraft.radarAlt, 0f, 1000f, ease);
        Needle(2, ratio * 100f, 0f, 120f, ease);
        Needle(3, climb, -30f, 30f, ease);
        Needle(4, TorqueRatio * 100f, 0f, 120f, ease);
        Needle(5, aircraft.GetFuelLevel() * Km24Domain.FuelInternalKg, 0f, 1500f, ease);
    }

    private void Needle(int index, float value, float lowest, float highest, float ease)
    {
        Quaternion wanted = needleRest[index] * Quaternion.Euler(0f, Km24Domain.NeedleDeg(value, lowest, highest), 0f);
        needles[index].localRotation = Quaternion.Slerp(needles[index].localRotation, wanted, ease);
    }

    // After legs, doors and hatches have moved: rams keep both ends on their pins, braces fold in their knees.
    private void LateUpdate()
    {
        if (aircraft == null) return;
        for (int i = 0; i < lookers.Length; i++)
        {
            Transform t = lookers[i];
            if (t == null || targets[i] == null) continue;
            Vector3 way = targets[i].position - t.position;
            if (way.sqrMagnitude > 1e-6f) t.rotation = Quaternion.LookRotation(way, t.parent.TransformDirection(hints[i]));
        }
        for (int i = 0; i < braceUpper.Length; i++)
        {
            Transform upper = braceUpper[i], lower = braceLower[i];
            if (upper == null || lower == null) continue;
            Vector3 a = upper.position, span = lower.position - a, side = upper.parent.TransformDirection(braceSide[i]);
            float length = span.magnitude, one = braceUpperLength[i], two = braceLowerLength[i];
            if (length < .05f) continue;
            Vector3 along = span / length;
            float run = (one * one - two * two + length * length) / (2f * length);
            Vector3 knee = a + along * run + Vector3.Cross(side, along).normalized * Mathf.Sqrt(Mathf.Max(0f, one * one - run * run));
            upper.rotation = Quaternion.LookRotation(knee - a, side);
            lower.rotation = Quaternion.LookRotation(knee - lower.position, side);
        }
    }

    // Twice a second: the stations, once the game has made them.
    private void Slow()
    {
        nextSlow = Time.time + .5f;
        if (aircraft.weaponStations == null) return;
        troopStation = null;
        foreach (WeaponStation station in aircraft.weaponStations)
        {
            if (station == null) continue;
            if (station.WeaponInfo != null && station.WeaponInfo.troops) troopStation = station;
            else if (station.WeaponInfo == Km24Weapons.ChinInfo && station.HasTurret() && turret == null)
            {
                gunStation = station;
                turret = station.GetTurret();
            }
        }
    }
}
