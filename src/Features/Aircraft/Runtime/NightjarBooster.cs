using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class NightjarBooster
{
    internal const string Key = "BS_Nightjar_Apogee";
    internal const string Name = "ARP-7 Apogee";
    internal const float TopSpeed = 2300f; // the rocket stops pushing here
    private static WeaponMount mount;
    private static Encyclopedia catalog;

    internal static void Install(Aircraft aircraft, AircraftDefinition definition)
    {
        WeaponManager manager = aircraft.weaponManager;
        Transform art = aircraft.transform.Find("NightjarBooster");
        if (art == null) throw new InvalidOperationException("Nightjar booster artwork is missing.");

        mount = ScriptableObject.CreateInstance<WeaponMount>();
        var info = ScriptableObject.CreateInstance<WeaponInfo>();
        mount.info = info;
        info.name = Key + "_Info";
        info.weaponName = Name;
        info.shortName = "APOGEE";
        info.jato = true; // a booster, not a store: keeps the HUD in NAV instead of logistics
        info.description = "Twin conformal rocket packs for a stratospheric climb. Select APOGEE and hold fire to burn. Release to coast. The count shows seconds of boost remaining. Attitude jets respond to flight controls in thin air. Ground crews replenish the pack on rearm.";
        info.targetRequirements = new TargetRequirements { maxRange = 1f };
        info.massPerRound = 9f;
        info.costPerRound = .003f;
        info.useWeaponDoors = false;
        WeaponMount iconSource = null;
        for (int sIdx = 0; sIdx < manager.hardpointSets.Length && iconSource == null; sIdx++)
        {
            List<WeaponMount> options = manager.hardpointSets[sIdx].weaponOptions;
            for (int wIdx = 0; wIdx < options.Count; wIdx++)
            {
                WeaponMount w = options[wIdx];
                if (w != null && w.info != null && w.info.missile && w.info.weaponIcon != null)
                {
                    iconSource = w;
                    break;
                }
            }
        }
        if (iconSource != null) info.weaponIcon = iconSource.info.weaponIcon;

        // The authored pair is one store at the airframe origin. The native mount owns its lifetime,
        // so changing fits updates the hangar preview and removes both bottles from the live aircraft.
        art.SetParent(aircraft.transform.parent, false);
        mount.prefab = art.gameObject;
        art.gameObject.SetActive(true);
        var rocket = art.gameObject.AddComponent<NightjarRocket>();
        rocket.info = info;
        rocket.ammo = NightjarRocket.Endurance;
        NightjarPlumes.Install(art, aircraft);

        mount.name = mount.jsonKey = Key;
        mount.mountName = Name;
        mount.emptyMass = 240f;
        mount.emptyCost = .12f;
        mount.emptyDrag = mount.drag = .015f;
        mount.emptyRCS = mount.RCS = .015f;
        mount.ammo = NightjarRocket.Endurance;
        mount.mass = mount.emptyMass + info.massPerRound * mount.ammo;
        mount.GearSafety = false;
        mount.GroundSafety = true;

        Transform anchor = new GameObject("ApogeeMount").transform;
        anchor.SetParent(aircraft.transform, false);
        // Both cassettes sit beside the aft engines. Their mass and damage follow that structural
        // section, including during ejection or loss of the front fuselage.
        UnitPart fuselage = null;
        foreach (UnitPart p in aircraft.GetComponentsInChildren<UnitPart>(true))
            if (p.name == "fuselage_R") { fuselage = p; break; }
        if (fuselage == null) throw new InvalidOperationException("Nightjar fuselage_R not found.");
        anchor.SetParent(fuselage.transform, true);
        var point = new Hardpoint
        {
            transform = anchor, part = fuselage, bayDoors = Array.Empty<BayDoor>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()
        };
        var slot = new HardpointSet
        {
            name = "Special module", hardpoints = new List<Hardpoint> { point },
            precludingHardpointSets = new List<byte>(), weaponOptions = new List<WeaponMount> { null, mount }
        };
        var native = manager.hardpointSets;
        if (native.Length >= 16) throw new InvalidOperationException("Too many Nightjar hardpoint sets for a network loadout.");
        var expanded = new HardpointSet[native.Length + 1];
        Array.Copy(native, expanded, native.Length);
        expanded[native.Length] = slot;
        manager.hardpointSets = expanded;
        BuildPresets(definition.aircraftParameters, native);
    }

    private static void BuildPresets(AircraftParameters parameters, HardpointSet[] native)
    {
        // Some game builds leave the Ifrit's standard presets empty. Compose these fits from
        // the actual native bay options, preserving the aircraft's clean external planform.
        var patrol = new Loadout(new List<Loadout.Mount>(new Loadout.Mount[native.Length + 1]));
        for (int i = 0; i < native.Length; i++)
        {
            var row = native[i];
            if (row.BlockedByOtherHardpoint(patrol)) continue;
            bool bay = false;
            for (int h = 0; h < row.hardpoints.Count; h++)
            {
                Hardpoint hp = row.hardpoints[h];
                if (hp.bayDoors?.Length > 0 || hp.transform.name.IndexOf("bay", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bay = true;
                    break;
                }
            }
            if (bay)
            {
                WeaponMount best = null;
                for (int wIdx = 0; wIdx < row.weaponOptions.Count; wIdx++)
                {
                    WeaponMount w = row.weaponOptions[wIdx];
                    if (w == null || w.info == null || w.info.nuclear) continue;
                    if (!w.jsonKey.StartsWith("AAM", StringComparison.OrdinalIgnoreCase) &&
                        !w.jsonKey.StartsWith("IRMS", StringComparison.OrdinalIgnoreCase) &&
                        !(w.info.missile && w.info.effectiveness.antiAir > 0f)) continue;
                    if (best == null || w.info.targetRequirements.maxRange > best.info.targetRequirements.maxRange ||
                        (w.info.targetRequirements.maxRange == best.info.targetRequirements.maxRange && w.ammo > best.ammo))
                        best = w;
                }
                patrol.mounts[i] = Loadout.Mount.FromWeaponMountSafe(best);
            }
            if (patrol.mounts[i].MountType == MountType.Empty)
            {
                for (int wIdx = 0; wIdx < row.weaponOptions.Count; wIdx++)
                {
                    WeaponMount w = row.weaponOptions[wIdx];
                    // The internal cannon mount is not flagged GunAmmo, only its WeaponInfo says gun.
                    if (w != null && (w.GunAmmo || (w.info != null && w.info.gun))) { patrol.mounts[i] = Loadout.Mount.FromWeaponMountSafe(w); break; }
                }
            }
        }
        var climb = new Loadout(new List<Loadout.Mount>(patrol.mounts));
        climb.mounts[native.Length] = Loadout.Mount.FromWeaponMountSafe(mount);
        // AI pilots draw from these at random and never light the booster, so only the player's default carries it.
        parameters.StandardLoadouts = new[] { new StandardLoadout { Name = "Air patrol", FuelRatio = .8f, loadout = patrol } };
        // 0.34 read loadouts[1] as the player default.
        parameters.DefaultPlayerLoadout = climb;
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        catalog = encyclopedia;
        if (!catalog.weaponMounts.Contains(mount)) catalog.weaponMounts.Add(mount);
        Encyclopedia.WeaponLookup[Key] = mount;
        int index = catalog.IndexLookup.IndexOf(mount);
        if (index < 0)
        {
            index = catalog.IndexLookup.Count;
            catalog.IndexLookup.Add(mount);
        }
        ((INetworkDefinition)mount).LookupIndex = index;
    }

    internal static bool IsFitted(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.weaponManager == null) return false;
        foreach (HardpointSet slot in aircraft.weaponManager.hardpointSets)
            if (slot.mount.WeaponMount != null && slot.mount.WeaponMount.jsonKey == Key && slot.hardpoints.Count > 0)
            {
                UnitPart part = slot.hardpoints[0].part;
                return part != null && !part.IsDetached();
            }
        return false;
    }

    internal static void Reset()
    {
        if (mount != null)
        {
            if (catalog != null)
            {
                catalog.weaponMounts.Remove(mount);
                int index = catalog.IndexLookup.IndexOf(mount);
                if (index >= 0)
                {
                    if (index == catalog.IndexLookup.Count - 1) catalog.IndexLookup.RemoveAt(index);
                    else catalog.IndexLookup[index] = null;
                }
            }
            if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(Key, out WeaponMount current) && current == mount)
                Encyclopedia.WeaponLookup.Remove(Key);
            if (mount.prefab != null && mount.prefab.TryGetComponent(out NightjarPlumes fx)) fx.Release();
            Object.Destroy(mount.prefab);
            Object.Destroy(mount.info);
            Object.Destroy(mount);
        }
        mount = null;
        catalog = null;
    }
}

