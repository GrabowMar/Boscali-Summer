using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class MegaplaneRailgun : MonoBehaviour
{
    private const float DoorPercent = 100f, DoorSwing = 154f, DoorRate = 40f, ElevatorRate = 1f / 5f, HomeRate = 30f;
    private const float Drop = 9.756f, RecoilTravel = .88f, RecoilIn = .09f, RecoilOut = 1.4f, FlashSeconds = .5f;
    private const float SelectionRenewal = 1f, SelectionLease = 3f;
    private static readonly Color ArcTint = new Color(.13f, .54f, 1f);

    [SerializeField] private Transform elevator, yaw, pitch, artMuzzle, elevation, nativeMuzzle;
    [SerializeField] private Turret turret;
    [SerializeField] private Gun gun;
    [SerializeField] private Vector3 restLocal, deployedLocal;

    private Quaternion yawRest, pitchRest;
    private Vector3 pitchOrigin, muzzleOrigin, nativeRest;
    private bool remoteWant, lastWant;
    private bool sentSelection;
    private float nextSelection, selectionExpires;
    private Player remotePilot;
    private readonly List<(Transform Door, Quaternion BaseRotation, float Sign, bool Front)> doors = new();
    private Aircraft aircraft;
    private MegaplaneFireControl fireControl;
    private AeroPart carrierPart;
    private MeshRenderer coil;
    private MaterialPropertyBlock glow;
    private Light dischargeLight;
    private int glowSlot = -1;
    private float glowStrength = -1f;
    private float shotAt = float.NegativeInfinity;
    private bool gearStowNotified;

    internal RailgunPhase Phase { get; private set; }
    internal float Door { get; private set; }
    internal float Lower { get; private set; }
    internal float Recoil { get; private set; }
    internal int Shots { get; private set; }
    internal float Charge => Mathf.Clamp01((Time.time - shotAt) / MegaplaneGuns.RailInterval);
    internal float CycleProgress => Phase switch
    {
        RailgunPhase.Opening => Door / DoorPercent,
        RailgunPhase.Lowering => Lower,
        RailgunPhase.Homing => 1f - Mathf.Clamp01(HomeError / 150f),
        RailgunPhase.Raising => 1f - Lower,
        RailgunPhase.Closing => 1f - Door / DoorPercent,
        _ => 1f,
    };
    internal bool Live => Healthy && Phase == RailgunPhase.Deployed;
    internal bool Selected => turret != null && aircraft.weaponManager != null && turret.GetWeaponStation() != null &&
        aircraft.weaponManager.currentWeaponStation == turret.GetWeaponStation();
    internal bool RemoteSelected => aircraft != null && remotePilot != null && remotePilot == aircraft.Player && remotePilot.Aircraft == aircraft &&
        remotePilot.HQ != null && remotePilot.HQ == aircraft.NetworkHQ && aircraft.Owner != null &&
        aircraft.Owner == remotePilot.Owner && aircraft.Owner.IsAuthenticated && Time.unscaledTime < selectionExpires;
    internal Turret Turret => turret;
    internal Vector3 ArtAim => pitch != null ? transform.InverseTransformDirection(pitch.forward) : Vector3.zero;
    internal Vector3 NativeAim => elevation != null ? transform.InverseTransformDirection(elevation.forward) : Vector3.zero;
    internal Vector3 MuzzleLocal => pitch != null ? transform.InverseTransformPoint(pitch.position) : Vector3.zero;
    internal float MuzzleError => artMuzzle != null && nativeMuzzle != null ? Vector3.Distance(artMuzzle.position, nativeMuzzle.position) : -1f;
    internal float MuzzleAngle => artMuzzle != null && nativeMuzzle != null ? Vector3.Angle(artMuzzle.forward, nativeMuzzle.forward) : -1f;
    internal float Flash => dischargeLight != null ? dischargeLight.intensity : 0f;
    private bool Healthy => aircraft != null && !aircraft.disabled && turret != null && carrierPart != null &&
        carrierPart.hitPoints > 0f && !carrierPart.IsDetached();
    private float HomeError => Mathf.Max(Quaternion.Angle(yaw.localRotation, yawRest), Quaternion.Angle(pitch.localRotation, pitchRest));

    internal void Bind(Dictionary<string, Transform> nodes, Turret t, Gun weapon, Transform elev, Transform muzzle)
    {
        turret = t;
        gun = weapon;
        elevation = elev;
        nativeMuzzle = muzzle;
        elevator = nodes["Railgun_Elevator"];
        yaw = nodes["Railgun_Yaw"];
        pitch = nodes["Railgun_Pitch"];
        nodes.TryGetValue("Railgun_Muzzle", out artMuzzle);
        restLocal = elevator.localPosition;
        deployedLocal = nodes.TryGetValue("Railgun_Deployed", out Transform deployed) && deployed != null
            ? elevator.parent.InverseTransformPoint(deployed.position)
            : restLocal + elevator.parent.InverseTransformDirection(transform.up) * -Drop;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        fireControl = GetComponent<MegaplaneFireControl>();
        carrierPart = elevator.GetComponentInParent<AeroPart>(true);
        yawRest = yaw.localRotation;
        pitchRest = pitch.localRotation;
        pitchOrigin = pitch.localPosition;
        nativeRest = transform.InverseTransformDirection(elevation.forward);
        if (nativeMuzzle != null) muzzleOrigin = nativeMuzzle.localPosition;
        foreach (Transform node in GetComponentsInChildren<Transform>(true))
        {
            if (!node.name.StartsWith("FighterDoor_", StringComparison.Ordinal)) continue;
            doors.Add((node, node.localRotation, node.name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f,
                node.name.StartsWith("FighterDoor_F_", StringComparison.Ordinal)));
        }
        FitDischargeFeedback();
        MegaplaneNet.RegisterRailgun(this);
    }

    private void FitDischargeFeedback()
    {
        coil = pitch.GetComponent<MeshRenderer>();
        if (coil != null)
            glowSlot = Array.FindIndex(coil.sharedMaterials, material => material != null &&
                material.name.StartsWith("BS_Megaplane_RailgunArc_Emit", StringComparison.Ordinal));
        if (glowSlot >= 0) glow = new MaterialPropertyBlock();
        if (artMuzzle != null)
        {
            dischargeLight = artMuzzle.gameObject.AddComponent<Light>();
            dischargeLight.color = ArcTint;
            dischargeLight.range = 30f;
            dischargeLight.shadows = LightShadows.None;
            dischargeLight.enabled = false;
        }
        SetGlow(0f);
    }

    private void OnDestroy() => MegaplaneNet.UnregisterRailgun(this);

    // Unloaded by the loadout (MegaplaneOutfit): stow at once so the fighter bay gets closed doors and a raised mount.
    private void OnDisable()
    {
        if (elevator == null) return;
        Phase = RailgunPhase.Stowed;
        Door = Lower = Recoil = 0f;
        lastWant = remoteWant = gearStowNotified = false;
        elevator.localPosition = restLocal;
        if (turret != null) turret.SetStowed(true);
        foreach ((Transform door, Quaternion rest, float _, bool _) in doors) if (door != null) door.localRotation = rest;
        SetGlow(0f);
        if (dischargeLight != null) dischargeLight.enabled = false;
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

    internal bool Wanted => aircraft != null && aircraft.IsServer ? lastWant : remoteWant;
    internal uint UnitId => aircraft != null ? aircraft.persistentID.Id : 0;

    private void Update()
    {
        if (aircraft == null || elevator == null) return;
        GrozaRailMode railMode = fireControl != null ? fireControl.RailMode : GrozaRailMode.Auto;
        bool want = remoteWant;
        if (aircraft.IsServer)
        {
            if (railMode == GrozaRailMode.Stow)
            {
                want = false;
            }
            else if (railMode == GrozaRailMode.Deploy)
            {
                want = true;
            }
            else
            {
                WeaponStation station = turret != null ? turret.GetWeaponStation() : null;
                Unit target = turret != null ? turret.GetTarget() : null;

                bool remoteSelected = RemoteSelected;
                if (!remoteSelected) remotePilot = null;
                bool pilotSelected = remoteSelected || (aircraft.Player != null && aircraft.Player.IsLocalPlayer && Selected);
                bool deploy = pilotSelected || (target != null && !target.disabled);
                want = deploy && (station == null || station.Ammo > 0 || pilotSelected);
            }
        }
        else ReportSelection();

        // Landing-gear safety interlock (Courier retractable battery pattern): keep ventral railgun stowed while gear is down.
        if (aircraft.NetworkgearDeployed)
        {
            want = false;
            if (railMode == GrozaRailMode.Deploy && !gearStowNotified && GameManager.IsLocalAircraft(aircraft))
            {
                gearStowNotified = true;
                HudBus.Notice("sys", HudTone.Caution, "TRIDENT STOWED — LANDING GEAR DOWN");
            }
        }
        else
        {
            gearStowNotified = false;
        }

        want &= Healthy;
        if (aircraft.IsServer && want != lastWant)
        {
            lastWant = want;
            MegaplaneNet.Broadcast(UnitId, MegaplaneWire.RailgunIndex, (byte)(want ? 1 : 0));
        }
        float previousDoor = Door, previousLower = Lower;
        Step(want, Time.deltaTime);
        if (turret != null) turret.SetStowed(!Live);
        if (previousLower != Lower)
            elevator.localPosition = Vector3.Lerp(restLocal, deployedLocal, Mathf.SmoothStep(0f, 1f, Lower));
        if (previousDoor == Door) return;
        foreach ((Transform door, Quaternion rest, float sign, bool front) in doors)
            if (door != null && door.IsChildOf(transform))
            {
                float t = front ? Mathf.InverseLerp(0f, 87f, Door) : Mathf.InverseLerp(13f, DoorPercent, Door);
                door.localRotation = rest * Quaternion.AngleAxis(sign * Mathf.SmoothStep(0f, DoorSwing, t), Vector3.forward);
            }
    }

    private void Step(bool want, float dt)
    {
        if (want)
        {
            if (Door < DoorPercent)
            {
                Phase = RailgunPhase.Opening;
                Door = Mathf.MoveTowards(Door, DoorPercent, DoorRate * dt);
            }
            else if (Lower < 1f)
            {
                Phase = RailgunPhase.Lowering;
                Lower = Mathf.MoveTowards(Lower, 1f, ElevatorRate * dt);
            }
            else Phase = RailgunPhase.Deployed;
            return;
        }
        if (Lower > 0f)
        {
            if (HomeError > .35f || Recoil > .015f || (turret != null && Vector3.Angle(NativeAim, nativeRest) > 1.5f))
                Phase = RailgunPhase.Homing;
            else
            {
                Phase = RailgunPhase.Raising;
                Lower = Mathf.MoveTowards(Lower, 0f, ElevatorRate * dt);
            }
        }
        else if (Door > 0f)
        {
            Phase = RailgunPhase.Closing;
            Door = Mathf.MoveTowards(Door, 0f, DoorRate * dt);
        }
        else Phase = RailgunPhase.Stowed;
    }

    private void LateUpdate()
    {
        if (gun != null && gun.recoilEnergy > 0f)
        {
            gun.recoilEnergy = 0f;
            shotAt = Time.time;
            Shots++;
            if (!GameManager.IsHeadless) aircraft.ShakeAircraft(.35f, .18f);
        }
        float shotAge = Time.time - shotAt;
        float stroke = shotAge < RecoilIn ? Mathf.InverseLerp(0f, RecoilIn, shotAge) : 1f - Mathf.InverseLerp(RecoilIn, RecoilOut, shotAge);
        Recoil = Mathf.SmoothStep(0f, RecoilTravel, stroke);
        if (Live)
        {
            Vector3 aim = NativeAim;
            float bearing = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
            float depression = -Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;
            yaw.localRotation = yawRest * Quaternion.AngleAxis(bearing, Vector3.up);
            pitch.localRotation = pitchRest * Quaternion.AngleAxis(depression, Vector3.right);
        }
        else
        {
            float step = HomeRate * Time.deltaTime;
            yaw.localRotation = Quaternion.RotateTowards(yaw.localRotation, yawRest, step);
            pitch.localRotation = Quaternion.RotateTowards(pitch.localRotation, pitchRest, step);
        }
        pitch.localPosition = pitchOrigin + pitch.localRotation * (Vector3.back * Recoil);
        if (nativeMuzzle != null) nativeMuzzle.localPosition = muzzleOrigin + Vector3.back * Recoil;

        float flash = 1f - Mathf.InverseLerp(0f, FlashSeconds, shotAge);
        SetGlow(Healthy ? (Live ? .15f + 1.7f * Charge : .14f * Lower) + 7.5f * flash : 0f);
        if (dischargeLight != null)
        {
            dischargeLight.enabled = Healthy && flash > 0f;
            dischargeLight.intensity = 5f * flash * flash;
        }
    }

    private void SetGlow(float strength)
    {
        if (coil == null || glowSlot < 0 || Mathf.Approximately(glowStrength, strength)) return;
        glowStrength = strength;
        glow.SetColor(ShaderIds.EmissionColor, ArcTint * strength);
        coil.SetPropertyBlock(glow, glowSlot);
    }
}

internal static class MegaplaneRailShot
{
    // The destroyer's Gun plays sparks and movingEmitter. The latter owns its
    // smoke, flame and spark subemitters. Keep each complete tree so Unity
    // remaps those references when the Groza template and aircraft are cloned.
    internal static void Fit(Gun gun, Gun stock, Transform muzzle, bool trident)
    {
        if (muzzle == null) return;
        ParticleSystem[] previous = gun.muzzleParticles ?? Array.Empty<ParticleSystem>();
        if (GameManager.IsHeadless)
        {
            gun.muzzleParticles = Array.Empty<ParticleSystem>();
            return;
        }
        if (stock == null || stock.muzzleParticles == null || stock.muzzleParticles.Length == 0)
        {
            if (trident)
                foreach (ParticleSystem effect in previous)
                    if (effect != null)
                    {
                        effect.transform.SetParent(muzzle, true);
                        effect.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
                    }
            return;
        }

        gun.fireSounds = stock.fireSounds;
        gun.tracerColor = stock.tracerColor;
        gun.tracerSize = stock.tracerSize * (trident ? 1.15f : 1.04f);
        gun.impactEffectGround = stock.impactEffectGround;
        gun.impactEffectArmor = stock.impactEffectArmor;
        gun.impactEffectWater = stock.impactEffectWater;
        gun.selfDestructEffect = stock.selfDestructEffect;

        var holder = new GameObject("GrozaRailDischarge");
        holder.transform.SetParent(muzzle, false);
        Vector3 scale = muzzle.lossyScale;
        holder.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        var effects = new List<ParticleSystem>(stock.muzzleParticles.Length);
        var global = new List<ParticleSystem>();
        Transform stockMuzzle = stock.muzzles[0];
        bool nativeTrees = false;
        if (trident)
            for (int i = 0; i < previous.Length; i++)
                if (previous[i] != null && previous[i].name == "movingEmitter") { nativeTrees = true; break; }
        foreach (ParticleSystem source in stock.muzzleParticles)
        {
            ParticleSystem effect = null;
            if (nativeTrees)
                for (int i = 0; i < previous.Length; i++)
                    if (previous[i] != null && previous[i].name == source.name) { effect = previous[i]; break; }
            if (effect == null)
                effect = Object.Instantiate(source, holder.transform, false);
            else
                effect.transform.SetParent(holder.transform, false);
            effect.name = source.name;
            effect.transform.localPosition = stockMuzzle.InverseTransformPoint(source.transform.position);
            effect.transform.localRotation = Quaternion.Inverse(stockMuzzle.rotation) * source.transform.rotation;
            effect.transform.localScale = source.transform.lossyScale;
            foreach (ParticleSystem system in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.playOnAwake = false;
                main.startSizeMultiplier *= trident ? 1.12f : 1.04f;
                if (!trident && system.name == "smokeLine") main.startLifetimeMultiplier *= .65f;
                global.Add(system);
            }
            effects.Add(effect);
        }
        for (int i = 0; i < previous.Length; i++)
        {
            ParticleSystem unused = previous[i];
            if (unused == null || effects.Contains(unused)) continue;
            // A naval muzzle can itself be the ballistic transform. Leave that
            // transform intact when retiring the smaller gun's original flash.
            unused.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (ParticleSystemRenderer renderer in unused.GetComponentsInChildren<ParticleSystemRenderer>(true))
                if (!renderer.transform.IsChildOf(holder.transform)) renderer.enabled = false;
        }
        holder.AddComponent<SetGlobalParticles>().systems = global;
        gun.muzzleParticles = effects.ToArray();
    }
}

internal sealed class MegaplaneReactor : MonoBehaviour
{
    internal const byte Flash = 11, Spent = 12;
    private AeroPart core, left, right;
    private AeroPart[] surrounding;
    private Aircraft carrier;
    private MegaplaneFx effects;
    private Vector3 plantPosition;
    private float flashUntil;
    internal float Heat { get; private set; }
    internal byte State { get; private set; }
    internal int Flashes { get; private set; }
    internal uint UnitId => carrier.persistentID.Id;
    internal bool Installed { get; private set; }
    internal float AvailablePower => !Installed ? 1f : State >= Flash ? 0f :
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.04f, .70f, MegaplaneFlight.PodHealth(core)));

    private void Awake()
    {
        carrier = GetComponent<Aircraft>();
        effects = GetComponent<MegaplaneFx>();
        var surroundingList = new List<AeroPart>(3);
        foreach (AeroPart p in GetComponentsInChildren<AeroPart>(true))
        {
            if (p.name == "reactor") core = p;
            else if (p.name == "coolant_L") left = p;
            else if (p.name == "coolant_R") right = p;
            else if (p.name == "hump" || p.name == "body_F" || p.name == "fuselage_R") surroundingList.Add(p);
        }
        Installed = core != null && left != null && right != null;
        surrounding = surroundingList.ToArray();
        Transform vent = null;
        foreach (Transform p in GetComponentsInChildren<Transform>(true))
            if (p.name == "ReactorVent") { vent = p; break; }
        if (core != null) plantPosition = transform.InverseTransformPoint(vent != null ? vent.position : core.transform.position);
    }

    private void OnEnable() => MegaplaneNet.Register(this);
    private void OnDisable() => MegaplaneNet.Unregister(this);

    private void Update()
    {
        if (!carrier.IsServer || State == Spent) return;
        if (State == Flash)
        {
            if (Time.time >= flashUntil) Publish(Spent);
            return;
        }
        if (!Installed || core == null) return;
        float cooling = Mathf.Max(MegaplaneFlight.PodHealth(left), MegaplaneFlight.PodHealth(right));
        bool critical = core.hitPoints <= 35f;
        int hurt = 0;
        if (critical) foreach (AeroPart p in surrounding) if (p != null && !p.IsDetached() && p.hitPoints < 50f) hurt++;
        bool spreading = hurt >= 2;

        float rate = critical && cooling < .5f ? Mathf.Lerp(1f / 20f, 1f / 34f, cooling * 2f)
                   : spreading ? 1f / 48f : carrier.disabled ? 0f : -1f / 12f; // a falling wreck never reports the core cooling
        Heat = Mathf.Clamp01(Heat + rate * Time.deltaTime);
        if (Heat < 1f)
        {
            Publish((byte)Mathf.CeilToInt(Heat * 10f));
            return;
        }
        flashUntil = Time.time + 2.5f;
        Publish(Flash);
        if (!carrier.disabled) { carrier.Networkdisabled = true; carrier.ReportKilled(); }
    }

    private void Publish(byte state)
    {
        if (State == state) return;
        Apply(state);
        MegaplaneNet.Broadcast(UnitId, MegaplaneWire.ReactorIndex, state);
    }

    internal void RemoteState(byte state)
    {
        if (carrier.IsServer || state > Spent || State == Spent || State == Flash && state != Spent) return;
        Heat = Mathf.Clamp01(state / 10f);
        Apply(state);
    }

    private void Apply(byte state)
    {
        if (State == state) return;
        MegaplaneReactorWarnings.Report(carrier, State, state);
        State = state;
        if (state != Flash) return;
        Flashes++;
        effects.PlantBreach(core, transform.TransformPoint(plantPosition));
    }
}

