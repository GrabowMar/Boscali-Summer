using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Everything on the TR-59 that one sees move: pods with their outer wings, rotors and pushers, the drooping flaperons, foreplanes
/// and tail surfaces, the gun, both eyes, the lid of the nose cells and the doors of the side cells.</summary>
internal sealed class Tr59Systems : MonoBehaviour
{
    private const float BlurFrom = .35f;       // of full speed: from here on the disc shows instead of the blades
    private const float SelectGraceSec = 1.25f, FiredHoldSec = 4f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Tr59Propulsion propulsion;
    [SerializeField] private Transform[] pods, hubs, cuffs, pushers;
    [SerializeField] private Vector3[] cuffAxes;
    [SerializeField] private Renderer[] blades, rotorBlurs, pusherBlades, pusherBlurs;
    [SerializeField] private Transform[] flaperons, ailerons, foreplanes, lowTails, rudders;
    [SerializeField] private Quaternion[] flaperonRest;
    [SerializeField] private Vector3 barrelRest;
    [SerializeField] private Vector3[] aileronAxes, lowTailAxes, rudderAxes;
    [SerializeField] private Transform gunYoke, gunPitch, gunBarrels, eyeYaw, eyePitch, noseEye, noseLid;
    [SerializeField] private Transform[] cellDoors;
    [SerializeField] private UnitPart nose, hull;

    private readonly Tr59BaysState bays = new Tr59BaysState();
    private readonly float[] spin = new float[6];
    private readonly float[] until = new float[3];
    private bool rotorsBlurred, pushersBlurred;
    private Turret turret;
    private Gun gun;
    private int lastRounds = -1;
    private float nextSearch, nextNotice, recoil, barrelSpin, barrelAngle;

    internal bool Ready(int zone) => bays.Ready(zone);
    internal bool NoseLost => nose == null || nose.IsDetached() || nose.hitPoints <= 15f;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        propulsion = owner.GetComponent<Tr59Propulsion>();
        nose = parts["nose"];
        hull = owner.GetComponent<AeroPart>();
        pods = new[] { nodes["Nacelle_L"], nodes["Nacelle_R"] };
        hubs = new[] { nodes["RotorHub_L"], nodes["RotorHub_R"] };
        Transform root = owner.transform;

        // The axes in each part's own frame: every node of the model stands square to the aircraft.
        var cuffList = new List<Transform>(6);
        var axes = new List<Vector3>(6);
        var bladeList = new List<Renderer>(12);
        foreach (string side in new[] { "L_", "R_" })
            for (int i = 0; i < 3; i++)
            {
                Transform cuff = nodes["Cuff_" + side + i], hub = hubs[side == "L_" ? 0 : 1];
                cuffList.Add(cuff);
                axes.Add(Vector3.ProjectOnPlane(root.InverseTransformVector(cuff.position - hub.position), Vector3.forward).normalized);
                bladeList.Add(nodes["Blade_" + side + i].GetComponent<Renderer>());
                bladeList.Add(cuff.GetComponent<Renderer>());
            }
        cuffs = cuffList.ToArray();
        cuffAxes = axes.ToArray();
        blades = bladeList.ToArray();
        rotorBlurs = new[] { Disc(nodes["RotorBlur_L"]), Disc(nodes["RotorBlur_R"]) };

        string[] corners = { "Up_L", "Up_R", "Low_L", "Low_R" };
        pushers = System.Array.ConvertAll(corners, c => nodes["PusherHub" + c]);
        pusherBlades = System.Array.ConvertAll(corners, c => nodes["PusherBlades" + c].GetComponent<Renderer>());
        pusherBlurs = System.Array.ConvertAll(corners, c => Disc(nodes["PusherBlur" + c]));