// A native continuous-fire station. Unit's firing mask replays Fire on observing peers;
// only the machine simulating the aircraft applies forces to its rigidbody.
internal sealed class NightjarRocket : Weapon
{
    internal const int Endurance = 65;
    internal float SecondsRemaining { get; private set; }
    internal bool Burning => throttle > 0f;
    private Aircraft aircraft;
    private NightjarPlumes plumes;
    private IRSource heat;
    private float heldUntil = -1f;
    private float throttle;

    public override void AttachToHardpoint(Aircraft craft, Hardpoint point, WeaponMount weaponMount)
    {
        base.AttachToHardpoint(craft, point, weaponMount);
        aircraft = craft;
        plumes = GetComponent<NightjarPlumes>();
        NightjarStoreSkin paint = GetComponent<NightjarStoreSkin>();
        if (paint != null && craft != null && craft.TryGetComponent(out NightjarLiverySwapper livery)) livery.Adopt(paint);
        RequestRearmLevel = 1f;
        SecondsRemaining = ammo = Endurance;
        point.ModifyMass(SecondsRemaining * info.massPerRound);
    }

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
    {
        if (aircraft == null || aircraft.disabled || SecondsRemaining <= 0f || station == null) return;
        station.LastFiredTime = Time.timeSinceLevelLoad;
        heldUntil = station.LastFiredTime + .12f;
    }

