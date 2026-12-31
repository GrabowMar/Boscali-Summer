using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stations of the Dagger, with the game's own stores: the gun, and in each shoulder bay three interceptors or one torpedo on a rail
/// that rises through the open door.</summary>
internal static class Sf92Weapons
{
    internal static BayDoor[] Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_M"];
        var doors = new[]
        {
            Jf45Weapons.Door(root, body, nodes["BayDoor_L"], Sf92Domain.BayDoorDeg, Sf92Domain.BayDoorSpeed),
            Jf45Weapons.Door(root, body, nodes["BayDoor_R"], -Sf92Domain.BayDoorDeg, Sf92Domain.BayDoorSpeed),
        };
        Hardpoint Point(string name, Transform parent, Vector3 at, params BayDoor[] bay)
        {
            Transform mount = Fs76Template.Pivot(name + "_Mount", parent, at, root.rotation);
            return new Hardpoint
            {
                transform = mount, part = mount.GetComponentInParent<UnitPart>(true), bayDoors = bay, doorOpenDuration = 4f,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(), pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
        }

        var sets = new HardpointSet[Sf92Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Sf92Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount == null) continue;
                options.Add(mount);
                if (i == Sf92Domain.GunSet) break; // the second one only stands in for the first
            }
            if (options.Count == 1) ModLog.WarnOnce("sf92-station-" + i, "SF-92: the game has no store for station " + spec.Name + ".");
            var set = sets[i] = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices), hardpoints = new List<Hardpoint>(),
            };
            Transform anchor = nodes[spec.AnchorNode];
            if (i == Sf92Domain.GunSet)
            {
                set.hardpoints.Add(Point(spec.AnchorNode, parts["Fuselage_F"].transform, Jf45Weapons.Breech(root,
                    anchor.position + root.forward * Sf92Domain.MuzzleAhead, options)));
                continue;
            }
            bool port = i is Sf92Domain.MissilesL or Sf92Domain.TorpedoL;
            for (int row = 0; row < Sf92Domain.Rows(i); row++)
                set.hardpoints.Add(Point(spec.AnchorNode + i + row, anchor, root.TransformPoint(new Vector3((port ? -1f : 1f) * Sf92Domain.BayX,
                    Sf92Domain.RowHeight(i, row), Sf92Domain.BayZ)), doors[port ? 0 : 1]));
        }
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;

        Loadout Load(Jf45Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                string key = preset.Keys[i];
                WeaponMount mount = key == null ? null
                    : i == Sf92Domain.GunSet && sets[i].weaponOptions.Count > 1 ? sets[i].weaponOptions[1] // whichever gun this game has
                    : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        parameters.DefaultPlayerLoadout = Load(Sf92Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Sf92Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
        return doors;
    }
}
