using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>What the TR-59 carries: a 30 mm gun under the chin, four missiles in the nose, a wall of launch cells in each flank and one
/// pylon a wing for what is dropped. The rounds in the cells are not drawn: the model shows their lids.</summary>
internal static class Tr59Weapons
{
    private const string GunDonor = "turret_30mm_chaingun", GunFallback = "turret_20mm_rotary";
    private const float DoorHoldSec = 4.5f;
    // The network's order: host and clients must count alike.
    private static readonly string[] OwnKeys =
        { Tr59Domain.ChinMountKey, Tr59Domain.NoseIrmKey, Tr59Domain.NoseAamKey, Tr59Domain.CellGuidedKey, Tr59Domain.CellIrmKey };
    private static readonly WeaponMount[] own = new WeaponMount[OwnKeys.Length];
    private static WeaponInfo gunInfo;

    internal static string AnchorName(int station) => "Tr59Station_" + station;

    internal static bool IsOwnMount(WeaponMount mount) => mount != null && Array.IndexOf(OwnKeys, mount.jsonKey) >= 0;

    internal static void Register(Encyclopedia encyclopedia)
    {
        foreach (WeaponMount mount in own)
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
        for (int i = own.Length - 1; i >= 0; i--) // last in, first out: the index shrinks from its end
        {
            WeaponMount mount = own[i];
            own[i] = null;
            if (mount == null) continue;
            if (encyclopedia != null)
            {
                encyclopedia.weaponMounts.Remove(mount);
                AirframePrefabBank.DropNetworkIndex(encyclopedia, mount);
            }
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
            if (mount.prefab != null && mount.prefab.transform.parent == AirframePrefabBank.Root) Object.Destroy(mount.prefab);
            Object.Destroy(mount);
        }
        if (gunInfo != null) Object.Destroy(gunInfo);
        gunInfo = null;
    }

