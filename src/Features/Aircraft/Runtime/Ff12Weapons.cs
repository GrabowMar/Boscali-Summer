using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stations of the Lance: its own coilgun, turrets and lasers, made of the game's, and the game's missiles in twenty-four cells.</summary>
internal static class Ff12Weapons
{
    private static readonly List<WeaponMount> own = new(3);

    internal static void Register(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in own)
        {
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
        foreach (WeaponMount mount in own)
        {
            if (mount == null) continue;
            if (encyclopedia != null)
            {
                encyclopedia.weaponMounts.Remove(mount);
                AirframePrefabBank.DropNetworkIndex(encyclopedia, mount);
            }
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
            Object.Destroy(mount.info);
            if (mount.prefab != null) Object.Destroy(mount.prefab);
            Object.Destroy(mount);
        }
        own.Clear();
    }

    /// <returns>Where the turrets stand, top and bottom, and the lids of the cells.</returns>
    internal static (Transform[] turrets, BayDoor[] cells) Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform, front = parts["Fuselage_F"].transform, holder = root.parent;
        own.Clear();
        WeaponMount Donor(params string[] keys)
        {
            foreach (string key in keys)
            {
                WeaponMount mount = Vx77Weapons.Find(encyclopedia, key);
                if (mount != null && mount.prefab != null && mount.info != null) return mount;
            }
            throw new InvalidOperationException("The game has no " + keys[0] + " for the Lance.");
        }

        // The bottom turret is the top one turned over about the ship's length.
        Quaternion over = root.rotation * Quaternion.Euler(0f, 0f, 180f);
        var turrets = new[]
        {
            Fs76Template.Pivot("Turret_T_Mount", front, nodes["Turret_T"].position, root.rotation),
            Fs76Template.Pivot("Turret_B_Mount", front, nodes["Turret_B"].position, over),
        };
        var lasers = new[]
        {
            Fs76Template.Pivot("Laser_T_Mount", front, nodes["Laser_T"].position, Quaternion.LookRotation(root.up, root.forward)),
            Fs76Template.Pivot("Laser_B_Mount", front, nodes["Laser_B"].position, Quaternion.LookRotation(-root.up, root.forward)),
        };
        own.Add(Coilgun(encyclopedia, Donor("gun_27mm_internal", "gun_20mm_internal_500"), holder));
        own.Add(TurretGun(Donor(Vx77Domain.ChinDonorMountKey, Vx77Domain.ChinDonorFallbackKey), holder,
            turrets[0].InverseTransformPoint(nodes["Guns_T"].position), turrets[0].InverseTransformPoint(nodes["GunMuzzle_T"].position)));
        own.Add(LaserGun(Donor("laser_EW1", "laser_CargoJet1"), holder));
        Register(encyclopedia);