    public override int GetAmmoLoaded() => ammo;
    public override int GetAmmoTotal() => ammo;
    public override int GetFullAmmo() => Endurance;
    public override float GetMass() => SecondsRemaining * info.massPerRound;

    public override void Rearm(int ammoToRearm, WeaponStation station)
    {
        if (ammoToRearm <= 0 || !IsAttached()) return;
        SetCharge(ammoToRearm >= Endurance - ammo ? Endurance : SecondsRemaining + ammoToRearm);
        ReportReloading(false);
    }

    private void SetCharge(float value)
    {
        hardpoint.ModifyMass((value - SecondsRemaining) * info.massPerRound);
        SecondsRemaining = value;
        int seconds = Mathf.CeilToInt(value);
        if (seconds == ammo) return;
        ammo = seconds;
        if (weaponStation == null) return;
        weaponStation.Ammo = ammo;
        weaponStation.Updated();
    }

    private void FixedUpdate()
    {
        if (aircraft == null || weaponStation == null) return;
        // The game's ammo RPC reports whole seconds when firing stops. Preserve fractional charge
        // between short bursts unless the server actually reported a different count.
        if (!aircraft.IsServer && weaponStation.Ammo != ammo)
            SetCharge(Mathf.Clamp(weaponStation.Ammo, 0, Endurance));
        if (aircraft.disabled || SecondsRemaining <= 0f || !IsAttached() || hardpoint.GetMount().WeaponMount != mount)
        {
            if (Burning) SetThrottle(0f);
            return;
        }

        float dt = Time.fixedDeltaTime;
        bool held = aircraft.LocalSim ? Time.timeSinceLevelLoad <= heldUntil : aircraft.NetworkremoteWeaponStates.Get(weaponStation.Number);
        float power = Mathf.MoveTowards(throttle, held ? 1f : 0f, dt / (held ? .28f : .14f));
        float consumed = Mathf.Min(SecondsRemaining, power * dt);
        SetThrottle(consumed / dt);
        if (aircraft.LocalSim && aircraft.rb != null && Burning)
        {
            float speed = aircraft.rb.linearVelocity.magnitude;
            float acceleration = 33f * (1f - Mathf.InverseLerp(1800f, NightjarBooster.TopSpeed, speed));
            aircraft.rb.AddForce(aircraft.transform.forward * (acceleration * throttle * aircraft.GetMass()));
        }

        // Attitude jets remain available while the pilot selects another station during the coast.
        float authority = Mathf.InverseLerp(14500f, 24000f, aircraft.GlobalPosition().y);
        if (authority > 0f)
        {
            var input = aircraft.GetInputs();
            var rates = new Vector3(input.pitch * .48f, input.yaw * .35f, -input.roll * .9f);
            float reserve = Mathf.Max(0f, SecondsRemaining - consumed);
            if (aircraft.LocalSim && aircraft.rb != null && reserve > 0f)
            {
                var angular = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity);
                Vector3 correction = Vector3.ClampMagnitude((rates - angular) * 2f, 1.1f);
                aircraft.rb.AddTorque(aircraft.transform.TransformDirection(correction * authority), ForceMode.Acceleration);
            }
            consumed += Mathf.Min(reserve, dt * .04f * authority * Mathf.Clamp01(rates.magnitude));
        }
        if (consumed > 0f) SetCharge(Mathf.Max(0f, SecondsRemaining - consumed));
    }

    private void SetThrottle(float value)
    {
        throttle = value;
        if (plumes != null) plumes.SetTargetPower(throttle);
        if (Burning)
        {
            if (heat == null)
            {
                heat = new IRSource(transform, 0f, false);
                aircraft.AddIRSource(heat);
            }
            heat.intensity = throttle * 5f;
        }
        else if (heat != null)
        {
            aircraft.RemoveIRSource(heat);
            heat = null;
        }
    }

    private void OnDestroy()
    {
        if (heat != null && aircraft != null) aircraft.RemoveIRSource(heat);
        if (hardpoint != null && SecondsRemaining > 0f) hardpoint.ModifyMass(-SecondsRemaining * info.massPerRound);
    }
}