    internal static Turret FindGun(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.weaponStations == null) return null;
        foreach (WeaponStation station in aircraft.weaponStations)
            if (station != null && gunInfo != null && station.WeaponInfo == gunInfo && station.HasTurret()) return station.GetTurret();
        return null;
    }

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (manager == null) throw new InvalidOperationException("TR-59 donor has no weapon manager.");
        if (manager.hardpointSets != null)
            foreach (HardpointSet set in manager.hardpointSets)
                foreach (Hardpoint point in set.hardpoints)
                    if (point.BuiltInWeapons != null)
                        foreach (Weapon weapon in point.BuiltInWeapons)
                            if (weapon != null) weapon.enabled = false; // the trainer's own

        Transform holder = AirframePrefabBank.Root;
        own[0] = own[0] != null ? own[0] : Chin(encyclopedia, holder, nodes);
        own[1] = own[1] != null ? own[1] : Cells(encyclopedia, holder, "IRMS1_double", OwnKeys[1], "Nose cells, IRM-S1 x4", Tr59Domain.NoseRounds, NoseOffset);
        own[2] = own[2] != null ? own[2] : Cells(encyclopedia, holder, "AAM1_double", OwnKeys[2], "Nose cells, MMR-S3 x4", Tr59Domain.NoseRounds, NoseOffset);
        own[3] = own[3] != null ? own[3] : Cells(encyclopedia, holder, "AGM2_6Pod", OwnKeys[3], "Side cells, guided x18", Tr59Domain.CellsPerSide, SideOffset);
        own[4] = own[4] != null ? own[4] : Cells(encyclopedia, holder, "IRMS1_double", OwnKeys[4], "Side cells, IRM-S1 x6", Tr59Domain.CellIrmRounds, i => SideOffset(i * 3));
        Register(encyclopedia);

        Transform root = aircraft.transform;
        var relays = new Tr59BayRelay[3];
        for (int zone = 1; zone < relays.Length; zone++)
        {
            var host = new GameObject("Tr59BayRelay_" + zone);
            host.transform.SetParent(root, false);
            relays[zone] = host.AddComponent<Tr59BayRelay>();
            relays[zone].Configure(zone);
        }

        // An anchor of its own for each station: the model's points mark the bay, the rounds leave from its mouth.
        Hardpoint Point(int station)
        {
            Transform mark = nodes[Tr59Domain.StationAnchors[station]];
            Vector3 at = root.InverseTransformPoint(mark.position);
            Quaternion turn = Quaternion.identity;
            int zone = Tr59Domain.ZoneOfStation(station);
            if (zone == 1) turn = Quaternion.Euler(-Tr59Domain.NoseLaunchPitchDeg, 0f, 0f);
            else if (zone == 2)
            {
                float side = station == Tr59Domain.CellStationL ? -1f : 1f;
                at.x = side * Tr59Domain.CellMuzzleX;
                turn = Quaternion.Euler(0f, side * Tr59Domain.CellLaunchYawDeg, 0f);
            }
            Transform anchor = Fs76Template.Pivot(AnchorName(station), mark.parent, root.TransformPoint(at), root.rotation * turn);
            return new Hardpoint
            {
                transform = anchor,
                part = mark.GetComponentInParent<UnitPart>(true),
                bayDoors = zone is 1 or 2 ? new BayDoor[] { relays[zone] } : Array.Empty<BayDoor>(),
                doorOpenDuration = DoorHoldSec,
                Pylon = null,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
        }
        HardpointSet Set(int station, string name, string pair, bool mirrorsLast, params string[] keys)
        {
            var options = new List<WeaponMount> { null };
            foreach (string key in keys)
            {
                WeaponMount mount = Array.Find(own, m => m != null && m.jsonKey == key);
                if (mount == null && Array.IndexOf(OwnKeys, key) < 0) mount = Find(encyclopedia, key);
                if (mount != null && mount.prefab != null) options.Add(mount);
            }
            return new HardpointSet
            {
                name = name, SymmetryName = pair, SymmetryWithPrev = mirrorsLast, precludingHardpointSets = new List<byte>(),
                hardpoints = new List<Hardpoint> { Point(station) }, weaponOptions = options,
            };
        }
        string[] cells = { Tr59Domain.CellGuidedKey, Tr59Domain.CellIrmKey };
        HardpointSet[] sets =
        {
            Set(Tr59Domain.GunStation, "CHIN GUN (30 mm)", "Chin Gun", false, Tr59Domain.ChinMountKey),
            Set(Tr59Domain.NoseStation, "NOSE CELLS", "Nose Cells", false, Tr59Domain.NoseIrmKey, Tr59Domain.NoseAamKey),
            Set(Tr59Domain.CellStationL, "LEFT SIDE CELLS", "Side Cells", false, cells),
            Set(Tr59Domain.CellStationR, "RIGHT SIDE CELLS", "Side Cells", true, cells),
            Set(Tr59Domain.WingStationL, "LEFT PYLON", "Wing Pylons", false, Tr59Domain.WingKeys),
            Set(Tr59Domain.WingStationR, "RIGHT PYLON", "Wing Pylons", true, Tr59Domain.WingKeys),
        };
        manager.hardpointSets = sets;

        StandardLoadout Preset(string name, float fuel, string nose, string side, string wing)
        {
            string[] keys = { Tr59Domain.ChinMountKey, nose, side, side, wing, wing };
            var mounts = new List<Loadout.Mount>(new Loadout.Mount[sets.Length]);
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount mount = sets[i].weaponOptions.Find(o => o != null && o.jsonKey == keys[i]);
                if (mount != null) mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
            }
            return new StandardLoadout { Name = name, loadout = new Loadout(mounts), FuelRatio = fuel };
        }
        parameters.StandardLoadouts = new[]
        {
            Preset("THUNDERHEAD", .85f, Tr59Domain.NoseIrmKey, Tr59Domain.CellGuidedKey, null),
            Preset("DOWNPOUR", .65f, Tr59Domain.NoseIrmKey, Tr59Domain.CellGuidedKey, "bomb_250_glide_single"),
            Preset("STORM GUARD", .90f, Tr59Domain.NoseAamKey, Tr59Domain.CellIrmKey, null),
        };
        parameters.DefaultPlayerLoadout = parameters.StandardLoadouts[0].loadout;
    }

    private static Vector2 NoseOffset(int i) => new Vector2((i % 2 == 0 ? -1f : 1f) * .09f, (i < 2 ? 1f : -1f) * .10f);

    private static Vector2 SideOffset(int i)
    {
        (float forward, float up) = Tr59Domain.CellOffset(i);
        return new Vector2(forward, up);
    }

    private static WeaponMount Chin(Encyclopedia encyclopedia, Transform holder, Dictionary<string, Transform> nodes)
    {
        WeaponMount donor = Find(encyclopedia, GunDonor);
        if (donor == null) donor = Find(encyclopedia, GunFallback);
        if (donor == null || donor.prefab == null || donor.info == null) throw new InvalidOperationException("TR-59 found no chin turret to work from.");

        gunInfo = Object.Instantiate(donor.info);
        gunInfo.name = "WI_" + Tr59Domain.ChinMountKey;
        gunInfo.weaponName = "30 mm chin gun";
        gunInfo.shortName = "30MM";
        gunInfo.description = "A 30 mm gun on a turret under the chin. It follows the target through 110 degrees to either side.";
        gunInfo.muzzleVelocity = Tr59Domain.ChinMuzzleVelocity;

        WeaponMount mount = Copy(donor, holder, Tr59Domain.ChinMountKey);
        mount.turret = true;
        mount.info = gunInfo;
        Hide(mount.prefab);
        Gun gun = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        if (gun == null || turret == null) throw new InvalidOperationException("TR-59's chin turret donor has no gun or no turret.");
        Vector3 origin = mount.prefab.transform.position, station = nodes[Tr59Domain.StationAnchors[Tr59Domain.GunStation]].position;
        Vector3 Place(string node) => origin + nodes[node].position - station;
        turret.transform.position = Place("ChinGunYoke");
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
        turret.elevationTransform = elevation;
        elevation.position = Place("ChinGunPitch");
        Transform exit = Fs76Template.Pivot("Tr59Muzzle", elevation, Place("GunMuzzle"), Quaternion.identity);
        gun.muzzles = new[] { exit };
        foreach (ParticleSystem flash in gun.muzzleParticles ?? Array.Empty<ParticleSystem>())
        {
            if (flash == null) continue;
            flash.transform.SetParent(exit, false);
            flash.transform.localPosition = Vector3.zero;
            foreach (ParticleSystemRenderer r in flash.GetComponentsInChildren<ParticleSystemRenderer>(true)) r.enabled = true;
        }
        gun.info = gunInfo;
        gun.muzzleVelocity = Tr59Domain.ChinMuzzleVelocity;
        gun.magazineCapacity = Tr59Domain.ChinRounds;
        gun.magazines = 0;
        gun.fireRate = Tr59Domain.ChinRpm;
        foreach (WeaponStation inner in turret.weaponStations ?? Array.Empty<WeaponStation>())
            if (inner != null) inner.WeaponInfo = gunInfo;
        turret.traverseRange = 110f;
        turret.traverseRate = 95f;
        turret.elevationRate = 65f;
        turret.minElevation = -55f;
        turret.maxElevation = 8f;
        turret.firingCones = Array.Empty<FiringCone>();
        Finish(mount, "30 mm chin gun (" + Tr59Domain.ChinRounds + ")", Tr59Domain.ChinRounds, Tr59Domain.ChinMassKg);
        return mount;
    }

    // A stock mount's rounds, as many as there are cells, each in its own. Launchers that count their rounds keep one tube and count more.
    private static WeaponMount Cells(Encyclopedia encyclopedia, Transform holder, string donorKey, string key, string label, int rounds, Func<int, Vector2> place)
    {
        WeaponMount donor = Find(encyclopedia, donorKey);
        if (donor == null || donor.prefab == null || donor.info == null)
        {
            Debug.LogWarning("[TR59] " + donorKey + " is missing, so " + key + " is left out.");
            return null;
        }
        WeaponMount mount = Copy(donor, holder, key);
        mount.missileBay = true;
        mount.dontAutomaticallyAddToEncyclopedia = true;
        Hide(mount.prefab);
        MountedMissile[] tubes = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        MissileLauncher launcher = mount.prefab.GetComponentInChildren<MissileLauncher>(true);
        if (tubes.Length > 0)
        {
            MountedMissile first = tubes[0];
            for (int i = 1; i < tubes.Length; i++) Object.DestroyImmediate(tubes[i].gameObject);
            Transform row = first.transform.parent;
            for (int i = 0; i < rounds; i++)
            {
                Transform tube = i == 0 ? first.transform : Object.Instantiate(first.gameObject, row, false).transform;
                tube.name = "Cell_" + i.ToString("D2");
                Vector2 at = place(i);
                // The nose block stands across, the side blocks along the hull; both are square to their anchor.
                tube.localPosition = key == Tr59Domain.CellGuidedKey || key == Tr59Domain.CellIrmKey ? new Vector3(0f, at.y, at.x) : new Vector3(at.x, at.y, 0f);
                tube.localRotation = Quaternion.identity;
            }
        }
        else if (launcher != null) launcher.ammo = rounds;
        else
        {
            Debug.LogWarning("[TR59] " + donorKey + " holds no rounds this aircraft can use, so " + key + " is left out.");
            Object.DestroyImmediate(mount.prefab);
            Object.DestroyImmediate(mount);
            return null;
        }
        Finish(mount, label, rounds, 30f);
        return mount;
    }

    private static WeaponMount Copy(WeaponMount donor, Transform holder, string key)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = key;
        mount.disabled = mount.isEventContent = false;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = key + "_Prefab";
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        return mount;
    }

    private static void Finish(WeaponMount mount, string label, int rounds, float emptyKg)
    {
        mount.emptyMass = emptyKg;
        mount.emptyDrag = 0f;
        mount.emptyRCS = 0f;
        mount.Initialize();
        mount.mountName = label;
        mount.ammo = rounds;
        mount.mass = emptyKg + rounds * mount.info.massPerRound;
        mount.drag = 0f;
        mount.RCS = 0f;
    }

    private static void Hide(GameObject prefab)
    {
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (Collider c in prefab.GetComponentsInChildren<Collider>(true)) c.enabled = false;
    }

    private static WeaponMount Find(Encyclopedia encyclopedia, string key)
    {
        foreach (WeaponMount mount in encyclopedia.weaponMounts)
            if (mount != null && (mount.jsonKey == key || mount.name == key)) return mount;
        return null;
    }
}

/// <summary>What the game takes for the doors of the TR-59's stations: it passes the wish on to Tr59Systems and turns nothing itself.</summary>
internal sealed class Tr59BayRelay : BayDoor
{
    [SerializeField] private int zone;
    private Tr59Systems systems;

    internal void Configure(int ofZone)
    {
        zone = ofZone;
        enabled = false;
    }

    private Tr59Systems Systems
    {
        get
        {
            if (systems == null) systems = GetComponentInParent<Tr59Systems>();
            return systems;
        }
    }

    public override void Awake() => enabled = false;

    public override void FixedUpdate() => enabled = false;

    public override void OpenDoor(float duration)
    {
        if (Systems != null) Systems.Want(zone, Mathf.Max(duration, 4f));
    }

    public override bool IsOpen() => Systems == null || Systems.Ready(zone);

    public override void SetOpenInstant(bool open)
    {
        if (Systems != null) Systems.PreviewBays(open);
    }
}