internal static class MegaplaneReactorWarnings
{
    internal static void Report(Aircraft carrier, byte previous, byte current)
    {
        if (!GameManager.GetLocalPlayer(out Player pilot) || pilot == null || pilot.Aircraft != carrier ||
            !HudBus.Bound) return;

        if (current == MegaplaneReactor.Flash)
            HudBus.Notice("sys", HudTone.Warning, "REACTOR CONTAINMENT LOST");
        else if (current < MegaplaneReactor.Flash && current >= 7 && previous < 7)
            HudBus.Notice("sys", HudTone.Warning, "REACTOR TEMPERATURE CRITICAL");
        else if (current >= 2 && current < 7 && previous < 2)
            HudBus.Notice("sys", HudTone.Caution, "REACTOR TEMPERATURE RISING", "CHECK COOLING");
        else if (current == 0 && previous > 0)
            HudBus.Notice("sys", HudTone.Info, "REACTOR TEMPERATURE STABLE");
    }
}

internal static class MegaplaneCruiseBank
{
    internal const string Donor = "CruiseMissile1_internal", Key = MegaplaneOutfits.KeyPrefix + "Bay_cruise";
    internal const int PerPallet = 12, Capacity = PerPallet * 2;

    internal static WeaponMount Build(WeaponMount donor, Transform holder, Transform anchor, Dictionary<string, Transform> nodes)
    {
        string[] slots = MegaplaneBayTemplate.Slots;
        if (donor == null || donor.prefab == null || donor.info == null ||
            donor.prefab.GetComponentsInChildren<MountedMissile>(true).Length != 1) return null;
        foreach (string slot in slots)
        {
            if (!nodes.ContainsKey("CruiseRack_" + slot) || !nodes.ContainsKey("FighterDoor_" + slot + "_L") ||
                !nodes.ContainsKey("FighterDoor_" + slot + "_R")) return null;
            for (int i = 0; i < PerPallet; i++)
                if (!nodes.ContainsKey($"CruiseSocket_{slot}_{i:00}")) return null;
        }

        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = Key;
        mount.mountName = $"{donor.info.weaponName} x{Capacity} (both bay pallets)";
        mount.prefab = MegaplaneOutfits.MarkerPrefab(holder, Key, MegaplaneOutfit.Bay, MegaplaneOutfit.Cruise);
        mount.sortWeapons = false;
        mount.ammo = Capacity;
        mount.emptyMass *= Capacity;
        mount.emptyCost *= Capacity;
        mount.mass = mount.emptyMass + Capacity * donor.info.massPerRound;
        mount.drag *= Capacity;
        mount.emptyDrag *= Capacity;
        mount.RCS *= Capacity;
        mount.emptyRCS *= Capacity;

        foreach (string slot in slots)
        {
            Transform rack = nodes["CruiseRack_" + slot];
            Transform drive = new GameObject("CruiseDoor_" + slot).transform;
            drive.SetParent(rack, false);
            drive.gameObject.AddComponent<MegaplaneCruiseDoor>()
                .Install(nodes["FighterDoor_" + slot + "_L"], nodes["FighterDoor_" + slot + "_R"]);

            Transform pallet = new GameObject("CruisePallet_" + slot).transform;
            pallet.SetParent(mount.prefab.transform, false);
            pallet.localPosition = anchor.InverseTransformPoint(rack.position);
            pallet.localRotation = Quaternion.Inverse(anchor.rotation) * rack.rotation;
            pallet.gameObject.AddComponent<MegaplaneCruisePallet>();
            for (int i = 0; i < PerPallet; i++)
            {
                Transform socket = nodes[$"CruiseSocket_{slot}_{i:00}"];
                Transform store = Object.Instantiate(donor.prefab, pallet, false).transform;
                // The stock body LOD omits the fins. The fitted pallet joins all three meshes to its rack's LOD.
                foreach (LODGroup native in store.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(native);
                Quaternion bodyInRack = Quaternion.Inverse(rack.rotation) * anchor.rotation;
                store.localPosition = Quaternion.Inverse(rack.rotation) * (socket.position - rack.position)
                    + bodyInRack * donor.prefab.transform.localPosition;
                store.localRotation = bodyInRack * donor.prefab.transform.localRotation;
                MountedMissile round = store.GetComponentInChildren<MountedMissile>(true);
                round.priority = i * 2 + (slot == "F" ? 0 : 1);
                round.railDirection = MountedMissile.RailDirection.Down;
                round.railDelay = 1.55f;
                round.railLength = 8f;
                round.railSpeed = 10f;
                round.doorOpenDuration = 4.5f;
                round.bayDoors = Array.Empty<BayDoor>();
            }
        }
        return mount;
    }
}

// The rack stays with its fuselage section. Each newly spawned magazine binds to the two
// door leaves on this aircraft instance, so the native launch RPC animates the right bay on every peer.
internal sealed class MegaplaneCruiseDoor : BayDoor
{
    [SerializeField] private Transform port, starboard;
    [SerializeField] private Quaternion portRest, starboardRest;
    [SerializeField] internal LODGroup Interior;
    internal float Open => openAmount;