// The donor still schedules each native door. Its measured motion drives the
// corresponding leaf on the Nightjar's own hinge line and damage part.
internal sealed class NightjarMechanism : MonoBehaviour
{
    [SerializeField] private Transform source;
    [SerializeField] private Quaternion sourceClosed, rest;
    [SerializeField] private float travel, sourceTravel;

    internal float CurrentTravel => Quaternion.Angle(rest, transform.localRotation);

    internal static void Install(string marker, Vector3 position, float travel, Transform root,
        Dictionary<string, Transform> nodes)
    {
        string[] names = marker.Split('|');
        if (names.Length != 3 || !nodes.TryGetValue(names[1], out Transform owner) ||
            !nodes.TryGetValue(names[2], out Transform source))
            throw new InvalidOperationException("Invalid Nightjar door hinge " + marker);
        var pivot = new GameObject(names[0]);
        pivot.layer = owner.gameObject.layer;
        pivot.transform.SetParent(owner, false);
        pivot.transform.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
        var door = pivot.AddComponent<NightjarMechanism>();
        door.source = source;
        door.sourceClosed = source.localRotation;
        door.rest = pivot.transform.localRotation;
        door.travel = travel;
        // Donor doors use different native open angles, even within a pair.
        // Normalize to their measured endpoints before driving the fitted leaf.
        door.sourceTravel = names[2] switch
        {
            "gearDoor_FRL_hinge2" or "gearDoor_FRR_hinge2" => 90f,
            "gearDoor_LL_hinge2" or "gearDoor_RR_hinge2" => 60f,
            "sideBayDoor_L_hinge2" or "sideBayDoor_R_hinge2" => 50f,
            "sideBayDoor_LL_hinge2" or "sideBayDoor_RR_hinge2" => 80f,
            _ => 100f
        };
        nodes.Add(names[0], pivot.transform);
    }

    private void LateUpdate()
    {
        if (source == null) return;
        float angle = Quaternion.Angle(sourceClosed, source.localRotation);
        transform.localRotation = rest * Quaternion.AngleAxis(Mathf.Clamp01(angle / sourceTravel) * travel, Vector3.forward);
    }
}
