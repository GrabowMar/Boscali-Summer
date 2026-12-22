using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Stores of the FS-76: they ride on the inner face of one belly panel that turns over to bring them outside.</summary>
internal static class Fs76Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs76Flight flight)
    {
        AeroPart body = parts["Fuselage_M"];
        Quaternion level = aircraft.transform.rotation;
        Transform panel = nodes["BayDoor"], pivot = Fs76Template.Pivot("BayDoorPivot", body.transform, panel.position, level);
        panel.SetParent(pivot, true);
        BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = 180f;
        door.openSpeed = door.closeSpeed = 1f / Fs76Domain.DoorSeconds;
        flight.AddDoor(door);

        Hardpoint Point(string anchor)
        {
            // Shut, the panel holds its stores upside down inside the bay.
            Transform at = Fs76Template.Pivot(anchor + "_Mount", pivot, nodes[anchor].position, level * Quaternion.Euler(0f, 0f, 180f));
            return new Hardpoint
            {
                transform = at, part = body, bayDoors = new[] { door }, doorOpenDuration = 4f,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
        }
        HardpointSet Set(string name, string anchors, Fs76Domain.Store[] stores)
        {
            var options = new List<WeaponMount> { null };
            foreach (Fs76Domain.Store store in stores)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == store.Key);
                if (mount != null) options.Add(mount);
                else ModLog.WarnOnce("fs76-mount-" + store.Key, "FS-76: the game has no mount " + store.Key + ".");
            }
            return new HardpointSet
            {
                name = name, weaponOptions = options, precludingHardpointSets = new List<byte>(),
                hardpoints = new List<Hardpoint> { Point(anchors + "_L"), Point(anchors + "_R") },
            };
        }

        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        manager.hardpointSets = new[]
        {
            Set("Weapon Bay", "Hardpoint_Bay", Fs76Domain.BayStores),
            Set("Door Rails", "Hardpoint_Rail", Fs76Domain.RailStores),
        };

        Loadout Load(Fs76Domain.Preset preset)
        {
            Loadout.Mount Pick(int set, string key)
            {
                WeaponMount mount = manager.hardpointSets[set].weaponOptions.Find(m => m != null && m.jsonKey == key);
                return mount != null ? Loadout.Mount.FromWeaponMountSafe(mount) : default;
            }
            return new Loadout(new List<Loadout.Mount> { Pick(Fs76Domain.BaySet, preset.Bay), Pick(Fs76Domain.RailSet, preset.Rail) });
        }
        parameters.DefaultPlayerLoadout = Load(Fs76Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Fs76Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = 1f });
    }
}
