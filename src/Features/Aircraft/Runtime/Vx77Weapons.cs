using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The VX-77's own guns (chin, belly, sponson noses, tail), cloned from the game's 30 mm chin turret, and its ten stations with their presets.</summary>
internal static class Vx77Weapons
{
    private const string ChinDonorInfo = "Gun30mm_Chaingun_Turret";
    private const float RailRangeM = 20000f;
    private const float BayDoorSpeed = 2f;
    private const float BayDoorHoldSec = 4.5f;

    private static WeaponMount chin, rail, nose, tail;

    internal static WeaponInfo ChinInfo => chin != null ? chin.info : null;
    internal static WeaponInfo RailInfo => rail != null ? rail.info : null;
    internal static WeaponInfo NoseInfo => nose != null ? nose.info : null;
    internal static WeaponInfo TailInfo => tail != null ? tail.info : null;

    internal static bool IsSpecialMount(WeaponMount mount) =>
        mount != null && (mount.jsonKey == Vx77Domain.ChinMountKey || mount.jsonKey == Vx77Domain.RailMountKey ||
                          mount.jsonKey == Vx77Domain.NoseMountKey || mount.jsonKey == Vx77Domain.TailMountKey);

    internal static void Register(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in new[] { chin, rail, nose, tail })
        {
            if (mount == null) continue;
            if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
            if (!encyclopedia.IndexLookup.Contains(mount))
            {
                ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(mount);
            }
            Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
        }
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in new[] { chin, rail, nose, tail })
        {
            if (mount == null) continue;
            if (encyclopedia != null)
            {
                encyclopedia.weaponMounts.Remove(mount);
                AirframePrefabBank.DropNetworkIndex(encyclopedia, mount);
            }
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
            if (mount.info != null) Object.Destroy(mount.info);
            if (mount.prefab != null && mount.prefab.transform.parent == AirframePrefabBank.Root)
                Object.Destroy(mount.prefab);
            Object.Destroy(mount);
        }
        chin = rail = nose = tail = null;
    }

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Vx77Systems systems)
    {
        WeaponMount donor = Find(encyclopedia, Vx77Domain.ChinDonorMountKey);
        if (donor == null) donor = Find(encyclopedia, Vx77Domain.ChinDonorFallbackKey);
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (donor == null || donor.prefab == null || donor.info == null || manager == null)
            throw new InvalidOperationException("VX-77 has no chin turret donor (" + ChinDonorInfo + ") or weapon manager.");
        Transform holder = aircraft.transform.parent;

        // The mounts stand on anchors that never turn; the art (and on the rail, the lift) follows the turret.
        Transform chinAnchor = Anchor(nodes["Chin_Yaw"]), railAnchor = Anchor(nodes["Gun_Train"]);
        Vector3 From(Transform anchor, string node) => anchor.InverseTransformPoint(nodes[node].position);

        WeaponInfo chinInfo = Object.Instantiate(donor.info);
        chinInfo.name = "WI_" + Vx77Domain.ChinMountKey;
        chinInfo.weaponName = "30 mm chin gun";
        chinInfo.shortName = "30MM";
        chinInfo.muzzleVelocity = Vx77Domain.ChinMuzzleVelocity;
        chin = Turret(donor, holder, Vx77Domain.ChinMountKey, "VX-77 chin gun (30 mm)", chinInfo, Vx77Domain.ChinRounds,
            From(chinAnchor, "Chin_Pitch"), From(chinAnchor, "Muzzle_Chin"));
        chin.GearSafety = false; // the only gun that works with the wheels down
        Gun chinGun = chin.prefab.GetComponentInChildren<Gun>(true);
        chinGun.fireRate = Vx77Domain.ChinRpm;
        Aim(chin, Vx77Domain.ChinArcDeg, 90f, 60f, Vx77Domain.ChinDownDeg, Vx77Domain.ChinUpDeg);

        (Gun stockRail, Gun naval) = ShipGuns(encyclopedia);
        WeaponInfo basis = stockRail != null ? stockRail.info : donor.info;
        WeaponInfo railInfo = MegaplaneGuns.Railify(basis, "WI_" + Vx77Domain.RailMountKey, "Belly railgun", "RAIL",
            "A 3.5 kg slug at 2,000 m/s, one every six seconds on all four engines. It fires only with the wheels up and the launcher lowered.",
            Vx77Domain.RailMuzzleVelocity, 1800f / Mathf.Max(1f, basis.pierceDamage), 5f / Mathf.Max(.1f, basis.blastDamage),
            Vx77Domain.RailIntervalSec, RailRangeM, .8f);
        railInfo.massPerRound = Vx77Domain.RailSlugKg;
        rail = Turret(donor, holder, Vx77Domain.RailMountKey, "VX-77 belly railgun", railInfo, Vx77Domain.RailRounds,
            From(railAnchor, "Gun_Elev"), From(railAnchor, "Muzzle_Railgun"));
        Gun railGun = rail.prefab.GetComponentInChildren<Gun>(true);
        MegaplaneGuns.LoadRails(railGun, railInfo);
        MegaplaneRailShot.Fit(railGun, stockRail, naval, railGun.muzzles[0], false);
        railGun.fireRate = 60f / Vx77Domain.RailIntervalSec;
        railGun.bulletSpread = .02f;
        railGun.heatEnabled = false;
        railGun.recoilImpulse = Vx77Domain.RailRecoilImpulse;
        Aim(rail, Vx77Domain.RailArcDeg, 30f, 20f, Vx77Domain.RailDownDeg, Vx77Domain.RailUpDeg);

        // The cannon's mount hangs on both sponsons; its places are measured on the left one and are the same on the right.
        WeaponInfo noseInfo = LightInfo(donor.info, Vx77Domain.NoseMountKey, "20 mm nose cannons", "20MM", Vx77Domain.NoseMuzzleVelocity);
        nose = Turret(donor, holder, Vx77Domain.NoseMountKey, "VX-77 nose cannon (20 mm)", noseInfo, Vx77Domain.NoseRounds,
            Vector3.zero, nodes["Hardpoint_Nose_L"].InverseTransformPoint(nodes["Muzzle_Nose_L"].position));
        nose.prefab.GetComponentInChildren<Gun>(true).fireRate = Vx77Domain.NoseRpm;
        Aim(nose, Vx77Domain.NoseArcDeg, 30f, 30f, Vx77Domain.NoseArcDeg, Vx77Domain.NoseArcDeg);

        Transform tailAnchor = Anchor(nodes["Tail_Yaw"]);
        tailAnchor.localRotation *= Quaternion.Euler(0f, 180f, 0f); // the turret's "ahead" is the aircraft's aft
        WeaponInfo tailInfo = LightInfo(donor.info, Vx77Domain.TailMountKey, "20 mm tail gun", "TAIL", Vx77Domain.TailMuzzleVelocity);
        tail = Turret(donor, holder, Vx77Domain.TailMountKey, "VX-77 tail gun (2 x 20 mm)", tailInfo, Vx77Domain.TailRounds,
            From(tailAnchor, "Tail_Pitch"), From(tailAnchor, "Muzzle_Tail"));
        tail.prefab.GetComponentInChildren<Gun>(true).fireRate = Vx77Domain.TailRpm;
        Aim(tail, Vx77Domain.TailArcDeg, 120f, 90f, Vx77Domain.TailDownDeg, Vx77Domain.TailUpDeg);

        Register(encyclopedia);
        Stations(encyclopedia, manager, parameters, nodes, systems, chinAnchor, railAnchor, tailAnchor);
    }

    /// <summary>The ships' railgun and 127 mm gun, whose sounds and muzzle effects a rail shot is made of.</summary>
    internal static (Gun rail, Gun naval) ShipGuns(Encyclopedia encyclopedia)
    {
        Gun stockRail = null, naval = null;
        foreach (ShipDefinition ship in encyclopedia.ships)
        {
            if (ship == null || ship.unitPrefab == null) continue;
            foreach (Gun gun in ship.unitPrefab.GetComponentsInChildren<Gun>(true))
            {
                if (gun.info == null) continue;
                if (stockRail == null && gun.info.name == "Railgun1") stockRail = gun;
                if (naval == null && gun.info.name == "Gun127mm_Guided_Naval") naval = gun;
            }
        }
        return (stockRail, naval);
    }

    private static WeaponInfo LightInfo(WeaponInfo donor, string key, string label, string shortName, float velocity)
    {
        WeaponInfo info = Object.Instantiate(donor);
        info.name = "WI_" + key;
        info.weaponName = label;
        info.shortName = shortName;
        info.muzzleVelocity = velocity;
        info.pierceDamage = donor.pierceDamage * Vx77Domain.LightRoundPierce;
        info.blastDamage = donor.blastDamage * Vx77Domain.LightRoundBlast;
        info.massPerRound = donor.massPerRound * .3f;
        return info;
    }

    internal static Transform Anchor(Transform node)
    {
        var anchor = new GameObject(node.name + "_Mount").transform;
        anchor.SetParent(node.parent, false);
        anchor.SetPositionAndRotation(node.position, node.rotation);
        return anchor;
    }

    internal static WeaponMount Turret(WeaponMount donor, Transform holder, string key, string label, WeaponInfo info, int rounds,
        Vector3 pitchAt, Vector3 muzzleAt)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = key;
        mount.disabled = mount.isEventContent = false;
        mount.turret = true;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = key;
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Renderer renderer in mount.prefab.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        foreach (Collider collider in mount.prefab.GetComponentsInChildren<Collider>(true)) collider.enabled = false;

        Gun gun = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        Vector3 origin = mount.prefab.transform.position;
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
        turret.elevationTransform = elevation;
        turret.transform.position = origin;
        elevation.position = origin + pitchAt;
        var exit = new GameObject(key + "_Muzzle").transform;
        exit.SetParent(elevation, false);
        exit.SetPositionAndRotation(origin + muzzleAt, Quaternion.identity);
        gun.muzzles = new[] { exit };
        foreach (ParticleSystem particles in gun.muzzleParticles ?? Array.Empty<ParticleSystem>())
        {
            if (particles == null) continue;
            particles.transform.SetParent(exit, false);
            particles.transform.localPosition = Vector3.zero;
            foreach (ParticleSystemRenderer renderer in particles.GetComponentsInChildren<ParticleSystemRenderer>(true)) renderer.enabled = true;
        }
        gun.info = info;
        gun.muzzleVelocity = info.muzzleVelocity;
        gun.magazineCapacity = rounds;
        gun.magazines = 0;
        foreach (WeaponStation station in turret.weaponStations ?? Array.Empty<WeaponStation>())
            if (station != null) station.WeaponInfo = info;

        mount.emptyMass = 0f; // the launchers' weight is in the airframe's parts
        mount.emptyDrag = 0f;
        mount.emptyRCS = 0f;
        mount.Initialize();
        mount.mountName = label;
        mount.ammo = rounds;
        mount.mass = rounds * info.massPerRound;
        mount.drag = 0f;
        return mount;
    }

    internal static void Aim(WeaponMount mount, float arc, float traverseRate, float elevationRate, float down, float up)
    {
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        turret.traverseRange = arc;
        turret.traverseRate = traverseRate;
        turret.elevationRate = elevationRate;
        turret.minElevation = -down;
        turret.maxElevation = up;
        turret.firingCones = Array.Empty<FiringCone>();
    }

    private static void Stations(Encyclopedia encyclopedia, WeaponManager manager, AircraftParameters parameters,
        Dictionary<string, Transform> nodes, Vx77Systems systems, Transform chinAnchor, Transform railAnchor, Transform tailAnchor)
    {
        // Bifold doors, hinged along the sponson: the outer leaf of each pair folds back under the inner one.
        var doors = new Dictionary<string, BayDoor[]>(2);
        foreach (string side in new[] { "_L", "_R" })
        {
            float mirror = side == "_L" ? 1f : -1f;
            doors[side] = new[]
            {
                Door(nodes["BayDoor_in1" + side], 90f * mirror), Door(nodes["BayDoor_in2" + side], -180f * mirror),
                Door(nodes["BayDoor_out1" + side], -90f * mirror), Door(nodes["BayDoor_out2" + side], 180f * mirror),
            };
        }
        var all = new List<BayDoor>(doors["_L"]);
        all.AddRange(doors["_R"]);
        systems.BindBays(all.ToArray());

        var sets = new HardpointSet[Vx77Domain.StationCount];
        for (int i = 0; i < sets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Vx77Domain.Stations[i];
            var options = new List<WeaponMount> { null };
            foreach (string key in spec.MountKeys)
            {
                WeaponMount mount = key switch
                {
                    Vx77Domain.ChinMountKey => chin,
                    Vx77Domain.RailMountKey => rail,
                    Vx77Domain.NoseMountKey => nose,
                    Vx77Domain.TailMountKey => tail,
                    _ => Find(encyclopedia, key),
                };
                if (mount != null && mount.prefab != null) options.Add(mount);
            }
            var set = new HardpointSet
            {
                name = spec.Name, weaponOptions = options,
                precludingHardpointSets = new List<byte>(), hardpoints = new List<Hardpoint>(),
            };
            void Add(Transform at, BayDoor[] bay) => set.hardpoints.Add(new Hardpoint
            {
                transform = at,
                part = at.GetComponentInParent<UnitPart>(true),
                bayDoors = bay,
                doorOpenDuration = BayDoorHoldSec,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
            if (i == Vx77Domain.ChinStation) Add(chinAnchor, Array.Empty<BayDoor>());
            else if (i == Vx77Domain.RailStation) Add(railAnchor, Array.Empty<BayDoor>());
            else if (i == Vx77Domain.TailStation) Add(tailAnchor, Array.Empty<BayDoor>());
            else
                foreach (string side in new[] { "_L", "_R" })
                    Add(nodes[spec.AnchorNode + side], i == Vx77Domain.BayStation ? doors[side] : Array.Empty<BayDoor>());
            sets[i] = set;
        }
        manager.hardpointSets = sets;

        Loadout Preset(params string[] keys) // one key per station
        {
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount mount = sets[i].weaponOptions.Find(o => o != null && o.jsonKey == keys[i]);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new Loadout(mounts);
        }
        Loadout ambush = Preset(Vx77Domain.ChinMountKey, Vx77Domain.RailMountKey, null, "AGM1_quad", "AGM1_quad", "AAM1_single",
            Vx77Domain.NoseMountKey, Vx77Domain.TailMountKey, "RocketPod1_single", "AAM1_single");
        Loadout siege = Preset(Vx77Domain.ChinMountKey, Vx77Domain.RailMountKey, "AGM_heavy_double", "AGM_heavy_double", "Rocket2_4Pod", "AAM1_double",
            Vx77Domain.NoseMountKey, Vx77Domain.TailMountKey, "AGM1_double", "AAM1_single");
        Loadout highpad = Preset(Vx77Domain.ChinMountKey, Vx77Domain.RailMountKey, null, null, null, null,
            Vx77Domain.NoseMountKey, Vx77Domain.TailMountKey, null, "AAM1_single");
        parameters.DefaultPlayerLoadout = ambush;
        // shortcut: SIEGE is lighter on fuel so that it still lifts off straight up; add the rolling-start presets once those are checked.
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "AMBUSH", loadout = ambush, FuelRatio = 10000f / Vx77Domain.FuelInternalKg },
            new StandardLoadout { Name = "SIEGE", loadout = siege, FuelRatio = 7000f / Vx77Domain.FuelInternalKg },
            new StandardLoadout { Name = "HIGHPAD", loadout = highpad, FuelRatio = 3600f / Vx77Domain.FuelInternalKg },
        };
    }

    private static BayDoor Door(Transform node, float angle)
    {
        BayDoor door = node.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = door.closeSpeed = BayDoorSpeed;
        return door;
    }

    internal static WeaponMount Find(Encyclopedia encyclopedia, string key)
    {
        foreach (WeaponMount mount in encyclopedia.weaponMounts)
            if (mount != null && (mount.jsonKey == key || mount.name == key)) return mount;
        return null;
    }
}
