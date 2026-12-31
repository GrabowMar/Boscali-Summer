using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What steers and moves on the UH-14 beyond the game's own parts: the push of the tail rotor, the rotor head with its jacks and
/// links, the skids on their dampers, doors, guns that fold away, the turret under the chin and the needles on the dash.</summary>
internal sealed class Uh14Systems : MonoBehaviour, ICockpitGlassFeed
{
    private const float BuiltPitchDeg = 8f; // the blades are modelled at this pitch
    private const float DashTiltDeg = 12f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private RotorShaft shown;
    [SerializeField] private RotorShaft[] shafts;
    [SerializeField] private float builtCollectiveMin;
    [SerializeField] private AeroPart deck, mast, boom, fin, tailHub;
    [SerializeField] private Transform swashLower, swashUpper, rotorHead, tailRotor;
    [SerializeField] private Vector3 swashLowerRest, swashUpperRest;
    [SerializeField] private Transform[] cuffs;
    [SerializeField] private Quaternion[] cuffRest;
    [SerializeField] private Renderer rotorBlur, tailBlur;
    [SerializeField] private Renderer[] tailBlades;
    [SerializeField] private Transform[] links; // pairs that look at each other
    [SerializeField] private LandingGear[] gear; // front left, front right, rear left, rear right
    [SerializeField] private Vector3[] shoeRest;
    [SerializeField] private Transform[] skids, doors, crewDoors, cowls, stabilizers; // left, right
    [SerializeField] private Vector3[] doorRest;
    [SerializeField] private Transform[] gunArms, gunYaws, gunPitches, gunMounts;
    [SerializeField] private Renderer[] gunArt, outriggerArt;
    [SerializeField] private Transform[] storePoints; // where pods and rails hang
    [SerializeField] private Transform flirYaw, flirPitch;
    [SerializeField] private Transform[] cyclics, collectives, pedals;
    [SerializeField] private Transform[] needles;
    [SerializeField] private float[] needleRest;
    [SerializeField] private DialKind[] needleKind;

    private Transform sight;
    private readonly Turret[] guns = new Turret[2];
    private readonly float[] squeeze = new float[2];
    private float nextSlow, open = 1f, gunOut, crewOpen, cowlOpen, tailSpin, temp;
    private bool gunsFitted, storesFitted, started;

    /// <summary>1 with the big doors all the way back, 0 when they are shut.</summary>
    internal float Doors => open;
    internal bool GunsOut => gunsFitted && gunOut > .98f;
    internal float RotorRatio => shown != null && !shown.detached ? shown.GetRPMRatio() : 0f;
    internal float Torque => aircraft.Ignition ? Mathf.Clamp01(aircraft.GetInputs().throttle) * RotorRatio : 0f;
    internal float Temp => temp;

