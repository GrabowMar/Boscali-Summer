using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The QV-7's one belly bay: a missile on each launcher, or one wide pack between them.</summary>
internal static class Qv7Weapons
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        AeroPart body = parts["Fuselage_Center"];
        Quaternion level = aircraft.transform.rotation;
        BayDoor Door(string side, float angle)
        {
            Transform panel = nodes["BayDoor_" + side], pivot = Qv7Template.Pivot("BayDoorPivot_" + side, body.transform, panel.position, level);
            panel.SetParent(pivot, true);
            BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
            door.hingeAngle = angle;
            door.openSpeed = door.closeSpeed = 1f / Qv7Domain.BayDoorSeconds;
            return door;
        }
        var doors = new[] { Door("L", -Qv7Domain.BayDoorDeg), Door("R", Qv7Domain.BayDoorDeg) };

        Vector3 left = nodes["Hardpoint_Bay_L"].position, right = nodes["Hardpoint_Bay_R"].position;
        Hardpoint Point(string name, Vector3 at) => new Hardpoint
        {
            transform = Qv7Template.Pivot(name + "_Mount", body.transform, at, level), part = body, bayDoors = doors, doorOpenDuration = Qv7Domain.BayDoorHoldSec,
            BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };
        HardpointSet Set(string name, Fs76Domain.Store[] stores, byte other, params Hardpoint[] points)
        {
            var options = new List<WeaponMount> { null };
            foreach (Fs76Domain.Store store in stores)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == store.Key);
                if (mount != null) options.Add(mount);
                else ModLog.WarnOnce("qv7-mount-" + store.Key, "QV-7: the game has no mount " + store.Key + ".");
            }
            return new HardpointSet
            {
                name = name, weaponOptions = options, precludingHardpointSets = new List<byte> { other },
                hardpoints = new List<Hardpoint>(points),
            };
        }

        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (manager == null) throw new InvalidOperationException("QV-7 donor has no weapon manager.");
        manager.hardpointSets = new[]
        {
            Set("Bay Launchers", Qv7Domain.RailStores, Qv7Domain.CentreSet, Point("Rail_L", left), Point("Rail_R", right)),
            Set("Bay Centre", Qv7Domain.CentreStores, Qv7Domain.RailSet, Point("Centre", (left + right) * .5f)),
        };

        Loadout Load(Qv7Domain.Preset preset)
        {
            Loadout.Mount Pick(int set, string key)
            {
                WeaponMount mount = key == null ? null : manager.hardpointSets[set].weaponOptions.Find(m => m != null && m.jsonKey == key);
                return mount != null ? Loadout.Mount.FromWeaponMountSafe(mount) : default;
            }
            return new Loadout(new List<Loadout.Mount> { Pick(Qv7Domain.RailSet, preset.Rail), Pick(Qv7Domain.CentreSet, preset.Centre) });
        }
        parameters.DefaultPlayerLoadout = Load(Qv7Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Qv7Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = 1f });
    }
}
