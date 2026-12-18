using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;

namespace BoscaliSummer.Features.Airframes.Runtime;

// One gun the belly hoist can carry: its art, and the borrowed ship turret behind it that aims and fires.
internal sealed class MegaplaneBellyRig : MonoBehaviour
{
    [SerializeField] internal string Kind;
    [SerializeField] internal Transform Yaw, Pitch, ArtMuzzle, Elevation, Muzzle;
    [SerializeField] internal Transform Barrel; // slides back through the cradle on a shot; the laser has none
    [SerializeField] internal Renderer Bore;
    [SerializeField] internal Turret Turret;
    [SerializeField] internal Weapon Weapon;
}

// The folding hoist in the forward belly bay, carrying the Perun railgun or the Zarnitsa laser (the loadout's choice).
// Only the forward doors open; the aft bay stays shut around the machinery that feeds the gun. Every machine runs the
// same hoist, and the host decides when the gun goes down.
internal sealed class MegaplaneBellyGun : MonoBehaviour
{
    private const float DoorSwing = 154f, DoorRate = 1f / 2.2f, DoorsClear = .6f, HoistRate = 1f / 2.6f, HomeRate = 75f;
    // The hoist as it is drawn (belly_guns.py): three crossed pairs of arms between the ceiling and the platform.
    private const float Stages = 3f, Arm = 6.4f, Folded = .29667f, Drop = 9f;
    private const float RecoilTravel = .88f, RecoilIn = .09f, RecoilOut = 1.4f, BoreCooling = .7f, FlywheelSpeed = 1500f;
    private const float BurnTick = .2f;
    private const float SelectionRenewal = 1f, SelectionLease = 3f, AutoLinger = 10f;
    private const string ArmName = "Detail_BellyGun_Scissor_";
    private static readonly Color BoreHeat = new Color(1.6f, .26f, .05f);
    private static readonly Collider[] Burnt = new Collider[48];
    private static readonly HashSet<IDamageable> Seared = new();

    private readonly List<(Transform Leaf, Quaternion Shut, float Sign)> doors = new();
    private readonly List<(Transform Wheel, float Sign)> flywheels = new();
    private readonly List<Light> bayLights = new();
    private readonly Transform[] arms = new Transform[6];
    private readonly Vector3[] armRest = new Vector3[6];
    private Aircraft aircraft;
    private MegaplaneFireControl fireControl;
    private MegaplaneReactor reactor;
    private AeroPart carrierPart;
    private PowerSupply supply;
    private Transform elevator;
    private Vector3 elevatorRest, barrelRest, muzzleRest;
    private MegaplaneBellyRig[] rigs;
    private MegaplaneBellyRig fitted;
    private Laser laser;
    private UnitPart heldPart;
    private Collider heldHull;
    private MaterialPropertyBlock glow;
    private bool remoteWant, lastWant, sentSelection, gearNoticed;
    private float nextSelection, selectionExpires, autoUntil, nextBurn, boreShown;
    private Player remotePilot;
    private float shotAt = float.NegativeInfinity;

    internal BellyGunPhase Phase { get; private set; }
    internal float Door { get; private set; }
    internal float Lower { get; private set; }
    internal float Recoil { get; private set; }
    internal int Shots { get; private set; }
    internal Turret Turret => fitted != null ? fitted.Turret : null;
    internal Weapon Weapon => fitted != null ? fitted.Weapon : null;
    internal bool IsLaser => laser != null;
    internal bool Firing => laser != null && laser.beamRenderer.enabled;
    // Run dry, the laser waits for part of its bank: a beam on the recharge alone would only flicker.
    internal bool Drained { get; private set; }
    internal bool Live => Healthy && Phase == BellyGunPhase.Deployed;
    internal string Label => IsLaser ? "ZARNITSA" : "PERUN";
    // The railgun's next shot, or what is left in the laser's bank.
    internal float Charge => IsLaser ? supply.GetCharge() : Mathf.Clamp01((Time.time - shotAt) / MegaplaneGuns.RailInterval);
    internal bool Ready => Live && (IsLaser ? !Drained : Charge >= 1f && Station != null && Station.Ammo > 0);
    internal WeaponStation Station => Turret != null ? Turret.GetWeaponStation() : null;
    internal bool Selected => Station != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation == Station;
    internal bool RemoteSelected => aircraft != null && remotePilot != null && remotePilot == aircraft.Player && remotePilot.Aircraft == aircraft &&
        remotePilot.HQ != null && remotePilot.HQ == aircraft.NetworkHQ && aircraft.Owner != null &&
        aircraft.Owner == remotePilot.Owner && aircraft.Owner.IsAuthenticated && Time.unscaledTime < selectionExpires;
    internal Vector3 ArtAim => fitted != null ? transform.InverseTransformDirection(fitted.Pitch.forward) : Vector3.zero;
    internal Vector3 NativeAim => fitted != null ? transform.InverseTransformDirection(fitted.Elevation.forward) : Vector3.zero;
    internal float MuzzleError => fitted != null ? Vector3.Distance(fitted.ArtMuzzle.position, fitted.Muzzle.position) : -1f;
    internal bool Wanted => aircraft != null && aircraft.IsServer ? lastWant : remoteWant;
    internal uint UnitId => aircraft != null ? aircraft.persistentID.Id : 0;
    // The game destroys a turret whose section is shot away.
    private bool Healthy => Turret != null && aircraft != null && !aircraft.disabled && carrierPart != null &&
        carrierPart.hitPoints > 0f && !carrierPart.IsDetached();
    private float HomeError => Mathf.Max(Quaternion.Angle(fitted.Yaw.localRotation, Quaternion.identity),
        Quaternion.Angle(fitted.Pitch.localRotation, Quaternion.identity));