    internal void Bind(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes,
        RotorShaft[] rotors, LandingGear[] legs)
    {
        aircraft = owner;
        shafts = rotors;
        shown = rotors[0];
        builtCollectiveMin = shown.collectiveMin;
        gear = legs;
        deck = parts["Fuselage_Engine"];
        mast = parts["Rotor_Mast"];
        boom = parts["Tailboom"];
        fin = parts["Fin"];
        tailHub = parts["TailRotorHub"];

        rotorHead = nodes["Rotor_Shaft"];
        swashLower = nodes["Swash_Lower"];
        swashUpper = nodes["Swash_Upper"];
        swashLowerRest = swashLower.localPosition;
        swashUpperRest = swashUpper.localPosition;
        cuffs = new[] { nodes["Cuff_0"], nodes["Cuff_1"], nodes["Cuff_2"] };
        cuffRest = System.Array.ConvertAll(cuffs, c => c.localRotation);
        rotorBlur = nodes["RotorBlur"].GetComponent<Renderer>();
        tailRotor = nodes["TailRotorHub"];
        tailBlur = nodes["TailRotorBlur"].GetComponent<Renderer>();
        tailBlades = new[] { nodes["TailRotorBlades"].GetComponent<Renderer>() };
        rotorBlur.enabled = tailBlur.enabled = false;

        Transform[] Pair(string name) => new[] { nodes[name + "_L"], nodes[name + "_R"] };
        skids = Pair("Skid");
        doors = Pair("Door");
        crewDoors = Pair("CrewDoor");
        cowls = Pair("CowlDoor");
        stabilizers = Pair("Stabilizer");
        gunArms = Pair("DoorGun_Arm");
        gunYaws = Pair("DoorGun_Yaw");
        gunPitches = Pair("DoorGun_Pitch");
        doorRest = System.Array.ConvertAll(doors, d => d.localPosition);
        shoeRest = System.Array.ConvertAll(gear, g => g.unsprung.transform.localPosition);
        flirYaw = nodes["Flir_Yaw"];
        flirPitch = nodes["Flir_Pitch"];
        cyclics = new[] { nodes["Cyclic_1"], nodes["Cyclic_2"] };
        collectives = new[] { nodes["Collective_1"], nodes["Collective_2"] };
        pedals = new[] { nodes["Pedal_PL"], nodes["Pedal_PR"], nodes["Pedal_CL"], nodes["Pedal_CR"] };
        storePoints = new[] { nodes["Hardpoint_Pod_L"], nodes["Hardpoint_Pod_R"], nodes["Hardpoint_ATGM_L"], nodes["Hardpoint_ATGM_R"] };

        var art = new List<Renderer>();
        foreach (Transform arm in gunArms) art.AddRange(arm.GetComponentsInChildren<Renderer>(true));
        gunArt = art.ToArray();
        art.Clear();
        foreach (Transform arm in Pair("Outrigger")) art.AddRange(arm.GetComponentsInChildren<Renderer>(true));
        outriggerArt = art.ToArray();

        // The jacks under the rotor and the dampers of the skids: barrel and rod look at each other.
        var pairs = new List<Transform>(14);
        void Link(string one, string other)
        {
            Vector3 at = nodes[one].position, to = nodes[other].position;
            pairs.Add(Vx77Template.Aim(nodes[one], to));
            pairs.Add(Vx77Template.Aim(nodes[other], at));
        }
        for (int i = 1; i <= 3; i++) Link("SwashServo_" + i, "SwashRod_" + i);
        foreach (string end in new[] { "F_L", "F_R", "A_L", "A_R" }) Link("SkidOleo_" + end, "SkidRod_" + end);
        links = pairs.ToArray();

        // Needles as they are modelled: where each of them points, in degrees from the top.
        (string node, DialKind kind, float rest)[] dials =
        {
            ("Needle_Speed", DialKind.Speed, -120f), ("Needle_Speed_2", DialKind.Speed, -120f),
            ("Needle_Height", DialKind.Height, 0f), ("Needle_Height_2", DialKind.Height, 0f),
        };
        needles = System.Array.ConvertAll(dials, d => nodes[d.node]);
        needleKind = System.Array.ConvertAll(dials, d => d.kind);
        needleRest = System.Array.ConvertAll(dials, d => d.rest);
    }

    /// <summary>What only the Heron has, for the shared displays.</summary>
    public void Feed(GlassData d)
    {
        float rotor = RotorRatio, torque = Torque;
        bool turning = aircraft.Ignition && !mast.IsDetached();
        GlassLevel slow = turning && aircraft.radarAlt > 2f && rotor < .88f ? GlassLevel.Warning : GlassLevel.None;
        d.Row("ROTOR", rotor * 100f, "%", 0, slow, Mathf.Clamp01(rotor / 1.1f));
        d.Row("TORQUE", torque * 100f, "%", 0, torque > .95f ? GlassLevel.Caution : GlassLevel.None, torque);
        d.Row("TURBINE", temp, "°C", 0, temp > 830f ? GlassLevel.Caution : GlassLevel.None, Mathf.Clamp01(temp / 900f));
        bool tail = !boom.IsDetached() && !fin.IsDetached() && !tailHub.IsDetached();
        d.Row("TAIL ROTOR", tail ? "READY" : "LOST", tail ? GlassLevel.Normal : GlassLevel.Warning);
        d.Row("DOORS", open > .98f ? "OPEN" : open < .02f ? "SHUT" : "MOVING", open > .02f && open < .98f ? GlassLevel.Caution : GlassLevel.None);
        if (gunsFitted) d.Row("DOOR GUNS", gunOut > .98f ? "READY" : gunOut < .02f ? "STOWED" : "MOVING",
            gunOut > .98f ? GlassLevel.Normal : gunOut < .02f ? GlassLevel.None : GlassLevel.Caution);
        d.Row("HOVER HOLD", aircraft.IsAutoHoverEnabled() ? "ON" : "OFF", aircraft.IsAutoHoverEnabled() ? GlassLevel.Normal : GlassLevel.None);
        if (slow != GlassLevel.None) d.Alert(GlassLevel.Warning, "ROTOR SLOW");
        if (!tail) d.Alert(GlassLevel.Warning, "TAIL ROTOR LOST");
    }

