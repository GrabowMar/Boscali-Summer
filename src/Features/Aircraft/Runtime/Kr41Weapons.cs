using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stations of the KR-41, all with the game's own stores: the gun in the port shoulder, two launchers in the belly bay, two rails in
/// each side bay, and four pylons that are only fitted when they carry something.</summary>
internal static class Kr41Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Kr41Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_M"];
        AeroPart front = parts["Fuselage_F"];
        var doors = new[] { Door(root, body, nodes["BayDoor_L"], -Kr41Domain.BayDoorDeg), Door(root, body, nodes["BayDoor_R"], Kr41Domain.BayDoorDeg) };

        BayDoor[] sides = { Door(root, front, nodes["SideDoor_L"], -Kr41Domain.SideDoorDeg), Door(root, front, nodes["SideDoor_R"], Kr41Domain.SideDoorDeg) };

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

        var sets = new HardpointSet[Kr41Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Kr41Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount == null) continue;
                options.Add(mount);
                if (i == Kr41Domain.GunSet) break; // the second one only stands in for the first
            }
            if (options.Count == 1) ModLog.WarnOnce("kr41-station-" + i, "KR-41: the game has no store for station " + spec.Name + ".");
            var set = sets[i] = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices), hardpoints = new List<Hardpoint>(),
            };
            if (i == Kr41Domain.GunSet)
            {
                set.hardpoints.Add(Point(Mount(spec.AnchorNode, front.transform, Breech(root, nodes[spec.AnchorNode].position, options)), Array.Empty<BayDoor>(), null));
                continue;
            }
            foreach (string side in new[] { "_L", "_R" })
            {
                if (i == Kr41Domain.BaySet)
                    set.hardpoints.Add(Point(Mount(spec.AnchorNode + side, nodes["Launcher" + side],
                        nodes[spec.AnchorNode + side].position + root.up * Kr41Domain.RailRise), doors, Hidden("Launcher" + side)));
                else if (i == Kr41Domain.SideSet)
                    foreach (string rail in new[] { "Out", "In" })
                    {
                        Transform anchor = nodes[spec.AnchorNode + rail + side];
                        set.hardpoints.Add(Point(Mount(anchor.name, front.transform, anchor.position), new[] { sides[side == "_L" ? 0 : 1] }, null));
                    }
                else
                {
                    Transform anchor = nodes[spec.AnchorNode + side];
                    set.hardpoints.Add(Point(Mount(anchor.name, anchor.GetComponentInParent<AeroPart>(true).transform, anchor.position),
                        Array.Empty<BayDoor>(), Hidden(spec.AnchorNode.Replace("Hardpoint_", "Pylon") + side)));
                }
            }
        }
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;

        var pylons = new List<Renderer>(4);
        foreach (string pylon in new[] { "PylonIn", "PylonOut" })
            foreach (string side in new[] { "_L", "_R" }) pylons.Add(nodes[pylon + side].GetComponent<Renderer>());
        systems.BindStores(doors, sides, pylons.ToArray());

        Loadout Load(Kr41Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                string key = preset.Keys[i];
                WeaponMount mount = key == null ? null
                    : i == Kr41Domain.GunSet && sets[i].weaponOptions.Count > 1 ? sets[i].weaponOptions[1]
                    : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        parameters.DefaultPlayerLoadout = Load(Kr41Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Kr41Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
    }

    // The game turns a bay door about its own forward axis.
    private static BayDoor Door(Transform root, AeroPart body, Transform art, float angle)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Pivot", body.transform, art.position, root.rotation);
        art.SetParent(pivot, true);
        BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = door.closeSpeed = Kr41Domain.BayDoorSpeed;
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