        flaperons = new[] { nodes["Flaperon_In_L"], nodes["Flaperon_In_R"], nodes["Flaperon_Out_L"], nodes["Flaperon_Out_R"] };
        flaperonRest = System.Array.ConvertAll(flaperons, f => f.localRotation); // they hang on hinges that follow the wing's own line
        ailerons = new[] { nodes["Aileron_L"], nodes["Aileron_R"] };
        aileronAxes = new[] { new Vector3(.9864f, .0905f, .1369f), new Vector3(.9864f, -.0905f, -.1369f) };
        foreplanes = new[] { nodes["Canard_L"], nodes["Canard_R"] };
        lowTails = new[] { nodes["RuddervatorLow_L"], nodes["RuddervatorLow_R"] };
        lowTailAxes = new[] { new Vector3(.9009f, .4193f, .1125f), new Vector3(.9009f, -.4193f, -.1125f) };
        rudders = new[] { nodes["Rudder_L"], nodes["Rudder_R"] };
        rudderAxes = new[] { new Vector3(.1691f, .7957f, -.5816f), new Vector3(-.1691f, .7957f, -.5816f) }; // both upward: same turn, same way

        gunYoke = nodes["ChinGunYoke"];
        gunPitch = nodes["ChinGunPitch"];
        gunBarrels = nodes["ChinGunBarrels"];
        barrelRest = gunBarrels.localPosition;
        eyeYaw = nodes["EoIrGimbal"];
        eyePitch = nodes["EoIrPitch"];
        noseEye = nodes["NoseTurret"];
        noseLid = nodes[Tr59Domain.NoseLid.Node];
        cellDoors = new[] { nodes[Tr59Domain.CellDoorL.Node], nodes[Tr59Domain.CellDoorR.Node] };
    }

    private static Renderer Disc(Transform node)
    {
        Renderer disc = node.GetComponent<Renderer>();
        disc.enabled = false;
        disc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return disc;
    }

    // ---- weapons: which lid opens, and may a round leave ----

    internal int ZoneOf(Weapon weapon)
    {
        if (weapon == null) return -1;
        Hardpoint point = weapon.hardpoint;
        if (point == null || point.transform == null) return -1;
        for (int i = 0; i < Tr59Domain.StationCount; i++)
            if (point.transform.name == Tr59Weapons.AnchorName(i)) return Tr59Domain.ZoneOfStation(i);
        return -1;
    }

    /// <summary>The zone the station's next round leaves from, or -1.</summary>
    internal int NextZone(WeaponStation station)
    {
        if (station == null || station.Weapons == null) return -1;
        for (int i = 0; i < station.Weapons.Count; i++)
        {
            Weapon weapon = station.Weapons[(Mathf.Max(0, station.weaponIndex) + i) % station.Weapons.Count];
            if (weapon != null && weapon.ammo > 0) return ZoneOf(weapon);
        }
        return -1;
    }

    internal void Want(int zone, float seconds)
    {
        if (zone > 0 && zone < until.Length) until[zone] = Mathf.Max(until[zone], Time.time + seconds);
    }

    internal bool AllowLaunch(WeaponStation station)
    {
        int zone = NextZone(station);
        if (zone < 1 || zone > 2) return true;
        Want(zone, FiredHoldSec);
        if (!aircraft.LocalSim || bays.Ready(zone)) return true; // replayed on another machine: whoever flies it has passed this gate
        if (GameManager.IsLocalAircraft(aircraft) && Time.unscaledTime >= nextNotice && !Tr59BaysState.CanOpen(zone, aircraft.speed) &&
            SceneSingleton<GameplayUI>.i != null)
        {
            nextNotice = Time.unscaledTime + 2f;
            SceneSingleton<GameplayUI>.i.GameMessage(zone == 1 ? "NOSE CELLS SHUT ABOVE 200 KT" : "SIDE CELLS SHUT ABOVE 220 KT", 3f);
        }
        return false;
    }

    internal void PreviewBays(bool open)
    {
        if (aircraft == null || aircraft.networked) return;
        bays.Preview(open);
    }

    private void Update()
    {
        if (aircraft == null) return;
        bool alive = !aircraft.disabled && aircraft.Ignition, airborne = alive && !propulsion.OnGround;
        if (airborne && aircraft.weaponManager != null) Want(NextZone(aircraft.weaponManager.currentWeaponStation), SelectGraceSec);
        // The game's pilot attacks at full throttle, past both limits: held to them it never fired.
        float speed = aircraft.Player == null ? 0f : aircraft.speed;
        if (aircraft.networked)
            bays.Step(Time.deltaTime, speed, alive && Time.time < until[1], alive && Time.time < until[2], !NoseLost, hull == null || hull.hitPoints > 20f);
    }

    // ---- the picture ----

    private void LateUpdate()
    {
        if (aircraft == null || propulsion == null) return;
        float dt = Time.deltaTime;
        TurnRotors(dt);
        MoveSurfaces();
        MoveEyes(dt);
        MoveGun(dt);
        Open(noseLid, Tr59Domain.NoseLid, bays.Nose01);
        Open(cellDoors[0], Tr59Domain.CellDoorL, bays.Cells01);
        Open(cellDoors[1], Tr59Domain.CellDoorR, bays.Cells01);
    }

    private static void Open(Transform door, Tr59Domain.HingeSpec hinge, float share)
    {
        if (door != null) door.localRotation = Quaternion.AngleAxis(hinge.Degrees * share, new Vector3(hinge.X, hinge.Y, hinge.Z));
    }

    private void TurnRotors(float dt)
    {
        float rpm = propulsion.RotorRpmRatio, small = propulsion.PusherRpmRatio;
        Quaternion tilt = Quaternion.AngleAxis(-propulsion.TiltDeg, Vector3.right);
        for (int i = 0; i < 2; i++)
        {
            if (!propulsion.PodLost(i) && pods[i] != null) pods[i].localRotation = tilt;
            spin[i] = Mathf.Repeat(spin[i] + rpm * Tr59TiltRotorState.RotorDegPerSec * dt, 360f);
            if (hubs[i] != null) hubs[i].localRotation = Quaternion.AngleAxis(i == 0 ? -spin[i] : spin[i], Vector3.forward);
        }
        // Coarse in the cruise, fine in the hover.
        float pitch = Mathf.Lerp(0f, -22f, propulsion.TiltDeg / Tr59TiltRotorState.HoverTiltDeg);
        for (int i = 0; i < cuffs.Length; i++)
            if (cuffs[i] != null) cuffs[i].localRotation = Quaternion.AngleAxis(i < 3 ? -pitch : pitch, cuffAxes[i]);
        for (int i = 0; i < pushers.Length; i++)
        {
            spin[2 + i] = Mathf.Repeat(spin[2 + i] + small * Tr59TiltRotorState.PusherDegPerSec * dt, 360f);
            if (pushers[i] != null) pushers[i].localRotation = Quaternion.AngleAxis((i & 1) == 0 ? -spin[2 + i] : spin[2 + i], Vector3.forward);
        }
        if (rpm > BlurFrom != rotorsBlurred) Swap(rotorsBlurred = !rotorsBlurred, blades, rotorBlurs);
        if (small > BlurFrom != pushersBlurred) Swap(pushersBlurred = !pushersBlurred, pusherBlades, pusherBlurs);
    }

    private static void Swap(bool blurred, Renderer[] solid, Renderer[] discs)
    {
        foreach (Renderer r in solid)
            if (r != null) r.enabled = !blurred;
        foreach (Renderer r in discs)
            if (r != null) r.enabled = blurred;
    }

    private void MoveSurfaces()
    {
        ControlInputs inputs = aircraft.GetInputs();
        float pitch = Mathf.Clamp(inputs.pitch, -1f, 1f), roll = Mathf.Clamp(inputs.roll, -1f, 1f), yaw = Mathf.Clamp(inputs.yaw, -1f, 1f);
        // The game turns the flaperons' hinges for roll and lift; the droop of the hover comes on top, on the art below them.
        Quaternion droop = Quaternion.AngleAxis(-Tr59TiltRotorState.FlaperonMaxDroopDeg * propulsion.FlaperonDroop01, Vector3.right);
        for (int i = 0; i < flaperons.Length; i++)
            if (flaperons[i] != null) flaperons[i].localRotation = droop * flaperonRest[i];
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Turn(ailerons[i], aileronAxes[i], 18f * side * roll);
            Turn(foreplanes[i], Vector3.right, 14f * pitch);
            Turn(lowTails[i], lowTailAxes[i], -20f * pitch + 16f * side * yaw);
            Turn(rudders[i], rudderAxes[i], -20f * yaw);
        }
    }

    private static void Turn(Transform part, Vector3 axis, float degrees)
    {
        if (part != null) part.localRotation = Quaternion.AngleAxis(degrees, axis);
    }

    private void MoveEyes(float dt)
    {
        if (NoseLost) return;
        Vector3 look = Vector3.forward;
        if (!aircraft.disabled && aircraft.weaponManager != null)
        {
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets != null && targets.Count > 0 && targets[0] != null)
                look = aircraft.transform.InverseTransformDirection(targets[0].transform.position - eyeYaw.position).normalized;
        }
        float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, down = -Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
        float step = 120f * dt;
        eyeYaw.localRotation = Quaternion.RotateTowards(eyeYaw.localRotation, Quaternion.Euler(0f, Mathf.Clamp(yaw, -120f, 120f), 0f), step);
        eyePitch.localRotation = Quaternion.RotateTowards(eyePitch.localRotation, Quaternion.Euler(Mathf.Clamp(down, -15f, 80f), 0f, 0f), step);
        noseEye.localRotation = Quaternion.RotateTowards(noseEye.localRotation,
            Quaternion.Euler(Mathf.Clamp(down, -15f, 20f), Mathf.Clamp(yaw, -20f, 20f), 0f), step);
    }

    private void MoveGun(float dt)
    {
        if (NoseLost) return;
        if (turret == null)
        {
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + .5f;
            turret = Tr59Weapons.FindGun(aircraft);
            gun = turret != null ? turret.GetComponentInChildren<Gun>(true) : null;
            lastRounds = gun != null ? gun.ammo : -1;
            if (turret == null) return;
        }
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : turret.transform;
        gunYoke.localRotation = Quaternion.Euler(0f, Mathf.DeltaAngle(0f, turret.transform.localEulerAngles.y), 0f);
        gunPitch.localRotation = Quaternion.Euler(Mathf.DeltaAngle(0f, elevation.localEulerAngles.x), 0f, 0f);
        if (gun != null)
        {
            if (gun.ammo < lastRounds)
            {
                recoil = .03f;
                barrelSpin = 1600f;
            }
            lastRounds = gun.ammo;
        }
        recoil = Mathf.MoveTowards(recoil, 0f, .35f * dt);
        barrelSpin = Mathf.MoveTowards(barrelSpin, 0f, 3200f * dt);
        barrelAngle = Mathf.Repeat(barrelAngle + barrelSpin * dt, 360f);
        gunBarrels.localRotation = Quaternion.Euler(0f, 0f, barrelAngle);
        gunBarrels.localPosition = barrelRest + Vector3.back * recoil;
    }
}

