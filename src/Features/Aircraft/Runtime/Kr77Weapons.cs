using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Armament stations of the KR-77 Krechet: internal 30 mm shoulder gun, modular ventral cassette bay
/// (4x BVR AAM or 2x heavy strike/standoff stores behind +92 deg downward clam doors), twin side quick-draw IR bays
/// (swinging out 0.48 m on 4-bar trapezes), and 4 removable inner-delta Beast Mode pylons.
/// </summary>
internal static class Kr77Weapons
{
    private static readonly string[] VentralAamAnchors =
        { "Hardpoint_Ventral_1", "Hardpoint_Ventral_2", "Hardpoint_Ventral_3", "Hardpoint_Ventral_4" };

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Kr77Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart ventralBay = parts["WeaponBay_Ventral"];
        AeroPart sideL = parts["SideBay_L"], sideR = parts["SideBay_R"];

        // Ventral doors swing +92 deg downward; side bay doors swing +105 deg outward (about +Z on R, -Z on L).
        var ventralDoors = new[]
        {
            Door(root, ventralBay, nodes["BayVentral_Door_L"], -Kr77Domain.BayVentralDoorDeg),
            Door(root, ventralBay, nodes["BayVentral_Door_R"], Kr77Domain.BayVentralDoorDeg),
        };
        var sideDoorL = new[] { Door(root, sideL, nodes["SideBay_Door_L"], -Kr77Domain.BaySideDoorDeg) };
        var sideDoorR = new[] { Door(root, sideR, nodes["SideBay_Door_R"], Kr77Domain.BaySideDoorDeg) };

        Renderer OptionalPylon(string nodeName)
        {
            if (!nodes.TryGetValue(nodeName, out Transform t) || t == null) return null;
            Renderer art = t.GetComponent<Renderer>();
            if (art != null) art.enabled = false; // WeaponManager enables it when loaded
            return art;
        }

        Hardpoint Point(Transform at, BayDoor[] doors, Renderer pylon) => new Hardpoint
        {
            transform = at,
            part = at.GetComponentInParent<UnitPart>(true),
            bayDoors = doors,
            doorOpenDuration = 3.5f,
            Pylon = pylon,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = pylon != null
                ? new[] { new Hardpoint.HardpointPylon { renderer = pylon, mount = null, cargo = false } }
                : Array.Empty<Hardpoint.HardpointPylon>(),
        };

        Transform Mount(string name, Transform parent, Vector3 at) => Fs76Template.Pivot(name + "_Mount", parent, at, root.rotation);

        var pylonRenderers = new List<Renderer>(4);
        Renderer pylonInL = OptionalPylon("Pylon_In_L");
        Renderer pylonInR = OptionalPylon("Pylon_In_R");
        Renderer pylonOutL = OptionalPylon("Pylon_Out_L");
        Renderer pylonOutR = OptionalPylon("Pylon_Out_R");
        if (pylonInL != null) pylonRenderers.Add(pylonInL);
        if (pylonInR != null) pylonRenderers.Add(pylonInR);
        if (pylonOutL != null) pylonRenderers.Add(pylonOutL);
        if (pylonOutR != null) pylonRenderers.Add(pylonOutR);

