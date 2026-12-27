using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The KM-24's 12.7 mm chin gun, cloned from the game's 30 mm turret, its troop bay, pylons and wingtip rails with four presets.</summary>
internal static class Km24Weapons
{
    private const float DoorSpeed = .7f;
    private const float DoorHoldSec = 6f;

    private static WeaponMount chin;

    internal static WeaponInfo ChinInfo => chin != null ? chin.info : null;

    internal static bool IsSpecialMount(WeaponMount mount) => mount != null && mount.jsonKey == Km24Domain.ChinMountKey;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (chin == null) return;
        if (!encyclopedia.weaponMounts.Contains(chin)) encyclopedia.weaponMounts.Add(chin);
        if (!encyclopedia.IndexLookup.Contains(chin))
        {
            ((INetworkDefinition)chin).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(chin);
        }
        Encyclopedia.WeaponLookup[chin.jsonKey] = chin;
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        if (chin == null) return;
        if (encyclopedia != null)
        {
            encyclopedia.weaponMounts.Remove(chin);
            AirframePrefabBank.DropNetworkIndex(encyclopedia, chin);
        }
        Encyclopedia.WeaponLookup.Remove(chin.jsonKey);
        if (chin.info != null) Object.Destroy(chin.info);
        if (chin.prefab != null && chin.prefab.transform.parent == AirframePrefabBank.Root) Object.Destroy(chin.prefab);
        Object.Destroy(chin);
        chin = null;
    }

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes, Km24Systems systems)
    {
        WeaponMount donor = Vx77Weapons.Find(encyclopedia, Km24Domain.ChinDonorMountKey);
        if (donor == null) donor = Vx77Weapons.Find(encyclopedia, Km24Domain.ChinDonorFallbackKey);
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (donor == null || donor.prefab == null || donor.info == null || manager == null)
            throw new InvalidOperationException("KM-24 has no chin turret donor or no weapon manager.");

        // The mount stands on an anchor that never turns; the art follows the turret (Km24Systems).
        Transform anchor = Vx77Weapons.Anchor(nodes["ChinTurret_Yaw"]);
        WeaponInfo info = Object.Instantiate(donor.info);
        info.name = "WI_" + Km24Domain.ChinMountKey;
        info.weaponName = "12.7 mm chin gun";
        info.shortName = "12.7MM";
        info.description = "Four barrels and 1,470 rounds. It keeps heads down while the squad gets out; armour laughs at it.";
        info.muzzleVelocity = Km24Domain.ChinMuzzleVelocity;
        info.pierceDamage *= Km24Domain.ChinPierceShare;
        info.blastDamage *= Km24Domain.ChinBlastShare;
        info.massPerRound = Km24Domain.ChinRoundKg;
        info.targetRequirements.maxRange = Km24Domain.ChinRangeM; // the turret takes its reach from here
        chin = Vx77Weapons.Turret(donor, aircraft.transform.parent, Km24Domain.ChinMountKey, "KM-24 chin gun (12.7 mm)", info, Km24Domain.ChinRounds,
            anchor.InverseTransformPoint(nodes["ChinTurret_Pitch"].position), anchor.InverseTransformPoint(nodes["GunMuzzle"].position));
        chin.GearSafety = false;
        chin.prefab.GetComponentInChildren<Gun>(true).fireRate = Km24Domain.ChinRpm;
        Vx77Weapons.Aim(chin, Km24Domain.ChinArcDeg, 90f, 60f, Km24Domain.ChinDownDeg, Km24Domain.ChinUpDeg);

        Register(encyclopedia);
        Stations(encyclopedia, manager, parameters, nodes, systems, anchor);
    }

    private static void Stations(Encyclopedia encyclopedia, WeaponManager manager, AircraftParameters parameters,
        Dictionary<string, Transform> nodes, Km24Systems systems, Transform chinAnchor)
    {
        // Split doors on both sides of the bay: the upper half swings up, the lower one down and becomes the step.
        var doors = new List<BayDoor>(4);
        foreach (string side in new[] { "_L", "_R" })
        {
            float mirror = side == "_L" ? -1f : 1f;
            doors.Add(Door(nodes["Door_Upper" + side], Km24Domain.DoorUpperDeg * mirror));
            doors.Add(Door(nodes["Door_Lower" + side], -Km24Domain.DoorLowerDeg * mirror));
        }
        BayDoor[] bay = doors.ToArray();
        systems.BindTroopDoors(bay);

        var sets = new HardpointSet[Km24Domain.StationCount];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Km24Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = key == Km24Domain.ChinMountKey ? chin : Vx77Weapons.Find(encyclopedia, key);
                if (mount != null && mount.prefab != null) options.Add(mount);
            }
            var set = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(), hardpoints = new List<Hardpoint>(),
            };
            void Add(Transform at, BayDoor[] behind) => set.hardpoints.Add(new Hardpoint
            {
                transform = at,
                part = at.GetComponentInParent<UnitPart>(true),
                bayDoors = behind,
                doorOpenDuration = DoorHoldSec,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
            if (i == Km24Domain.ChinStation) Add(chinAnchor, Array.Empty<BayDoor>());
            else if (i == Km24Domain.TroopStation) Add(Squad(nodes), bay);
            else
                foreach (string side in new[] { "_L", "_R" })
                {
                    if (i != Km24Domain.TipStation) Add(nodes[spec.AnchorNode + side], Array.Empty<BayDoor>());
                    else
                        for (int rail = 0; rail < 2; rail++) Add(nodes[spec.AnchorNode + side + "_" + rail], Array.Empty<BayDoor>());
                }
            sets[i] = set;
        }
        manager.hardpointSets = sets;

        var presets = new List<StandardLoadout>(Km24Domain.Presets.Length);
        foreach ((string name, float fuel, string[] keys) in Km24Domain.Presets)
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount mount = Pick(sets[i].weaponOptions, keys[i]);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            presets.Add(new StandardLoadout { Name = name, loadout = new Loadout(mounts), FuelRatio = fuel / Km24Domain.FuelInternalKg });
        }
        parameters.StandardLoadouts = presets.ToArray();
        parameters.DefaultPlayerLoadout = presets[0].loadout;
    }

    // A store that another module brings along may be missing: then the station takes the next one of its kind.
    private static WeaponMount Pick(List<WeaponMount> options, string key)
    {
        if (key == null) return null;
        WeaponMount found = options.Find(o => o != null && o.jsonKey == key);
        if (found != null) return found;
        string kind = key.StartsWith("Rocket", StringComparison.Ordinal) ? "Rocket" : key.StartsWith("AGM1", StringComparison.Ordinal) ? "AGM1" : null;
        return kind == null ? null : options.Find(o => o != null && o.jsonKey.StartsWith(kind, StringComparison.Ordinal));
    }

    // The squad leaves through the starboard door, clear of the wheel.
    private static Transform Squad(Dictionary<string, Transform> nodes)
    {
        Transform door = nodes["Door_Lower_R"], room = nodes["Cabin_Interior"];
        return Fs76Template.Pivot("SquadExit", room.parent, door.position + room.parent.up * .3f + room.parent.right * .25f, room.parent.rotation);
    }

    private static BayDoor Door(Transform node, float angle)
    {
        BayDoor door = node.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = door.closeSpeed = DoorSpeed;
        return door;
    }
}