/// <summary>One leg of the TR-59: opens the doors in its way before it moves, turns the bogie flat along the bay, draws the brace out to the
/// leg and hides what lies in the well.</summary>
[DefaultExecutionOrder(-50)]
internal sealed class Tr59GearRig : MonoBehaviour
{
    internal const float MaxSteerDeg = 48f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private LandingGear gear;
    [SerializeField] private int side;
    [SerializeField] private float foldDegrees, braceLength;
    [SerializeField] private Transform swivel, brace;
    [SerializeField] private Quaternion stowed;
    [SerializeField] private Vector3 braceTip;
    [SerializeField] private Transform[] doors;
    [SerializeField] private Vector3[] doorAxes;
    [SerializeField] private float[] doorDegrees;
    [SerializeField] private Renderer[] legArt;
    private float open;
    private bool hidden, selfContact;

    internal void Configure(Aircraft owner, LandingGear leg, int sideSign, string tag, Tr59Domain.HingeSpec fold, Transform bogie, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        gear = leg;
        side = sideSign;
        foldDegrees = fold.Degrees;
        swivel = bogie;
        // Folded, the axle lies level across the aircraft again, so the wheels stand upright in the bay.
        Transform mount = transform.parent;
        Quaternion level = owner.transform.rotation;
        stowed = Quaternion.Inverse(mount.rotation * Quaternion.AngleAxis(fold.Degrees, Vector3.right) * Quaternion.Inverse(mount.rotation) * level) * level;

        var found = new List<Transform>();
        var axes = new List<Vector3>();
        var degrees = new List<float>();
        foreach (Tr59Domain.HingeSpec door in Tr59Domain.CyclingDoors)
        {
            if (!door.Node.StartsWith("LG_" + tag, System.StringComparison.Ordinal)) continue;
            found.Add(nodes[door.Node]);
            axes.Add(new Vector3(door.X, door.Y, door.Z));
            degrees.Add(door.Degrees);
        }
        doors = found.ToArray();
        doorAxes = axes.ToArray();
        doorDegrees = degrees.ToArray();

        Transform arm = nodes["LG_" + tag + "_Brace"];
        Vector3 tip = side == 0 ? new Vector3(0f, -2.41f, 2.46f) : new Vector3(side * 1.16f, -2.03f, -.86f); // where it meets the leg
        Vector3 foot = side == 0 ? new Vector3(0f, -1.61f, 1.89f) : new Vector3(side * .28f, -1.50f, -1.75f); // and its bracket in the bay
        tip = owner.transform.TransformPoint(tip);
        foot = owner.transform.TransformPoint(foot);
        braceTip = transform.InverseTransformPoint(tip);
        brace = Fs76Template.Pivot("Tr59Brace_" + tag, mount, foot, Quaternion.LookRotation(tip - foot, owner.transform.up));
        braceLength = Vector3.Distance(foot, tip);
        arm.SetParent(brace, true);

        var art = new List<Renderer>();
        foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>(true))
            if (r.enabled) art.Add(r);
        foreach (MeshRenderer r in arm.GetComponentsInChildren<MeshRenderer>(true)) art.Add(r);
        legArt = art.ToArray();
    }

    /// <summary>The game breaks a leg whose ground line touches something: its own closing doors do not count.</summary>
    internal void IgnoreSelfContact()
    {
        gear.contactCollider = null;
        gear.compressionDistance = 0f;
        selfContact = true;
    }

    private void FixedUpdate()
    {
        if (gear == null || aircraft == null) return;
        if (selfContact)
        {
            selfContact = false;
            if (!(aircraft.remoteSim && aircraft.NetId != 0) && aircraft.gearState != LandingGear.GearState.LockedRetracted &&
                gear.attachedPart != null && !gear.attachedPart.IsDetached()) gear.enabled = true;
        }
        if (side != 0 || !gear.enabled) return;
        if (!gear.WeightOnWheel(.01f))
        {
            gear.steeringLock = 0f;
            return;
        }
        float speed = gear.groundSpeed;
        float limit = Mathf.Atan2(4.9f * Tr59Domain.WheelbaseM, speed * speed) * Mathf.Rad2Deg;
        gear.steeringLock = Mathf.Min(MaxSteerDeg, limit) * (1f - Mathf.Clamp01(gear.foldAmount * 5f));
    }

    private void LateUpdate()
    {
        if (gear == null || aircraft == null) return;
        LandingGear.GearState state = aircraft.gearState;
        bool moving = state == LandingGear.GearState.Extending || state == LandingGear.GearState.Retracting;
        float fold = Mathf.Clamp01(gear.foldAmount);
        open = Tr59GearSequence.StepDoor(open, Tr59GearSequence.DoorsWanted(moving, fold), Time.deltaTime);
        gear.foldSpeed = moving ? Tr59GearSequence.LegSpeed(foldDegrees, open) : foldDegrees / Tr59GearSequence.LegSec;
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null) doors[i].localRotation = Quaternion.AngleAxis(doorDegrees[i] * open, doorAxes[i]);

        bool stow = state == LandingGear.GearState.LockedRetracted && open <= 0f;
        if (hidden != stow)
        {
            hidden = stow;
            foreach (Renderer r in legArt)
                if (r != null) r.forceRenderingOff = stow;
        }
        if (stow) return;
        swivel.localRotation = Quaternion.Slerp(Quaternion.identity, stowed, fold);
        Vector3 reach = brace.parent.InverseTransformPoint(transform.TransformPoint(braceTip)) - brace.localPosition;
        if (reach.sqrMagnitude < 1e-4f || braceLength < .01f) return;
        brace.localRotation = Quaternion.LookRotation(reach);
        brace.localScale = new Vector3(1f, 1f, reach.magnitude / braceLength); // it telescopes
    }
}