        var sets = new HardpointSet[Kr77Domain.Stations.Length];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Kr77Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
                if (mount == null) continue;
                options.Add(mount);
                if (i == Kr77Domain.GunSet) break;
            }
            if (options.Count == 1) ModLog.WarnOnce("kr77-station-" + i, "KR-77: no stock mount found for station " + spec.Name + ".");

            var set = sets[i] = new HardpointSet
            {
                name = spec.Name,
                weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices),
                hardpoints = new List<Hardpoint>(),
            };

            if (i == Kr77Domain.GunSet)
            {
                Vector3 breech = Breech(root, nodes["GunPosition"].position, options);
                set.hardpoints.Add(Point(Mount("GunPosition", parts["LERX_R"].transform, breech), Array.Empty<BayDoor>(), null));
            }
            else if (i == Kr77Domain.VentralAamSet)
            {
                for (int k = 0; k < VentralAamAnchors.Length; k++)
                {
                    Transform anchor = nodes[VentralAamAnchors[k]];
                    set.hardpoints.Add(Point(Mount(anchor.name, ventralBay.transform, anchor.position), ventralDoors, null));
                }
            }
            else if (i == Kr77Domain.VentralHeavySet)
            {
                foreach (float side in new[] { -1f, 1f })
                {
                    string tag = side < 0f ? "L" : "R";
                    Vector3 pos = root.TransformPoint(new Vector3(side * Kr77Domain.VentralHeavyX, Kr77Domain.VentralBayY, Kr77Domain.VentralBayZ));
                    set.hardpoints.Add(Point(Mount("VentralHeavy_" + tag, ventralBay.transform, pos), ventralDoors, null));
                }
            }
            else if (i == Kr77Domain.SideBaySet)
            {
                Transform trapL = nodes.TryGetValue("SideBay_Trapeze_L", out Transform tl) && tl != null ? tl : sideL.transform;
                Transform trapR = nodes.TryGetValue("SideBay_Trapeze_R", out Transform tr) && tr != null ? tr : sideR.transform;
                set.hardpoints.Add(Point(Mount("Hardpoint_Side_L", trapL, nodes["Hardpoint_Side_L"].position), sideDoorL, null));
                set.hardpoints.Add(Point(Mount("Hardpoint_Side_R", trapR, nodes["Hardpoint_Side_R"].position), sideDoorR, null));
            }
            else if (i == Kr77Domain.InnerPylonSet)
            {
                set.hardpoints.Add(Point(Mount("Hardpoint_Ext_Fixed_0", parts["Wing_InnerDelta_L"].transform, nodes["Hardpoint_Ext_Fixed_0"].position), Array.Empty<BayDoor>(), pylonInL));
                set.hardpoints.Add(Point(Mount("Hardpoint_Ext_Fixed_2", parts["Wing_InnerDelta_R"].transform, nodes["Hardpoint_Ext_Fixed_2"].position), Array.Empty<BayDoor>(), pylonInR));
            }
            else if (i == Kr77Domain.OuterPylonSet)
            {
                set.hardpoints.Add(Point(Mount("Hardpoint_Ext_Fixed_1", parts["Wing_InnerDelta_L"].transform, nodes["Hardpoint_Ext_Fixed_1"].position), Array.Empty<BayDoor>(), pylonOutL));
                set.hardpoints.Add(Point(Mount("Hardpoint_Ext_Fixed_3", parts["Wing_InnerDelta_R"].transform, nodes["Hardpoint_Ext_Fixed_3"].position), Array.Empty<BayDoor>(), pylonOutR));
            }
        }

        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = sets;
        systems.BindStores(ventralDoors, new[] { sideDoorL[0], sideDoorR[0] }, pylonRenderers.ToArray());

        Loadout Load(Kr77Domain.Preset preset)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                string key = preset.Keys[i];
                WeaponMount mount = key == null ? null
                    : i == Kr77Domain.GunSet && sets[i].weaponOptions.Count > 1 ? sets[i].weaponOptions[1]
                    : sets[i].weaponOptions.Find(m => m != null && m.jsonKey == key);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }

        parameters.DefaultPlayerLoadout = Load(Kr77Domain.Presets[0]);
        parameters.StandardLoadouts = Array.ConvertAll(Kr77Domain.Presets,
            p => new StandardLoadout { Name = p.Name, loadout = Load(p), FuelRatio = p.Fuel });
    }

    // BayDoor turns about its own local forward (+Z) axis.
    private static BayDoor Door(Transform root, AeroPart host, Transform art, float angleDeg)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Pivot", host.transform, art.position, root.rotation);
        art.SetParent(pivot, true);
        BayDoor door = pivot.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angleDeg;
        door.openSpeed = door.closeSpeed = Kr77Domain.BayDoorSpeed;
        return door;
    }

    private static Vector3 Breech(Transform root, Vector3 port, List<WeaponMount> options)
    {
        GameObject mount = options.Count > 1 ? options[1].prefab : null;
        Gun gun = mount != null ? mount.GetComponentInChildren<Gun>(true) : null;
        if (gun == null || gun.muzzles == null || gun.muzzles.Length == 0 || gun.muzzles[0] == null) return port;
        return port - root.TransformDirection(mount.transform.InverseTransformPoint(gun.muzzles[0].position));
    }
}
