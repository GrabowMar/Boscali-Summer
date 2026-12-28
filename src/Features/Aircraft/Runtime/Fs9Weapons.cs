using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Gun pack, pylons and wingtip rails of the FS-9B, and its presets.</summary>
internal static class Fs9Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        foreach (BayDoor old in aircraft.GetComponentsInChildren<BayDoor>(true)) UnityEngine.Object.DestroyImmediate(old);
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        manager.hardpointSets = Array.ConvertAll(Fs9Domain.StoreSets, spec =>
        {
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.Mounts)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount != null && mount.prefab != null) options.Add(mount);
                else ModLog.WarnOnce("fs9-mount-" + key, "FS-9B: the game has no mount " + key + ".");
            }
            return new HardpointSet
            {
                name = spec.Name, weaponOptions = options, precludingHardpointSets = new List<byte>(),
                hardpoints = new List<Hardpoint>(Array.ConvertAll(spec.Anchors, anchor => Point(aircraft, nodes, anchor))),
            };
        });
        parameters.StandardLoadouts = Array.ConvertAll(Fs9Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(manager, p), FuelRatio = p.Fuel });
        parameters.DefaultPlayerLoadout = parameters.StandardLoadouts[0].loadout;
    }

    private static Hardpoint Point(Aircraft aircraft, Dictionary<string, Transform> nodes, string anchor)
    {
        Transform host = nodes[anchor];
        // Wing pylons are only there while something hangs on them; the centreline and the tips need none.
        Renderer pylon = null;
        if (nodes.TryGetValue(anchor.Replace("Hardpoint_", "Pylon_"), out Transform post) && post != host && post.TryGetComponent(out pylon))
            pylon.enabled = false;
        return new Hardpoint
        {
            transform = Fs76Template.Pivot(anchor + "_Mount", host, host.position, aircraft.transform.rotation), part = host.GetComponentInParent<UnitPart>(true),
            bayDoors = Array.Empty<BayDoor>(), BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = pylon == null ? Array.Empty<Hardpoint.HardpointPylon>()
                : new[] { new Hardpoint.HardpointPylon { cargo = false, mount = null, renderer = pylon } },
        };
    }

    private static Loadout Load(WeaponManager manager, Fs9Domain.Preset preset)
    {
        var mounts = new List<Loadout.Mount>();
        for (int i = 0; i < preset.Mounts.Length; i++)
        {
            string key = preset.Mounts[i];
            WeaponMount mount = key == null ? null : manager.hardpointSets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
            mounts.Add(mount != null ? Loadout.Mount.FromWeaponMountSafe(mount) : Loadout.Mount.Empty);
        }
        return new Loadout(mounts);
    }
}
