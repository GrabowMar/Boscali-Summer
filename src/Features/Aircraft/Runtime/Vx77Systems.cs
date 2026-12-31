using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Everything on the VX-77 that pushes or moves beyond what the game's parts do on their own: the shared drive to the two
/// pods, their vanes, the tail fan, the tilt stops, the belly gun's lift and the doors, fans and linkages that show it.</summary>
internal sealed class Vx77Systems : MonoBehaviour
{
    private const float HoverCommand = .18f; // the tilt controller's "straight up"

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart[] pods; // left, right
    [SerializeField] private AeroPart tail;
    [SerializeField] private Turbofan[] engines; // two per pod, left first
    [SerializeField] private JetNozzle[] nozzles;
    [SerializeField] private Transform[] vanes, fans; // six and two per pod, left first
    [SerializeField] private Transform[] liftDoors, liftSlats, noseDoors, damDoors;
    [SerializeField] private Transform[] links; // pairs that look at each other
    [SerializeField] private Transform liftFan, gunLift, gunTrain, gunElevation, chinYaw, chinPitch, tailYaw, tailPitch;
    [SerializeField] private Vector3 gunLiftRest;
    [SerializeField] private BayDoor[] bays;

    private readonly float[] aft = new float[2], podThrust = new float[2];
    private TiltWingController tilt;
    private Turret rail, chin, tailGun;
    private Gun railGun;
    private float centreAft, centreBelow, nextSlow, gunOut, damShut, liftOpen, noseOpen, spin, liftSpin;

    // What the displays show.
    internal float JointDeg => tilt != null ? tilt.GetAverageAngle() : 0f;
    internal float CommandDeg => aircraft != null ? Mathf.Lerp(Vx77Domain.TiltMinDeg, Vx77Domain.TiltMaxDeg, aircraft.GetInputs().customAxis1) : 0f;
    internal float PodThrust(int side) => podThrust[side] / (.5f * Vx77Domain.EngineCount * Vx77Domain.EngineThrustN);
    internal float TailFanDoors => liftOpen;
    internal float GunDrop => gunOut;
    internal float GatesShut => damShut;
    internal bool AnyBayOpen => bays != null && BaysOpen();

    internal int EnginesRunning()
    {
        int running = 0;
        foreach (Turbofan engine in engines)
            if (engine != null && !engine.part.IsDetached() && engine.currentThrust > 0f) running++;
        return running;
    }

