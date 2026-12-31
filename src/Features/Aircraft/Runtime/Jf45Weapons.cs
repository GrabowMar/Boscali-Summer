using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stations of the JF-45, all with the game's own stores: the gun in the port shoulder, the belly bay with missiles on two
/// launchers or bombs under its roof, six pylons that are only fitted when they carry something, and the wing tip rails.</summary>
internal static class Jf45Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Jf45Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_M"];
        var doors = new[] { Door(root, body, nodes["BayDoor_L"], -Jf45Domain.BayDoorDeg), Door(root, body, nodes["BayDoor_R"], Jf45Domain.BayDoorDeg) };

        Renderer Hidden(string node)
        {
            Renderer art = nodes[node].GetComponent<Renderer>();
            art.enabled = false; // the game shows it with a store on it
            return art;
        }
        Hardpoint Point(Transform at, BayDoor[] bay, Renderer pylon) => new Hardpoint
        {
            transform = at,
            part = at.GetComponentInParent<UnitPart>(true),
            bayDoors = bay,
            doorOpenDuration = 4f,
            Pylon = pylon,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = pylon != null
                ? new[] { new Hardpoint.HardpointPylon { renderer = pylon, mount = null, cargo = false } }
                : Array.Empty<Hardpoint.HardpointPylon>(),
        };
        Transform Mount(string name, Transform parent, Vector3 at) => Fs76Template.Pivot(name + "_Mount", parent, at, root.rotation);

        var sets = new HardpointSet[Jf45Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Jf45Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount == null) continue;
                options.Add(mount);
                if (i == Jf45Domain.GunSet) break; // the second one only stands in for the first
            }
            if (options.Count == 1) ModLog.WarnOnce("jf45-station-" + i, "JF-45: the game has no store for station " + spec.Name + ".");
            var set = sets[i] = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices), hardpoints = new List<Hardpoint>(),
            };
            if (i == Jf45Domain.GunSet)
            {
                set.hardpoints.Add(Point(Mount(spec.AnchorNode, parts["Fuselage_F"].transform, Breech(root, nodes[spec.AnchorNode].position, options)), Array.Empty<BayDoor>(), null));
                continue;
            }
            foreach (string side in new[] { "_L", "_R" })
            {
                float mirror = side == "_L" ? -1f : 1f;
                if (i == Jf45Domain.BaySet)
                    set.hardpoints.Add(Point(Mount(spec.AnchorNode + side, nodes["Launcher" + side],
                        nodes[spec.AnchorNode + side].position + root.up * Jf45Domain.RailRise), doors, Hidden("Launcher" + side)));
                else if (i == Jf45Domain.BombSet)
                    set.hardpoints.Add(Point(Mount(spec.AnchorNode + side, body.transform,
                        root.TransformPoint(new Vector3(mirror * Jf45Domain.BombX, Jf45Domain.BayRoof, Jf45Domain.BayZ))), doors, null));
                else
                {
                    Transform anchor = nodes[spec.AnchorNode + side];
                    set.hardpoints.Add(Point(Mount(anchor.name, anchor.GetComponentInParent<AeroPart>(true).transform, anchor.position),
                        Array.Empty<BayDoor>(), i == Jf45Domain.TipSet ? null : Hidden(spec.AnchorNode.Replace("Hardpoint_", "Pylon") + side)));
                }
            }
        }
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;

        var pylons = new List<Renderer>(6);
        foreach (string pylon in new[] { "PylonIn", "PylonMid", "PylonOut" })
            foreach (string side in new[] { "_L", "_R" }) pylons.Add(nodes[pylon + side].GetComponent<Renderer>());
        systems.BindStores(doors, pylons.ToArray());

        Loadout Load(Jf45Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                string key = preset.Keys[i];
                WeaponMount mount = key == null ? null
                    : i == Jf45Domain.GunSet && sets[i].weaponOptions.Count > 1 ? sets[i].weaponOptions[1]
                    : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        parameters.DefaultPlayerLoadout = Load(Jf45Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Jf45Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
    }

    // The game turns a bay door about its own forward axis.
    internal static BayDoor Door(Transform root, AeroPart body, Transform art, float angle, float speed = Jf45Domain.BayDoorSpeed)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Pivot", body.transform, art.position, root.rotation);
        art.SetParent(pivot, true);
        BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = door.closeSpeed = speed;
        return door;
    }

    // Where the gun's mount has to stand so that its muzzle comes out of the port in the model.
    internal static Vector3 Breech(Transform root, Vector3 port, List<WeaponMount> options)
    {
        GameObject mount = options.Count > 1 ? options[1].prefab : null;
        Gun gun = mount != null ? mount.GetComponentInChildren<Gun>(true) : null;
        if (gun == null || gun.muzzles == null || gun.muzzles.Length == 0 || gun.muzzles[0] == null) return port;
        return port - root.TransformDirection(mount.transform.InverseTransformPoint(gun.muzzles[0].position));
    }
}
