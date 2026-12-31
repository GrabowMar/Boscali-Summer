using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stations of the FS-83, all with the game's own stores: the gun in the shoulder and four rails side by side in the belly bay;
/// and the docks its drones ride on.</summary>
internal static class Fs83Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs83Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_M"];
        var doors = new[] { Door(root, body, nodes["BayDoor_L"], -Fs83Domain.BayDoorDeg), Door(root, body, nodes["BayDoor_R"], Fs83Domain.BayDoorDeg) };

        Hardpoint Point(Transform at, BayDoor[] bay) => new Hardpoint
        {
            transform = at,
            part = at.GetComponentInParent<UnitPart>(true),
            bayDoors = bay,
            doorOpenDuration = 4f,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };
        Transform Mount(string name, Transform parent, Vector3 at) => Fs76Template.Pivot(name + "_Mount", parent, at, root.rotation);

        var sets = new HardpointSet[Fs83Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Fs83Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = key == Fs83Domain.DronePairKey ? Fs83dTemplate.Pair : encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount == null) continue;
                options.Add(mount);
                if (i == Fs83Domain.GunSet) break; // the second one only stands in for the first
            }
            if (options.Count == 1) ModLog.WarnOnce("fs83-station-" + i, "FS-83: the game has no store for station " + spec.Name + ".");
            var set = sets[i] = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices), hardpoints = new List<Hardpoint>(),
            };
            if (i == Fs83Domain.GunSet)
            {
                set.hardpoints.Add(Point(Mount(spec.AnchorNode, parts["Fuselage_F"].transform, Breech(root, nodes[spec.AnchorNode].position, options)), Array.Empty<BayDoor>()));
                continue;
            }
            bool dock = i >= Fs83Domain.BackSet;
            foreach (string side in new[] { "_L", "_R" })
            {
                Transform node = nodes[spec.AnchorNode + side];
                set.hardpoints.Add(!dock ? Point(Mount(spec.AnchorNode + side, body.transform, node.position), doors)
                    : Point(Fs76Template.Pivot(spec.AnchorNode + side + "_Mount", parts[(i == Fs83Domain.BackSet ? "BackMount" : "DockTip") + side].transform, node.position, node.rotation), Array.Empty<BayDoor>()));
            }
        }
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;

        systems.BindStores(doors);

        Loadout Load(Jf45Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                string key = preset.Keys[i];
                WeaponMount mount = key == null ? null
                    : i == Fs83Domain.GunSet && sets[i].weaponOptions.Count > 1 ? sets[i].weaponOptions[1]
                    : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        parameters.DefaultPlayerLoadout = Load(Fs83Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Fs83Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
    }

    // The game turns a bay door about its own forward axis.
    private static BayDoor Door(Transform root, AeroPart body, Transform art, float angle)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Pivot", body.transform, art.position, root.rotation);
        art.SetParent(pivot, true);
        BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = door.closeSpeed = Fs83Domain.BayDoorSpeed;
        return door;
    }

    // Where the gun's mount has to stand so that its muzzle comes out of the port in the model.
    private static Vector3 Breech(Transform root, Vector3 port, List<WeaponMount> options)
    {
        GameObject mount = options.Count > 1 ? options[1].prefab : null;
        Gun gun = mount != null ? mount.GetComponentInChildren<Gun>(true) : null;
        if (gun == null || gun.muzzles == null || gun.muzzles.Length == 0 || gun.muzzles[0] == null) return port;
        return port - root.TransformDirection(mount.transform.InverseTransformPoint(gun.muzzles[0].position));
    }
}