    internal void Install(Transform left, Transform right)
    {
        port = left;
        starboard = right;
        portRest = left.localRotation;
        starboardRest = right.localRotation;
        Interior = GetComponentInParent<AeroPart>(true).transform.Find("GrozaInteriorLOD").GetComponent<LODGroup>();
        openSpeed = 1f;
        closeSpeed = .8f;
    }

    internal void ResetClosed()
    {
        openTimer = openAmount = openAmountPrev = 0f;
        enabled = false;
        if (port != null) port.localRotation = portRest;
        if (starboard != null) starboard.localRotation = starboardRest;
    }

    public override void OpenDoor(float duration) => base.OpenDoor(Mathf.Max(duration, openTimer));

    public override void FixedUpdate()  // game 0.35+: BayDoor animates in FixedUpdate
    {
        base.FixedUpdate();
        float angle = Mathf.SmoothStep(0f, 100f, openAmount);
        if (port != null) port.localRotation = portRest * Quaternion.AngleAxis(-angle, Vector3.forward);
        if (starboard != null) starboard.localRotation = starboardRest * Quaternion.AngleAxis(angle, Vector3.forward);
    }
}

internal sealed class MegaplaneCruisePallet : MonoBehaviour
{
    private MegaplaneCruiseDoor door;
    private MeshFilter liner;
    private MeshRenderer[] models;
    private AeroPart anchorPart, rackPart;
    private LODGroup interior;
    private bool exposed, subscribed;
    private bool? shown;
    private readonly Stack<bool> cameraStates = new Stack<bool>();