    internal string Status
    {
        get
        {
            if (aircraft.NetworkgearDeployed) return "GEAR LOCK";
            switch (Phase)
            {
                case BellyGunPhase.Opening: return "BAY OPENING";
                case BellyGunPhase.Lowering: return "LOWERING";
                case BellyGunPhase.Homing: return "CENTERING";
                case BellyGunPhase.Raising: return "RAISING";
                case BellyGunPhase.Closing: return "BAY CLOSING";
                case BellyGunPhase.Deployed:
                    if (Firing) return "FIRING";
                    if (Ready) return "READY";
                    return !IsLaser && (Station == null || Station.Ammo <= 0) ? "EMPTY" : "CHARGING";
                default: return "STOWED";
            }
        }
    }

    internal float Progress => Phase switch
    {
        BellyGunPhase.Opening => Door,
        BellyGunPhase.Lowering => Lower,
        BellyGunPhase.Homing => 1f - Mathf.Clamp01(HomeError / 180f),
        BellyGunPhase.Raising => 1f - Lower,
        BellyGunPhase.Closing => 1f - Door,
        BellyGunPhase.Deployed => Charge,
        _ => 1f,
    };

    private void Awake()
    {
        Find();
        MegaplaneNet.Register(this);
    }

    private void OnDestroy() => MegaplaneNet.Unregister(this);

    private void OnDisable() => Stow();

    // The loadout markers can fit a gun before this component wakes.
    private void Find()
    {
        if (aircraft != null) return;
        aircraft = GetComponent<Aircraft>();
        fireControl = GetComponent<MegaplaneFireControl>();
        reactor = GetComponent<MegaplaneReactor>();
        rigs = GetComponentsInChildren<MegaplaneBellyRig>(true);
        glow = new MaterialPropertyBlock();
        foreach (Transform node in GetComponentsInChildren<Transform>(true))
        {
            string name = node.name;
            if (name.StartsWith("FighterDoor_F_", StringComparison.Ordinal)) doors.Add((node, node.localRotation, name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f));
            else if (name.StartsWith(ArmName, StringComparison.Ordinal) && name.Length == ArmName.Length + 2)
            {
                int i = (name[ArmName.Length] - '0') * 2 + (name[ArmName.Length + 1] == 'B' ? 1 : 0);
                arms[i] = node;
                armRest[i] = node.localPosition;
            }
            else if (name == "BellyGun_Elevator") elevator = node;
            else if (name is "Int_BellyGun_Rotor_L" or "Int_BellyGun_Rotor_R") flywheels.Add((node, name.EndsWith("_L", StringComparison.Ordinal) ? 1f : -1f));
            else if (name == "Int_BellyGun_Hoist") LightBay(node, new Vector3(0f, -.4f, 12f));
            else if (name == "Int_BellyGun_Hall") LightBay(node, new Vector3(0f, -1.3f, -2f));
        }
        elevatorRest = elevator.localPosition;
        carrierPart = elevator.GetComponentInParent<AeroPart>(true);
        PoseHoist(0f);
    }