    /// <summary>True once the belly gun is all the way down.</summary>
    internal bool GunOut => gunOut > .99f;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Turbofan[] turbofans, JetNozzle[] exits)
    {
        aircraft = owner;
        engines = turbofans;
        nozzles = exits;
        pods = new[] { parts["Pod_L"], parts["Pod_R"] };
        tail = parts["TailFan"];

        var vaneList = new List<Transform>(12);
        foreach (string side in new[] { "_L", "_R" })
            for (int i = 1; i <= 6; i++) vaneList.Add(nodes["Vane" + i + side]);
        vanes = vaneList.ToArray();
        fans = new[] { nodes["Fan_Up_L"], nodes["Fan_Low_L"], nodes["Fan_Up_R"], nodes["Fan_Low_R"] };
        liftDoors = new[] { nodes["LiftDoor_L"], nodes["LiftDoor_R"] };
        liftSlats = new Transform[6];
        for (int i = 0; i < liftSlats.Length; i++) liftSlats[i] = nodes["LiftSlat" + (i + 1)];
        noseDoors = new[] { nodes["GearDoor_Nose_Front_L"], nodes["GearDoor_Nose_Front_R"] };
        damDoors = new[] { nodes["DamDoor_L"], nodes["DamDoor_R"] };
        liftFan = nodes["LiftFan"];
        gunLift = nodes["Gun_Lift"];
        gunLiftRest = gunLift.localPosition;
        gunTrain = nodes["Gun_Train"];
        gunElevation = nodes["Gun_Elev"];
        chinYaw = nodes["Chin_Yaw"];
        chinPitch = nodes["Chin_Pitch"];
        tailYaw = nodes["Tail_Yaw"];
        tailPitch = nodes["Tail_Pitch"];

        var pairs = new List<Transform>(16);
        void Link(string one, string other)
        {
            Vector3 at = nodes[one].position, to = nodes[other].position;
            pairs.Add(Vx77Template.Aim(nodes[one], to));
            pairs.Add(Vx77Template.Aim(nodes[other], at));
        }
        for (int i = 1; i <= 4; i++) Link("GunLink" + i, "GunLinkRod" + i);
        foreach (string side in new[] { "_L", "_R" })
            for (int i = 1; i <= 2; i++) Link("LiftJack" + i + side, "LiftJackRod" + i + side);
        links = pairs.ToArray();
    }

    internal void BindBays(BayDoor[] doors) => bays = doors;

    private void Start()
    {
        tilt = GetComponent<TiltWingController>();
        // The pods start where the speed wants them: straight up on the ground, not swinging up from 20 degrees aft.
        float speed = aircraft.rb != null ? aircraft.rb.linearVelocity.magnitude : 0f;
        float command = Mathf.Lerp(HoverCommand, 1f, tilt.tiltAtSpeed.Evaluate(speed));
        tilt.tiltCorrectionPosition = aircraft.GetInputs().customAxis1 = command;
        foreach (TiltWingController.RotatorInput joint in tilt.rotatingJoints)
        {
            // The game takes the pod to stand at this angle already, so turn the pod too: else it stays upright for good after an air start.
            joint.currentAngle = Mathf.Lerp(Vx77Domain.TiltMinDeg, Vx77Domain.TiltMaxDeg, command);
            Quaternion before = joint.anchor.rotation;
            joint.anchor.localEulerAngles = new Vector3(0f, 0f, joint.currentAngle);
            Transform pod = joint.part.transform;
            Quaternion turn = joint.anchor.rotation * Quaternion.Inverse(before);
            pod.SetPositionAndRotation(joint.anchor.position + turn * (pod.position - joint.anchor.position), turn * pod.rotation);
        }
    }

    private bool BaysOpen()
    {
        foreach (BayDoor door in bays)
            if (door != null && door.openAmount > .05f) return true;
        return false;
    }

    private void FixedUpdate()
    {
        if (aircraft == null || tilt == null) return;
        ControlInputs inputs = aircraft.GetInputs();
        if (aircraft.IsAutoHoverEnabled())
            inputs.customAxis1 = tilt.tiltCorrectionPosition = Vx77Domain.HoverBrakeStopT(Vector3.Dot(aircraft.rb.linearVelocity, aircraft.transform.forward));
        float floor = BaysOpen() ? Vx77Domain.BaysOpenStopT : Vx77Domain.AftStopT;
        float ceiling = Vx77Domain.HoldsPodsUpright(aircraft.radarAlt, aircraft.speed, aircraft.gearDeployed)
            ? Mathf.Max(floor, Vx77Domain.UprightStopT) : 1f;
        inputs.customAxis1 = Mathf.Clamp(inputs.customAxis1, floor, ceiling);
        tilt.tiltCorrectionPosition = Mathf.Clamp(tilt.tiltCorrectionPosition, floor, ceiling);
        if (!aircraft.LocalSim) return;

        // One cross-shaft: whatever the live engines give is shared between the pods that are still there.
        float total = 0f, rpm = 0f, spool = 0f;
        foreach (Turbofan engine in engines)
        {
            if (engine == null || engine.part.IsDetached()) continue;
            total += engine.currentThrust;
            rpm += engine.GetRPMRatio() / engines.Length;
            spool += engine.spoolRatio / engines.Length;
        }
        float joint = tilt.GetAverageAngle(), vertical = Vx77Domain.Verticality(joint);
        Vx77Domain.MixPods(total, inputs.roll, vertical, out float left, out float right);
        Vx77Domain.VaneAngles(inputs.pitch, inputs.yaw, vertical, out aft[0], out aft[1]);
        for (int side = 0; side < 2; side++)
        {
            podThrust[side] = 0f;
            if (pods[side].IsDetached()) continue;
            podThrust[side] = side == 0 ? left : right;
            nozzles[side].thrustTransform.localRotation = Quaternion.Euler(-aft[side], 0f, 0f);
            nozzles[side].Thrust(side == 0 ? left : right, rpm, spool, inputs.throttle, false);
        }

        if (tail.IsDetached()) return;
        float lift = Vx77Domain.TailFanThrust(joint, left + right, centreAft, centreBelow, inputs.pitch * vertical, tail.hitPoints < 40f ? .5f : 1f);
        if (lift > 0f) tail.rb.AddForceAtPosition(aircraft.transform.up * lift, tail.transform.position);
    }

    private void Update()
    {
        if (aircraft == null || tilt == null) return;
        if (Time.time >= nextSlow) Slow();
        float dt = Time.deltaTime, joint = tilt.GetAverageAngle();
        LandingGear.GearState gear = aircraft.gearState;
        bool down = gear == LandingGear.GearState.LockedExtended || gear == LandingGear.GearState.Uninitialized;

        noseOpen = Mathf.MoveTowards(noseOpen, gear == LandingGear.GearState.Extending || gear == LandingGear.GearState.Retracting ? 1f : 0f, dt);
        noseDoors[0].localRotation = Quaternion.AngleAxis(-85f * noseOpen, Vector3.forward);
        noseDoors[1].localRotation = Quaternion.AngleAxis(85f * noseOpen, Vector3.forward);

        // The channel gates shut for a take-off or landing; the gun drops only with the wheels up and the gates open.
        damShut = Mathf.MoveTowards(damShut, down && joint < 30f ? 1f : 0f, dt / 1.5f);
        damDoors[0].localRotation = Quaternion.Euler(0f, -90f * damShut, 0f);
        damDoors[1].localRotation = Quaternion.Euler(0f, 90f * damShut, 0f);
        gunOut = Mathf.MoveTowards(gunOut, gear == LandingGear.GearState.LockedRetracted && damShut < .01f ? 1f : 0f, dt / 3f);
        gunLift.localPosition = gunLiftRest + Vector3.down * (Vx77Domain.GunDropM * gunOut);
        if (rail != null)
        {
            rail.SetStowed(gunOut < .99f);
            float depression = Mathf.DeltaAngle(0f, rail.elevationTransform.localEulerAngles.x);
            rail.traverseRange = depression > Vx77Domain.RailNarrowBelowDeg ? Vx77Domain.RailNarrowArcDeg : Vx77Domain.RailArcDeg;
        }
        Follow(rail, gunTrain, gunElevation, gunOut);
        Follow(chin, chinYaw, chinPitch, 1f);
        Follow(tailGun, tailYaw, tailPitch, 1f, -1f); // it looks aft, so up and down change places

        // The tail fan opens as the pods come up.
        liftOpen = Mathf.MoveTowards(liftOpen, aircraft.Ignition && joint < Vx77Domain.TailFanStopDeg ? 1f : 0f, dt / 2f);
        liftDoors[0].localRotation = Quaternion.Euler(0f, 0f, 82f * liftOpen);
        liftDoors[1].localRotation = Quaternion.Euler(0f, 0f, -82f * liftOpen);
        ControlInputs inputs = aircraft.GetInputs();
        Quaternion slat = Quaternion.Euler(liftOpen * (90f + 20f * Mathf.Clamp(inputs.pitch, -1f, 1f)), 0f, 0f);
        foreach (Transform s in liftSlats) s.localRotation = slat;
        liftSpin = Mathf.Repeat(liftSpin + 1600f * liftOpen * dt, 360f);
        liftFan.localRotation = Quaternion.Euler(0f, liftSpin, 0f);

        for (int i = 0; i < links.Length; i += 2)
        {
            links[i].LookAt(links[i + 1], aircraft.transform.up);
            links[i + 1].LookAt(links[i], aircraft.transform.up);
        }
        for (int i = 0; i < vanes.Length; i++) vanes[i].localRotation = Quaternion.Euler(-aft[i / 6], 0f, 0f);
        float turning = 0f;
        foreach (Turbofan engine in engines)
            if (engine != null) turning = Mathf.Max(turning, engine.GetRPMRatio());
        spin = Mathf.Repeat(spin + 1800f * turning * dt, 360f);
        foreach (Transform fan in fans) fan.localRotation = Quaternion.Euler(0f, 0f, spin);
    }

    internal static void Follow(Turret turret, Transform yaw, Transform pitch, float share, float sense = 1f)
    {
        if (turret == null) return;
        float turn = Mathf.DeltaAngle(0f, turret.transform.localEulerAngles.y);
        float raise = turret.elevationTransform != null ? Mathf.DeltaAngle(0f, turret.elevationTransform.localEulerAngles.x) : 0f;
        yaw.localRotation = Quaternion.Euler(0f, turn * share, 0f);
        pitch.localRotation = Quaternion.Euler(raise * share * sense, 0f, 0f);
    }

    // Twice a second: the centre of gravity for the tail fan, the guns once they exist, and the railgun's rate on the engines left.
    private void Slow()
    {
        nextSlow = Time.time + .5f;
        Vector3 centre = aircraft.transform.InverseTransformPoint(aircraft.simplePhysics ? aircraft.rb.worldCenterOfMass : aircraft.GetCenterOfMass());
        centreAft = -centre.z;
        centreBelow = -centre.y;
        if (aircraft.weaponStations != null && (rail == null || chin == null || tailGun == null))
            foreach (WeaponStation station in aircraft.weaponStations)
            {
                if (station == null || !station.HasTurret()) continue;
                if (station.WeaponInfo == Vx77Weapons.RailInfo)
                {
                    rail = station.GetTurret();
                    foreach (Weapon weapon in station.Weapons)
                        if (weapon is Gun gun) railGun = gun;
                }
                else if (station.WeaponInfo == Vx77Weapons.ChinInfo) chin = station.GetTurret();
                else if (station.WeaponInfo == Vx77Weapons.TailInfo) tailGun = station.GetTurret();
            }
        if (railGun == null) return;
        railGun.fireInterval = Vx77Domain.RailInterval(EnginesRunning());
        railGun.fireRate = 60f / railGun.fireInterval;
    }
}
