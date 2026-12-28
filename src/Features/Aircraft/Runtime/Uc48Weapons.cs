using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Hold, door guns and pylons of the UC-48, and its presets.</summary>
internal static class Uc48Weapons
{
    private const float RampHoldSeconds = 20f;

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        foreach (BayDoor old in aircraft.GetComponentsInChildren<BayDoor>(true)) UnityEngine.Object.DestroyImmediate(old);
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        BayDoor ramp = TailRamp(encyclopedia, aircraft, nodes);

        manager.hardpointSets = Array.ConvertAll(Uc48Domain.StoreSets, spec =>
        {
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.Mounts)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount != null && mount.prefab != null) options.Add(mount);
                else ModLog.WarnOnce("uc48-mount-" + key, "UC-48: the game has no mount " + key + ".");
            }
            return new HardpointSet
            {
                name = spec.Name, weaponOptions = options, precludingHardpointSets = new List<byte>(),
                hardpoints = new List<Hardpoint>(Array.ConvertAll(spec.Anchors, anchor => Point(aircraft, nodes, anchor, ramp))),
            };
        });
        HardpointSet hold = manager.hardpointSets[Uc48Domain.HoldSet];
        hold.dimensions = new Vector3(Uc48Domain.HoldWidth, Uc48Domain.HoldHeight, Uc48Domain.HoldLength);
        hold.massLimit = Uc48Domain.HoldKg;
        Transform floor = nodes["Hold_Floor"], view = Fs76Template.Pivot("HoldView", floor, floor.position + new Vector3(2.6f, 2.2f, -8f), Quaternion.identity);
        view.LookAt(floor.position, aircraft.transform.up);
        hold.hardpoints[0].editorCameraPoint = view;
        manager.hardpointSets[Uc48Domain.OuterRightSet].SymmetryWithPrev = true;

        parameters.StandardLoadouts = Array.ConvertAll(Uc48Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(manager, p), FuelRatio = p.Fuel });
        parameters.DefaultPlayerLoadout = parameters.StandardLoadouts[0].loadout;
    }

    private static Hardpoint Point(Aircraft aircraft, Dictionary<string, Transform> nodes, string anchor, BayDoor ramp)
    {
        Transform at = nodes[anchor];
        // Pylons and gun posts are only there while something hangs on them.
        Renderer post = null;
        bool hold = anchor == "Hold_Floor";
        if (!hold)
        {
            post = nodes[anchor.Replace("Hardpoint_Door", "DoorGunMount").Replace("Hardpoint_", "Pylon_")].GetComponent<Renderer>();
            post.enabled = false;
        }
        return new Hardpoint
        {
            transform = at, part = at.GetComponentInParent<UnitPart>(true),
            bayDoors = hold ? new[] { ramp } : Array.Empty<BayDoor>(), doorOpenDuration = hold ? RampHoldSeconds : 0f,
            BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = hold ? Array.Empty<Hardpoint.HardpointPylon>()
                : new[] { new Hardpoint.HardpointPylon { cargo = false, mount = null, renderer = post } },
        };
    }

    // Only the clock and the sound of the tail: Uc48Flight moves its door, legs and ramp in turn.
    private static BayDoor TailRamp(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform host = Fs76Template.Pivot("TailRamp", nodes["Ramp"].parent, nodes["Ramp"].position, aircraft.transform.rotation);
        BayDoor door = host.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = 0f;
        door.openSpeed = door.closeSpeed = 1f / Uc48Domain.RampSeconds;
        AircraftDefinition jet = encyclopedia.aircraft.Find(d => d != null && d.jsonKey == Uc48Domain.RampDonorKey);
        CargoRamp stock = jet != null && jet.unitPrefab != null ? jet.unitPrefab.GetComponentInChildren<CargoRamp>(true) : null;
        if (stock == null || stock.doorAudioSource == null) return door;
        door.doorAudioSource = MegaplaneStores.CopySound(stock.doorAudioSource, host.gameObject, 1f);
        door.openStartSound = stock.openStartSound;
        door.closeStartSound = stock.closeStartSound;
        return door;
    }

    private static Loadout Load(WeaponManager manager, Uc48Domain.Preset preset)
    {
        Loadout.Mount Pick(int set, string key)
        {
            WeaponMount mount = manager.hardpointSets[set].weaponOptions.Find(m => m != null && m.jsonKey == key);
            if (mount == null) return Loadout.Mount.Empty;
            return key == Uc48Domain.CargoMount ? new Loadout.Mount(mount, new CargoLoad(new List<string>(preset.Cargo))) : Loadout.Mount.FromWeaponMountSafe(mount);
        }
        return new Loadout(new List<Loadout.Mount>
        {
            Pick(Uc48Domain.HoldSet, preset.Hold), Pick(Uc48Domain.DoorSet, preset.Doors), Pick(Uc48Domain.InnerSet, preset.Inner),
            Pick(Uc48Domain.OuterLeftSet, preset.Outer), Pick(Uc48Domain.OuterRightSet, preset.Outer),
        });
    }

    /// <summary>A preset the AI can use and its side may carry, or null.</summary>
    internal static StandardLoadout ForAi(AircraftDefinition definition, FactionHQ hq)
    {
        StandardLoadout[] all = definition.aircraftParameters.StandardLoadouts;
        WeaponManager manager = definition.unitPrefab.GetComponent<Aircraft>().weaponManager;
        var fit = new List<StandardLoadout>(all.Length);
        for (int i = 0; i < all.Length; i++)
            if (Uc48Domain.Presets[i].FlownByAi && all[i].AllowedByHQ(manager, hq)) fit.Add(all[i]);
        return fit.Count > 0 ? fit[UnityEngine.Random.Range(0, fit.Count)] : null;
    }
}
