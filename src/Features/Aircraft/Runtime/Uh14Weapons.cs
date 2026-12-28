using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The UH-14's pair of door guns and its bench of eight soldiers, both cloned from the game's own, and its four stations with
/// the four fits of the design.</summary>
internal static class Uh14Weapons
{
    private static WeaponMount doorGuns, troops;

    internal static WeaponInfo GunInfo => doorGuns != null ? doorGuns.info : null;

    internal static bool IsSpecialMount(WeaponMount mount) =>
        mount != null && (mount.jsonKey == Uh14Domain.DoorGunMountKey || mount.jsonKey == Uh14Domain.TroopMountKey);

    internal static void Register(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in new[] { doorGuns, troops })
        {
            if (mount == null) continue;
            if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
            if (!encyclopedia.IndexLookup.Contains(mount))
            {
                ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(mount);
            }
            Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
        }
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in new[] { doorGuns, troops })
        {
            if (mount == null) continue;
            if (encyclopedia != null)
            {
                encyclopedia.weaponMounts.Remove(mount);
                AirframePrefabBank.DropNetworkIndex(encyclopedia, mount);
            }
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
            if (mount == doorGuns && mount.info != null) Object.Destroy(mount.info); // the soldiers keep the donor's
            if (mount.prefab != null && mount.prefab.transform.parent == AirframePrefabBank.Root) Object.Destroy(mount.prefab);
            Object.Destroy(mount);
        }
        doorGuns = troops = null;
    }

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        WeaponMount donor = Find(encyclopedia, Uh14Domain.GunDonorMountKey);
        if (donor == null) donor = Find(encyclopedia, Uh14Domain.GunDonorFallbackKey);
        if (manager == null || donor == null || donor.prefab == null || donor.info == null)
            throw new InvalidOperationException("UH-14 has no gun turret donor or weapon manager.");
        Transform root = aircraft.transform, holder = aircraft.transform.parent;

        // The mounts stand on anchors that never turn and look out of the doors; the art follows the turrets (Uh14Systems).
        Transform left = Anchor(nodes["DoorGun_Yaw_L"], nodes["DoorGun_Arm_L"].parent, root, -90f);
        Transform right = Anchor(nodes["DoorGun_Yaw_R"], nodes["DoorGun_Arm_R"].parent, root, 90f);
        aircraft.GetComponent<Uh14Systems>().BindGuns(left, right);
        doorGuns = GunMount(donor, holder, right.InverseTransformPoint(nodes["DoorGun_Pitch_R"].position),
            right.InverseTransformPoint(nodes["DoorGun_Muzzle_R"].position));
        troops = TroopMount(encyclopedia, holder);
        Register(encyclopedia);
        Stations(encyclopedia, manager, parameters, nodes, left, right);
    }

    private static Transform Anchor(Transform node, Transform host, Transform root, float facing) =>
        Fs76Template.Pivot(node.name + "_Mount", host, node.position, root.rotation * Quaternion.Euler(0f, facing, 0f));

    // One mount for both doors: the station hangs a copy of it on each side.
    private static WeaponMount GunMount(WeaponMount donor, Transform holder, Vector3 pitchAt, Vector3 muzzleAt)
    {
        const string key = Uh14Domain.DoorGunMountKey;
        WeaponInfo info = Object.Instantiate(donor.info);
        info.name = "WI_" + key;
        info.weaponName = "Door gun, 7.62 mm";
        info.shortName = "7.62";
        info.muzzleVelocity = Uh14Domain.GunMuzzleVelocity;
        info.pierceDamage *= .35f; // a rifle round next to the donor's shell
        info.blastDamage = 0f;
        info.massPerRound = .025f;

        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = key;
        mount.disabled = mount.isEventContent = false;
        mount.turret = true;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = key;
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Renderer renderer in mount.prefab.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        foreach (Collider collider in mount.prefab.GetComponentsInChildren<Collider>(true)) collider.enabled = false;

        Gun gun = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        Vector3 origin = mount.prefab.transform.position;
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
        turret.elevationTransform = elevation;
        turret.transform.position = origin;
        elevation.position = origin + pitchAt;
        Transform exit = Fs76Template.Pivot(key + "_Muzzle", elevation, origin + muzzleAt, Quaternion.identity);
        gun.muzzles = new[] { exit };
        foreach (ParticleSystem particles in gun.muzzleParticles ?? Array.Empty<ParticleSystem>())
        {
            if (particles == null) continue;
            particles.transform.SetParent(exit, false);
            particles.transform.localPosition = Vector3.zero;
            foreach (ParticleSystemRenderer renderer in particles.GetComponentsInChildren<ParticleSystemRenderer>(true)) renderer.enabled = true;
        }
        gun.info = info;
        gun.muzzleVelocity = info.muzzleVelocity;
        gun.fireRate = Uh14Domain.GunRpm;
        gun.magazineCapacity = Uh14Domain.GunRounds;
        gun.magazines = 0;
        foreach (WeaponStation station in turret.weaponStations ?? Array.Empty<WeaponStation>())
            if (station != null) station.WeaponInfo = info;
        turret.traverseRange = Uh14Domain.GunArcDeg;
        turret.traverseRate = 90f;
        turret.elevationRate = 60f;
        turret.minElevation = -Uh14Domain.GunDownDeg;
        turret.maxElevation = Uh14Domain.GunUpDeg;
        turret.firingCones = Array.Empty<FiringCone>();

        mount.emptyMass = 38f; // gun, arm, box and half a gunner's kit
        mount.emptyDrag = .04f;
        mount.emptyRCS = 0f;
        mount.Initialize();
        mount.mountName = "Door gun, 7.62 mm";
        mount.ammo = Uh14Domain.GunRounds;
        mount.mass = mount.emptyMass + Uh14Domain.GunRounds * info.massPerRound;
        mount.drag = mount.emptyDrag;
        mount.GearSafety = false; // the skids are always down
        return mount;
    }

    // The Ibis' eight soldiers with the weight of the design. Their figures sit for its cabin, not for this one, so they stay unseen.
    private static WeaponMount TroopMount(Encyclopedia encyclopedia, Transform holder)
    {
        WeaponMount donor = Find(encyclopedia, "Troopsx8_UtilityHelo1_F");
        if (donor == null) donor = Find(encyclopedia, "Troopsx8_UtilityHelo1_R");
        if (donor == null)
            foreach (WeaponMount any in encyclopedia.weaponMounts)
                if (donor == null && any != null && any.Troops && any.prefab != null) donor = any;
        if (donor == null || donor.prefab == null) return null;

        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = Uh14Domain.TroopMountKey;
        mount.mountName = "Eight soldiers";
        mount.disabled = mount.isEventContent = false;
        mount.Troops = true;
        mount.Cargo = false;
        mount.ammo = Uh14Domain.TroopCount;
        mount.emptyMass = 0f;
        mount.mass = Uh14Domain.TroopCount * Uh14Domain.TroopKg;
        mount.emptyDrag = mount.emptyRCS = 0f;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = Uh14Domain.TroopMountKey;
        foreach (Renderer r in mount.prefab.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (MountedTroops bench in mount.prefab.GetComponentsInChildren<MountedTroops>(true))
        {
            bench.captureStrength = Uh14Domain.TroopCount;
            bench.ammo = Uh14Domain.TroopCount;
        }
        return mount;
    }

    private static void Stations(Encyclopedia encyclopedia, WeaponManager manager, AircraftParameters parameters,
        Dictionary<string, Transform> nodes, Transform left, Transform right)
    {
        var sets = new HardpointSet[Uh14Domain.StationCount];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Uh14Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = key == Uh14Domain.DoorGunMountKey ? doorGuns : key == Uh14Domain.TroopMountKey ? troops : Find(encyclopedia, key);
                if (mount != null && mount.prefab != null) options.Add(mount);
            }
            var set = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(), hardpoints = new List<Hardpoint>(),
            };
            void Add(Transform at) => set.hardpoints.Add(new Hardpoint
            {
                transform = at,
                part = at.GetComponentInParent<UnitPart>(true),
                bayDoors = Array.Empty<BayDoor>(),
                doorOpenDuration = 0f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
            if (i == Uh14Domain.GunStation)
            {
                Add(left);
                Add(right);
            }
            else if (i == Uh14Domain.CabinStation) Add(nodes[spec.AnchorNode]);
            else
                foreach (string side in new[] { "_L", "_R" }) Add(nodes[spec.AnchorNode + side]);
            sets[i] = set;
        }
        manager.hardpointSets = sets;

        var ready = new List<StandardLoadout>(Uh14Domain.Presets.Length);
        foreach ((string name, string[] keys, float fuel) in Uh14Domain.Presets)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount mount = keys[i] == null ? null : sets[i].weaponOptions.Find(o => o != null && o.jsonKey == keys[i]);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            ready.Add(new StandardLoadout { Name = name, loadout = new Loadout(mounts), FuelRatio = fuel });
        }
        parameters.DefaultPlayerLoadout = ready[0].loadout;
        parameters.StandardLoadouts = ready.ToArray();
    }

    private static WeaponMount Find(Encyclopedia encyclopedia, string key)
    {
        foreach (WeaponMount mount in encyclopedia.weaponMounts)
            if (mount != null && (mount.jsonKey == key || mount.name == key)) return mount;
        return null;
    }
}