        var doors = new BayDoor[Ff12Domain.CellRows * Ff12Domain.CellColumns * 2];
        var sets = new HardpointSet[Ff12Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Ff12Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = Vx77Weapons.Find(encyclopedia, key);
                if (mount != null) options.Add(mount);
            }
            var set = sets[i] = new HardpointSet
            {
                name = spec.Name, weaponOptions = options, precludingHardpointSets = new List<byte>(), hardpoints = new List<Hardpoint>(),
            };
            void Add(Transform at, params BayDoor[] behind) => set.hardpoints.Add(new Hardpoint
            {
                transform = at, part = at.GetComponentInParent<UnitPart>(true), bayDoors = behind, doorOpenDuration = 4f,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(), pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
            if (i == Ff12Domain.CoilSet)
                Add(Fs76Template.Pivot("Coilgun_Mount", parts["Bow"].transform, Jf45Weapons.Breech(root, nodes["Muzzle"].position, options), root.rotation));
            else if (i == Ff12Domain.TurretSet) foreach (Transform at in turrets) Add(at);
            else if (i == Ff12Domain.LaserSet) foreach (Transform at in lasers) Add(at);
            else
                foreach (int cell in Ff12Domain.Cells(i))
                {
                    Transform lid = nodes["Cell_" + cell.ToString("00")];
                    float side = Ff12Domain.Starboard(cell) ? 1f : -1f, z = root.InverseTransformPoint(lid.position).z;
                    BayDoor door = doors[cell - 1] = Jf45Weapons.Door(root, parts["Fuselage_M"], lid, Ff12Domain.DoorTurn(cell), Ff12Domain.CellDoorSpeed);
                    var middle = new Vector3(side * Ff12Domain.CellMiddleX, Ff12Domain.Upper(cell) ? Ff12Domain.CellY : -Ff12Domain.CellY, z);
                    Add(Fs76Template.Pivot("Cell_" + cell + "_Mount", parts["Fuselage_M"].transform, root.TransformPoint(middle),
                        Quaternion.LookRotation(root.right * side, root.up)), door);
                }
        }
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;

        Loadout Load(Jf45Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount mount = preset.Keys[i] == null ? null : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == preset.Keys[i]);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        parameters.DefaultPlayerLoadout = Load(Ff12Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Ff12Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
        return (turrets, doors);
    }

    private static WeaponMount Coilgun(Encyclopedia encyclopedia, WeaponMount donor, Transform holder)
    {
        (Gun rail, Gun naval) = Vx77Weapons.ShipGuns(encyclopedia);
        WeaponInfo basis = rail != null ? rail.info : donor.info;
        WeaponInfo info = MegaplaneGuns.Railify(basis, "WI_" + Ff12Domain.CoilMountKey, "Coilgun, 51 m", "COIL",
            "Four kilograms at 4 km/s, one shot every fourteen seconds while the capacitors fill. It is fixed in the hull: aim the ship.",
            Ff12Domain.CoilMs, Ff12Domain.CoilPierce / Mathf.Max(1f, basis.pierceDamage), Ff12Domain.CoilBlast / Mathf.Max(.1f, basis.blastDamage),
            Ff12Domain.CoilIntervalSec, Ff12Domain.CoilRangeM, .9f);
        info.massPerRound = Ff12Domain.CoilKg;
        info.gun = true;
        WeaponMount mount = Clone(donor, holder, Ff12Domain.CoilMountKey, info);
        Gun gun = mount.prefab.GetComponentInChildren<Gun>(true);
        foreach (Weapon weapon in mount.prefab.GetComponentsInChildren<Weapon>(true)) weapon.info = info;
        MegaplaneGuns.LoadRails(gun, info);
        MegaplaneRailShot.Fit(gun, rail, naval, gun.muzzles[0], false);
        gun.fireRate = 60f / Ff12Domain.CoilIntervalSec;
        gun.bulletSpread = .01f;
        gun.heatEnabled = false;
        gun.recoilImpulse = Ff12Domain.CoilRecoil;
        gun.magazineCapacity = Ff12Domain.CoilRounds;
        gun.magazines = 0;
        return Weigh(mount, "Coilgun, 51 m", Ff12Domain.CoilRounds);
    }

    private static WeaponMount TurretGun(WeaponMount donor, Transform holder, Vector3 pitchAt, Vector3 muzzleAt)
    {
        WeaponInfo info = Object.Instantiate(donor.info);
        info.name = "WI_" + Ff12Domain.TurretMountKey;
        info.weaponName = "30 mm turrets";
        info.shortName = "30MM";
        info.description = "One turret on the back and one on the belly. They pick their own targets; select them to pick for them.";
        info.targetRequirements.maxRange = Ff12Domain.TurretRangeM; // the turret takes its reach from here
        WeaponMount mount = Vx77Weapons.Turret(donor, holder, Ff12Domain.TurretMountKey, "FF-12 gun turret (30 mm)", info, Ff12Domain.TurretRounds, pitchAt, muzzleAt);
        mount.GearSafety = false;
        Vx77Weapons.Aim(mount, 360f, 90f, 60f, Ff12Domain.TurretDownDeg, Ff12Domain.TurretUpDeg);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        turret.targetAcquisitionMode = Turret.TargetAcquisitionMode.datalink; // as the Gigafly's: it looks for targets by itself
        turret.targetAssessmentInterval = 1f;
        turret.firingCones = new[] { new FiringCone { transform = mount.prefab.transform, coneAngle = 180f, exclusion = false } };
        return mount;
    }

    // It stands on the turret's roof looking straight up and bends its beam to any target above that horizon.
    private static WeaponMount LaserGun(WeaponMount donor, Transform holder)
    {
        WeaponInfo info = Object.Instantiate(donor.info);
        info.name = "WI_" + Ff12Domain.LaserMountKey;
        info.weaponName = "300 kW lasers";
        info.shortName = "LASER";
        info.description = "One on each turret, fed by the reactors. They burn missiles and thin skins; without air the beam loses nothing on the way but its focus.";
        info.targetRequirements.maxRange = Ff12Domain.LaserRangeM;
        info.targetRequirements.minAlignment = 180f;
        info.effectiveness.antiMissile = Mathf.Max(info.effectiveness.antiMissile, .9f);
        WeaponMount mount = Clone(donor, holder, Ff12Domain.LaserMountKey, info);
        foreach (Countermeasure other in mount.prefab.GetComponentsInChildren<Countermeasure>(true)) Object.DestroyImmediate(other);
        mount.countermeasure = mount.radar = false;
        Laser laser = mount.prefab.GetComponentInChildren<Laser>(true);
        laser.info = info;
        laser.vehicularPowerSupply = true;
        laser.considerAirDensity = false;
        laser.maxAngle = Ff12Domain.LaserHalfAngleDeg;
        laser.damageAtRange = AnimationCurve.Linear(0f, 1f, Ff12Domain.LaserRangeM, .2f);
        laser.transform.SetPositionAndRotation(mount.prefab.transform.position, mount.prefab.transform.rotation);
        if (laser.directionTransform != null) laser.directionTransform.position = laser.transform.position;
        if (laser.beamRenderer != null) laser.beamRenderer.transform.position = laser.transform.position;
        return Weigh(mount, "300 kW lasers", mount.ammo);
    }

    private static WeaponMount Clone(WeaponMount donor, Transform holder, string key, WeaponInfo info)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = key;
        mount.disabled = mount.isEventContent = false;
        mount.GearSafety = false;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = key;
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (MeshRenderer art in mount.prefab.GetComponentsInChildren<MeshRenderer>(true))
            if (!Array.Exists(mount.prefab.GetComponentsInChildren<Laser>(true), l => l.beamRenderer == art)) art.enabled = false;
        foreach (Collider hull in mount.prefab.GetComponentsInChildren<Collider>(true)) hull.enabled = false;
        return mount;
    }

    private static WeaponMount Weigh(WeaponMount mount, string label, int rounds)
    {
        mount.emptyMass = mount.emptyDrag = mount.emptyRCS = 0f; // the weapons' weight is in the ship's parts
        mount.Initialize();
        mount.mountName = label;
        mount.ammo = rounds;
        mount.mass = rounds * mount.info.massPerRound;
        mount.drag = 0f;
        return mount;
    }
}