    // Work lamps under the ceiling of either bay, on while the doors stand open: without them the gun comes out of a black hole.
    private void LightBay(Transform ceiling, Vector3 at)
    {
        var lamp = new GameObject("BellyBayLamp").AddComponent<Light>();
        lamp.transform.SetParent(ceiling, false);
        lamp.transform.localPosition = at;
        lamp.transform.localRotation = Quaternion.LookRotation(Vector3.down);
        lamp.type = LightType.Spot;
        lamp.spotAngle = 160f;
        lamp.innerSpotAngle = 120f;
        lamp.range = 26f;
        lamp.color = new Color(1f, .93f, .82f);
        lamp.intensity = 24f;
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
        bayLights.Add(lamp);
    }

    // Null leaves the bay to the fighters or the cruise pallets.
    internal void Fit(string kind)
    {
        Find();
        MegaplaneBellyRig next = Array.Find(rigs, rig => rig.Kind == kind);
        if (next != fitted)
        {
            Stow();
            if (laser != null) FitBank(false);
            fitted = next;
            laser = next != null ? next.Weapon as Laser : null;
            if (laser != null) FitBank(true);
            if (next != null)
            {
                if (next.Barrel != null) barrelRest = next.Barrel.localPosition;
                muzzleRest = next.Muzzle.localPosition;
            }
        }
        enabled = next != null;
    }

    // The laser fires from the aircraft's own power supply, so the game's charge gauges show its bank.
    private void FitBank(bool fit)
    {
        supply = aircraft.GetPowerSupply();
        float sign = fit ? 1f : -1f;
        supply.ModifyCapacitance(sign * MegaplaneGuns.LaserBank);
        supply.maxPower += sign * MegaplaneGuns.LaserPower;
        supply.charge = supply.maxCharge + supply.extraCapacitance;
        // The link to the power supply is not kept when the template is cloned.
        if (fit) laser.AttachToUnit(aircraft);
        else
        {
            supply.RemoveUser();
            laser.powerSupply = null;
        }
    }

    private void FixedUpdate()
    {
        if (!IsLaser || aircraft.disabled) return;
        HoldBeam();
        Burn();
        if (supply.charge < MegaplaneGuns.LaserReserve) Drained = true;
        else if (supply.charge >= MegaplaneGuns.LaserRestart) Drained = false;
        float full = supply.maxCharge + supply.extraCapacitance;
        if (Firing || supply.charge >= full) return;
        float power = reactor != null ? reactor.AvailablePower : 1f;
        supply.charge = Mathf.Min(full, supply.charge + MegaplaneGuns.LaserBank / MegaplaneGuns.LaserRecharge * power * Time.fixedDeltaTime);
    }

    // The game's laser turns to another random part of its target every second and takes a second to get there: on a
    // fighter it mostly shines past. This one stays on the part nearest the pilot (an aircraft only falls with its pilot),
    // or the middle of anything else, until that has burned off, then takes the next.
    private void HoldBeam()
    {
        Unit target = laser.currentTarget;
        if (target == null || target is Missile) return;
        laser.lastBeamWander = Time.timeSinceLevelLoad;
        Vector3 middle = target.transform.position;
        Vector3 want = target is Aircraft jet && jet.pilots.Length > 0 && jet.pilots[0] != null ? jet.pilots[0].transform.position : middle;
        if (heldPart == null || heldPart.parentUnit != target || heldPart.IsDetached())
        {
            heldPart = null;
            float nearest = float.MaxValue;
            foreach (UnitPart part in target.partLookup)
            {
                if (part == null || part.IsDetached() || !part.TryGetComponent(out Collider hull)) continue;
                float distance = (hull.bounds.center - want).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                heldPart = part;
                heldHull = hull;
            }
        }
        laser.beamWanderTarget = laser.beamWanderSmoothed = heldPart != null ? heldHull.bounds.center - middle : Vector3.zero;
    }