    internal void Bind(MegaplaneCruiseDoor owner, MeshFilter bayLiner)
    {
        if (door == owner) return;
        door = owner;
        liner = bayLiner;
        interior = owner.Interior;
        anchorPart = GetComponentInParent<AeroPart>(true);
        rackPart = owner.GetComponentInParent<AeroPart>(true);
        anchorPart.OnDetach += Separate;
        BayDoor[] ownDoors = { owner };
        foreach (MountedMissile round in GetComponentsInChildren<MountedMissile>(true)) round.bayDoors = ownDoors;
        models = GetComponentsInChildren<MeshRenderer>(true);
        UpdateInterior(models, true);
        OnEnable();
    }

    private void LateUpdate()
    {
        if (door == null) return;
        Transform rack = door.transform.parent;
        transform.SetPositionAndRotation(rack.position, rack.rotation);
        if (cameraStates.Count == 0) SetShown(!GameManager.IsHeadless && (exposed || door.Open > .02f));
    }

    // Every camera gets exactly the rack's native distance, FOV, quality and orthographic LOD decision.
    // Keep the artist's size and reference point when changing the renderers in this instance's near LOD.
    private void UpdateInterior(MeshRenderer[] renderers, bool add)
    {
        if (interior == null || renderers == null || renderers.Length == 0) return;
        LOD[] levels = interior.GetLODs();
        Vector3 reference = interior.localReferencePoint;
        float size = interior.size;
        Renderer[] current = levels[0].renderers;
        var updated = new List<Renderer>((current != null ? current.Length : 0) + (add ? renderers.Length : 0));
        if (current != null)
        {
            for (int i = 0; i < current.Length; i++)
            {
                Renderer r = current[i];
                if (r == null) continue;
                if (!add && Array.IndexOf(renderers, r) >= 0) continue;
                updated.Add(r);
            }
        }
        if (add)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) updated.Add(renderers[i]);
        }
        levels[0].renderers = updated.ToArray();
        interior.SetLODs(levels);
        interior.localReferencePoint = reference;
        interior.size = size;
    }

    internal bool CanSeeBay(Camera camera) => camera != null && (exposed || door != null && door.Open > .02f ||
        liner != null && liner.sharedMesh != null && liner.sharedMesh.bounds.Contains(liner.transform.InverseTransformPoint(camera.transform.position)));

    private void OnEnable()
    {
        if (models == null || subscribed) return;
        SetShown(false);
        if (GameManager.IsHeadless) return;
        RenderPipelineManager.beginCameraRendering += BeginCamera;
        RenderPipelineManager.endCameraRendering += EndCamera;
        subscribed = true;
    }

    private void BeginCamera(ScriptableRenderContext context, Camera camera)
    {
        cameraStates.Push(shown == true);
        SetShown(CanSeeBay(camera));
    }

    private void EndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (cameraStates.Count != 0) SetShown(cameraStates.Pop());
    }

    private void SetShown(bool visible)
    {
        if (visible == shown) return;
        shown = visible;
        foreach (MeshRenderer model in models) if (model != null) model.forceRenderingOff = !visible;
    }

    private void OnDisable()
    {
        if (subscribed)
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            subscribed = false;
        }
        cameraStates.Clear();
        if (models != null) SetShown(true);
    }

    private void OnDestroy()
    {
        if (anchorPart != null) anchorPart.OnDetach -= Separate;
        UpdateInterior(models, false);
    }

    // The native mount and its accounting belong to the forward hardpoint. On a fatal split, the
    // aft rack keeps only the graphics of rounds still in its shoes; the game owns all live weapons.
    private void Separate(UnitPart part)
    {
        // OnDetach also fires when a part further up breaks; only the anchor section's own break splits the pallet.
        if (exposed || !part.attachInfo.Broken) return;
        exposed = true;
        if (rackPart == anchorPart || door == null || GameManager.IsHeadless) return;
        Transform wreck = new GameObject("CruisePalletWreck").transform;
        wreck.SetParent(door.transform.parent, false);
        var remaining = new List<MeshRenderer>();
        foreach (MeshRenderer source in models)
        {
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy ||
                source.GetComponentInParent<MountedMissile>().GetAmmoLoaded() == 0) continue;
            var art = new GameObject(source.name);
            art.layer = source.gameObject.layer;
            art.transform.SetParent(source.transform, false);
            art.transform.SetParent(wreck, true);
            art.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer copy = art.AddComponent<MeshRenderer>();
            copy.sharedMaterials = source.sharedMaterials;
            copy.shadowCastingMode = source.shadowCastingMode;
            copy.receiveShadows = source.receiveShadows;
            remaining.Add(copy);
            source.enabled = false;
        }
        UpdateInterior(remaining.ToArray(), true);
    }
}