    internal void BindGuns(Transform left, Transform right) => gunMounts = new[] { left, right };

    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled || !aircraft.LocalSim || aircraft.rb == null) return;
        ControlInputs inputs = aircraft.GetInputs();
        // Skids do not roll.
        if (aircraft.radarAlt < 1f) inputs.brake = 1f;

        float ratio = RotorRatio;
        if (aircraft.Ignition)
            foreach (RotorShaft shaft in shafts) shaft.collectiveMin = Uh14Domain.DroopCollectiveMin(builtCollectiveMin, shaft.GetRPMRatio());
        bool tail = !boom.IsDetached() && !fin.IsDetached() && !tailHub.IsDetached();
        if (tail)
        {
            // To port at the tail turns the nose to starboard: a positive yaw.
            float push = Uh14Domain.TailRotorThrust(inputs.yaw, ratio, tailHub.hitPoints < 40f ? .5f : 1f);
            aircraft.rb.AddTorque(aircraft.transform.up * (push * Uh14Domain.TailArmM), ForceMode.Force);
        }
        else if (!mast.IsDetached() && ratio > .05f)
        {
            float torque = Uh14Domain.LostTailTorque(Uh14Domain.GearboxPowerW * Torque, ratio);
            aircraft.rb.AddTorque(aircraft.transform.up * torque, ForceMode.Force);
        }
    }

    private void Update()
    {
        if (aircraft == null) return;
        if (Time.time >= nextSlow) Slow();
        float dt = Time.deltaTime, ratio = RotorRatio;
        ControlInputs inputs = aircraft.GetInputs();
        temp = Mathf.MoveTowards(temp, aircraft.Ignition ? 520f + 330f * Mathf.Clamp01(inputs.throttle) : 20f, 90f * dt);
        MoveDoors(dt, ratio);
        Rotor(inputs, ratio, dt);
        Skids();
        Controls(inputs, dt);
    }

    // First the door, then the gun; to shut it, the other way round.
    private void MoveDoors(float dt, float ratio)
    {
        bool parkedCold = !aircraft.Ignition && ratio < .05f && aircraft.radarAlt < 2f;
        bool wanted = Uh14Domain.DoorsWanted(aircraft.speed, gunsFitted, gunOut < .02f, false);
        bool gunsWanted = gunsFitted && Uh14Domain.DoorsWanted(aircraft.speed, false, true, false);
        open = Mathf.MoveTowards(open, wanted ? 1f : 0f, dt / Uh14Domain.DoorSeconds);
        gunOut = Mathf.MoveTowards(gunOut, gunsWanted && open > .97f ? 1f : 0f, dt / Uh14Domain.GunSeconds);
        crewOpen = Mathf.MoveTowards(crewOpen, parkedCold ? 1f : 0f, dt / 2f);
        cowlOpen = Mathf.MoveTowards(cowlOpen, parkedCold && deck.hitPoints < 70f ? 1f : 0f, dt / 3f); // the mechanics are at it
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            if (doors[i] != null) doors[i].localPosition = doorRest[i] + Vector3.forward * (Uh14Domain.DoorSlideM * (1f - Mathf.SmoothStep(0f, 1f, open)));
            if (crewDoors[i] != null) crewDoors[i].localRotation = Quaternion.Euler(0f, -side * Uh14Domain.CrewDoorDeg * Mathf.SmoothStep(0f, 1f, crewOpen), 0f);
            if (cowls[i] != null) cowls[i].localRotation = Quaternion.Euler(0f, 0f, side * Uh14Domain.CowlDoorDeg * Mathf.SmoothStep(0f, 1f, cowlOpen));
            if (gunArms[i] == null || !gunsFitted) continue;
            float stow = 1f - Mathf.SmoothStep(0f, 1f, gunOut);
            gunArms[i].localRotation = Quaternion.Euler(0f, side * Uh14Domain.GunStowDeg * stow, 0f);
            Vector3 rightOfGun = new Vector3(0f, 0f, -side); // the gun looks out sideways
            float turn = 0f, raise = 0f;
            if (guns[i] != null)
            {
                guns[i].SetStowed(gunOut < .98f);
                turn = Mathf.DeltaAngle(0f, guns[i].transform.localEulerAngles.y);
                if (guns[i].elevationTransform != null) raise = Mathf.DeltaAngle(0f, guns[i].elevationTransform.localEulerAngles.x);
            }
            gunYaws[i].localRotation = Quaternion.Euler(0f, turn * gunOut, 0f);
            gunPitches[i].localRotation = Quaternion.AngleAxis(raise * gunOut - Uh14Domain.GunStowRaiseDeg * stow, rightOfGun);
        }
    }

    // The plates follow stick and collective, and with them the pitch of every blade.
    private void Rotor(ControlInputs inputs, float ratio, float dt)
    {
        if (!mast.IsDetached() && rotorHead != null)
        {
            float collective = Mathf.Clamp01(inputs.throttle);
            Quaternion tilt = Quaternion.Euler(6f * Mathf.Clamp(inputs.pitch, -1f, 1f), 0f, -5f * Mathf.Clamp(inputs.roll, -1f, 1f));
            Vector3 lift = Vector3.up * (.11f * (collective - .5f));
            swashLower.localPosition = swashLowerRest + lift;
            swashLower.localRotation = tilt;
            Transform frame = swashLower.parent;
            swashUpper.localPosition = swashUpperRest + lift;
            swashUpper.rotation = frame.rotation * tilt * (Quaternion.Inverse(frame.rotation) * rotorHead.rotation);
            for (int i = 0; i < cuffs.Length; i++)
            {
                if (cuffs[i] == null) continue;
                // Where this blade stands now decides what the tilted plate asks of it, a quarter turn ahead.
                Vector3 out_ = frame.InverseTransformDirection(rotorHead.TransformDirection(cuffRest[i] * Vector3.back));
                float cyclic = -5f * Mathf.Clamp(inputs.pitch, -1f, 1f) * out_.x + 4f * Mathf.Clamp(inputs.roll, -1f, 1f) * out_.z;
                cuffs[i].localRotation = cuffRest[i] * Quaternion.Euler(0f, 0f, Mathf.Lerp(2f, 14f, collective) + cyclic - BuiltPitchDeg);
            }
        }
        if (rotorBlur != null) rotorBlur.enabled = ratio > .45f && !mast.IsDetached() && !shown.detached;

        if (tailRotor == null) return;
        tailSpin = Mathf.Repeat(tailSpin + Uh14Domain.TailRotorRpm * 6f * ratio * dt, 360f);
        tailRotor.localRotation = Quaternion.Euler(tailSpin, 0f, 0f);
        bool blurred = ratio > .35f && !tailHub.IsDetached();
        if (tailBlur != null) tailBlur.enabled = blurred;
        foreach (Renderer blade in tailBlades)
            if (blade != null) blade.enabled = !blurred;
    }

    private void Skids()
    {
        for (int i = 0; i < 2; i++)
        {
            if (skids[i] == null) continue;
            float give = 0f;
            for (int k = i; k < 4; k += 2)
                if (gear[k] != null && gear[k].unsprung != null) give += .5f * (gear[k].unsprung.transform.localPosition.y - shoeRest[k].y);
            squeeze[i] = Mathf.Lerp(squeeze[i], give, 1f - Mathf.Exp(-18f * Time.deltaTime));
            skids[i].localRotation = Quaternion.Euler(0f, 0f, (i == 0 ? -1f : 1f) * Uh14Domain.SkidLegDeg(squeeze[i]));
        }
        for (int i = 0; i < links.Length; i += 2)
        {
            if (links[i] == null || links[i + 1] == null) continue;
            links[i].LookAt(links[i + 1], aircraft.transform.up);
            links[i + 1].LookAt(links[i], aircraft.transform.up);
        }
    }

    private void Controls(ControlInputs inputs, float dt)
    {
        float pitch = Mathf.Clamp(inputs.pitch, -1f, 1f), roll = Mathf.Clamp(inputs.roll, -1f, 1f), yaw = Mathf.Clamp(inputs.yaw, -1f, 1f);
        Quaternion stick = Quaternion.Euler(9f * pitch, 0f, -9f * roll);
        foreach (Transform t in cyclics) t.localRotation = stick;
        Quaternion lever = Quaternion.Euler(-14f * (Mathf.Clamp01(inputs.throttle) - .5f), 0f, 0f);
        foreach (Transform t in collectives) t.localRotation = lever;
        for (int i = 0; i < pedals.Length; i++) pedals[i].localRotation = Quaternion.Euler((i % 2 == 0 ? 1f : -1f) * 13f * yaw, 0f, 0f);
        foreach (Transform t in stabilizers)
            if (t != null) t.localRotation = Quaternion.Euler(-Uh14Domain.StabilizerDeg(pitch), 0f, 0f); // nose down: trailing edge down

        Vector3 face = Quaternion.Euler(DashTiltDeg, 0f, 0f) * Vector3.back; // out of the dash, towards the pilots
        for (int i = 0; i < needles.Length; i++)
        {
            float value = needleKind[i] == DialKind.Speed ? aircraft.speed * 1.9438f : Mathf.Max(0f, aircraft.GlobalPosition().y) * 3.2808f;
            Quaternion want = Quaternion.AngleAxis(Uh14Domain.Angle(needleKind[i], value) - needleRest[i], face);
            needles[i].localRotation = Quaternion.Slerp(needles[i].localRotation, want, 1f - Mathf.Exp(-6f * dt));
        }

        // The turret looks where the game's sight camera looks.
        if (sight != null && flirYaw != null)
        {
            Vector3 look = flirYaw.parent.InverseTransformDirection(sight.forward);
            float turn = Mathf.Clamp(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, -90f, 90f);
            float down = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg, -20f, 45f);
            flirYaw.localRotation = Quaternion.RotateTowards(flirYaw.localRotation, Quaternion.Euler(0f, turn, 0f), 120f * dt);
            flirPitch.localRotation = Quaternion.RotateTowards(flirPitch.localRotation, Quaternion.Euler(down, 0f, 0f), 120f * dt);
        }
    }

    // Twice a second: what hangs where, and whose guns these are.
    private void Slow()
    {
        nextSlow = Time.time + .5f;
        if (sight == null)
        {
            TargetCam camera = GetComponentInChildren<TargetCam>(true);
            if (camera != null) sight = camera.transform;
        }
        bool found = false;
        for (int i = 0; i < 2; i++)
        {
            if (guns[i] == null && gunMounts != null && gunMounts[i] != null) guns[i] = gunMounts[i].GetComponentInChildren<Turret>(true);
            found |= guns[i] != null;
        }
        bool stores = false;
        foreach (Transform point in storePoints) stores |= point != null && point.childCount > 0;
        if (started && found == gunsFitted && stores == storesFitted) return;
        started = true;
        gunsFitted = found;
        storesFitted = stores;
        Show();
    }

    private void Show()
    {
        foreach (Renderer r in gunArt)
            if (r != null) r.enabled = gunsFitted;
        foreach (Renderer r in outriggerArt)
            if (r != null) r.enabled = storesFitted;
    }
}