    // The game's laser heats only the part under the spot. This beam is wide enough to burn everything around it, so the
    // host deals its damage here.
    private void Burn()
    {
        if (!aircraft.IsServer || !Firing || laser.fireTime < BurnTick || Time.time < nextBurn || laser.hitTransform == null || laser.hitEffectSpawn == null) return;
        nextBurn = Time.time + BurnTick;
        Vector3 spot = laser.hitEffectSpawn.transform.position;
        float heat = MegaplaneGuns.LaserHeat * BurnTick * laser.damageAtRange.Evaluate(Vector3.Distance(laser.transform.position, spot));
        int count = Physics.OverlapSphereNonAlloc(spot, MegaplaneGuns.BurnRadius, Burnt, ~(int)PhysicsLayers.ExclusionZonesMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (Burnt[i].TryGetComponent(out IDamageable part) && part.GetUnit() != aircraft && Seared.Add(part)) // a part can own several colliders
                part.TakeDamage(0f, 0f, 1f, heat, 0f, aircraft.persistentID);
        Seared.Clear();
    }

    // At once: the loadout hands the bay to something else, or the aircraft is going away.
    private void Stow()
    {
        if (elevator == null) return;
        Phase = BellyGunPhase.Stowed;
        Door = Lower = Recoil = 0f;
        lastWant = remoteWant = gearNoticed = false;
        shotAt = autoUntil = float.NegativeInfinity;
        PoseHoist(0f);
        PoseDoors();
        if (fitted == null) return;
        if (fitted.Turret != null) fitted.Turret.SetStowed(true);
        fitted.Yaw.localRotation = fitted.Pitch.localRotation = Quaternion.identity;
        if (fitted.Barrel != null) fitted.Barrel.localPosition = barrelRest;
        fitted.Muzzle.localPosition = muzzleRest;
        if (fitted.Bore != null) fitted.Bore.SetPropertyBlock(null);
        boreShown = 0f;
    }

    internal void RemoteWant(bool value) { if (aircraft != null && !aircraft.IsServer) remoteWant = value; }

    internal void SetRemoteSelection(Player pilot, bool selected)
    {
        remotePilot = selected ? pilot : null;
        selectionExpires = Time.unscaledTime + SelectionLease;
    }

    private void ReportSelection()
    {
        Player pilot = aircraft.Player;
        if (!aircraft.LocalSim || !aircraft.HasAuthority || !aircraft.persistentID.IsValid || pilot == null ||
            !pilot.IsLocalPlayer || pilot.Aircraft != aircraft || pilot.HQ == null || pilot.HQ != aircraft.NetworkHQ)
        {
            sentSelection = false;
            return;
        }
        bool selected = Healthy && Selected;
        if (selected == sentSelection && (!selected || Time.unscaledTime < nextSelection)) return;
        if (MegaplaneNet.Ask(aircraft, selected ? MegaplaneWire.SelectRailVerb : MegaplaneWire.DeselectRailVerb))
        {
            sentSelection = selected;
            nextSelection = Time.unscaledTime + SelectionRenewal;
        }
    }

    // Down while its pilot has it selected or its turret has a target, unless the radial menu holds it one way.
    private bool HostWants()
    {
        GrozaRailMode mode = fireControl != null ? fireControl.RailMode : GrozaRailMode.Auto;
        if (mode != GrozaRailMode.Auto) return mode == GrozaRailMode.Deploy;
        if (!RemoteSelected) remotePilot = null;
        if (remotePilot != null || aircraft.Player != null && aircraft.Player.IsLocalPlayer && Selected) return true;
        Unit target = Turret.GetTarget();
        if (target != null && !target.disabled && (Station == null || Station.Ammo > 0)) autoUntil = Time.time + AutoLinger;
        return Time.time < autoUntil;
    }

    private void Update()
    {
        bool want = Healthy && (aircraft.IsServer ? HostWants() : remoteWant);
        if (!aircraft.IsServer) ReportSelection();
        if (aircraft.NetworkgearDeployed)
        {
            want = false;
            if (!gearNoticed && fireControl != null && fireControl.RailMode == GrozaRailMode.Deploy && GameManager.IsLocalAircraft(aircraft))
            {
                gearNoticed = true;
                HudBus.Notice("sys", HudTone.Caution, Label + " STOWED — LANDING GEAR DOWN");
            }
        }
        else gearNoticed = false;
        if (aircraft.IsServer && want != lastWant)
        {
            lastWant = want;
            MegaplaneNet.Broadcast(UnitId, MegaplaneWire.RailgunIndex, (byte)(want ? 1 : 0));
        }

        float door = Door, lower = Lower;
        Step(want, Time.deltaTime);
        if (Turret != null && Turret.stowed == Live)
        {
            if (!Live) Turret.traverseAngle = Mathf.DeltaAngle(0f, Turret.traverseAngle); // it unwinds every full turn otherwise
            Turret.SetStowed(!Live);
        }
        if (lower != Lower) PoseHoist(Mathf.SmoothStep(0f, 1f, Lower));
        if (door != Door) PoseDoors();
    }

    // The hoist starts as soon as the leaves hang clear of the gun, and they close only over a gun that is back up.
    private void Step(bool want, float dt)
    {
        if (want)
        {
            Door = Mathf.MoveTowards(Door, 1f, DoorRate * dt);
            if (Door >= DoorsClear) Lower = Mathf.MoveTowards(Lower, 1f, HoistRate * dt);
            Phase = Lower >= 1f && Door >= 1f ? BellyGunPhase.Deployed : Lower > 0f ? BellyGunPhase.Lowering : BellyGunPhase.Opening;
        }
        else if (Lower > 0f)
        {
            bool home = HomeError < .35f && Recoil < .015f && (Turret == null || Vector3.Angle(NativeAim, Vector3.forward) < 1.5f);
            Phase = home ? BellyGunPhase.Raising : BellyGunPhase.Homing;
            if (home) Lower = Mathf.MoveTowards(Lower, 0f, HoistRate * dt);
        }
        else
        {
            Door = Mathf.MoveTowards(Door, 0f, DoorRate * dt);
            Phase = Door > 0f ? BellyGunPhase.Closing : BellyGunPhase.Stowed;
        }
    }

    private void PoseDoors()
    {
        float swing = Mathf.SmoothStep(0f, DoorSwing, Door);
        foreach ((Transform leaf, Quaternion shut, float sign) in doors)
            if (leaf != null && leaf.IsChildOf(transform)) leaf.localRotation = shut * Quaternion.AngleAxis(sign * swing, Vector3.forward);
        foreach (Light lamp in bayLights) if (lamp != null) lamp.enabled = Door > 0f;
    }

    private void PoseHoist(float lowered)
    {
        elevator.localPosition = elevatorRest + Vector3.down * (Drop * lowered);
        float height = Folded + Drop * lowered / Stages, tilt = Mathf.Asin(height / Arm) * Mathf.Rad2Deg;
        for (int i = 0; i < arms.Length; i++)
        {
            arms[i].localPosition = armRest[i] + Vector3.down * ((i / 2 + .5f) * (height - Folded));
            arms[i].localRotation = Quaternion.AngleAxis(i % 2 == 0 ? -tilt : tilt, Vector3.right);
        }
    }

    private void LateUpdate()
    {
        if (fitted.Weapon is Gun gun && gun.recoilEnergy > 0f)
        {
            gun.recoilEnergy = 0f;
            shotAt = Time.time;
            Shots++;
            if (!GameManager.IsHeadless) aircraft.ShakeAircraft(.5f, .25f);
        }
        float age = Time.time - shotAt;
        Recoil = Mathf.SmoothStep(0f, RecoilTravel, age < RecoilIn ? age / RecoilIn : 1f - Mathf.InverseLerp(RecoilIn, RecoilOut, age));
        if (Live)
        {
            Vector3 aim = NativeAim;
            float depression = -Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;
            fitted.Yaw.localRotation = Quaternion.AngleAxis(Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg, Vector3.up);
            fitted.Pitch.localRotation = Quaternion.AngleAxis(depression, Vector3.right);
            Recoil *= 1f - .7f * Mathf.Clamp01(depression / 90f); // pointing down, the breech has .3 m left under its ring
        }
        else
        {
            float step = HomeRate * Time.deltaTime;
            fitted.Yaw.localRotation = Quaternion.RotateTowards(fitted.Yaw.localRotation, Quaternion.identity, step);
            fitted.Pitch.localRotation = Quaternion.RotateTowards(fitted.Pitch.localRotation, Quaternion.identity, step);
        }
        if (fitted.Barrel != null) fitted.Barrel.localPosition = barrelRest + Vector3.back * Recoil;
        fitted.Muzzle.localPosition = muzzleRest + Vector3.back * Recoil;
        if (GameManager.IsHeadless) return;

        if (Lower > 0f)
            foreach ((Transform wheel, float sign) in flywheels) wheel.Rotate(0f, 0f, sign * FlywheelSpeed * Charge * Time.deltaTime);
        if (fitted.Bore == null) return;
        float heat = age < 8f * BoreCooling ? Mathf.Exp(-age / BoreCooling) : 0f;
        if (heat == boreShown) return;
        boreShown = heat;
        glow.SetColor(ShaderIds.EmissionColor, BoreHeat * heat);
        fitted.Bore.SetPropertyBlock(glow);
    }
}
