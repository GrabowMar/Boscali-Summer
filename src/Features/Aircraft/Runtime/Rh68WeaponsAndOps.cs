using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The RH-68's eight stations: chin gun, the twelve cells in the nose, two tubes on each propeller pod, a pylon under each lower wing.
/// </summary>
internal static class Rh68WeaponStores
{
    internal const string GunKey = "BS_RH68_ChinGun30mm";
    internal const string CellsKey = "BS_RH68_Cells12";
    internal const string IrQuadKey = "BS_RH68_VlsIrmS1x4";
    internal const string RadarQuadKey = "BS_RH68_VlsAam1x4";

    private const float CellAcrossM = .106f, CellAlongM = .118f, NoseSlope = .445f, CellPitchDeg = 50f;

    private static readonly string[] CellDonors = { "AGM2_6Pod", "AGM1_single_internal", "AGM1_single" };
    private static readonly string[] CellOptions = { CellsKey, IrQuadKey, RadarQuadKey };
    private static readonly string[] TubeOptions = { "AGM1_single_internal", "AGM1_single", "IRMS1_single", "AAM1_single" };
    // The propeller's disc begins .95 m behind the pylon: longer stores, such as ARM1, AGM_heavy and the 250 kg glide bomb, reach into it.
    private static readonly string[] PylonOptions =
    {
        "RocketPod1_single", "Rocket2_4Pod", "RocketPod1_triple", "AGM1_double", "AGM1_quad", "AGM2_6Pod",
        "bomb_125_double", "IRMS1_double", "AAM1_double", "VG_Hornet_Pod", "VG_Wasp_Pod", "VG_AleX_Pod", "ECMPod1",
    };

    // The order decides the mounts' network numbers: every machine must build and list them alike.
    private static readonly WeaponMount[] own = new WeaponMount[4];
    private static WeaponInfo gunInfo;

    private static WeaponMount Gun => own[0];

    internal static Turret FindChinTurret(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.weaponStations == null || aircraft.weaponStations.Count == 0) return null;
        WeaponStation station = aircraft.weaponStations[0];
        if (station == null || station.Weapons == null) return null;
        foreach (Weapon weapon in station.Weapons)
        {
            Turret turret = weapon != null ? weapon.GetComponentInParent<Turret>(true) : null;
            if (turret != null) return turret;
        }
        return null;
    }

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Transform holder, Dictionary<string, Transform> nodes)
    {
        List<WeaponMount> mounts = encyclopedia.weaponMounts;
        if (own[0] == null) own[0] = BuildGun(First(mounts, "turret_30mm_chaingun", "turret_20mm_rotary"), holder, nodes);
        if (own[1] == null) own[1] = BuildCells(First(mounts, CellDonors), holder, CellsKey, "Nose cells x12", Rh68Specs.NoseCells);
        if (own[2] == null) own[2] = BuildCells(First(mounts, "IRMS1_double"), holder, IrQuadKey, "Nose cells, IRM-S1 x4", 4);
        if (own[3] == null) own[3] = BuildCells(First(mounts, "AAM1_double"), holder, RadarQuadKey, "Nose cells, MMR-S3 x4", 4);
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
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

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia != null) encyclopedia.weaponMounts.RemoveAll(m => m != null && Array.IndexOf(own, m) >= 0);
    }

    internal static void Reset(Encyclopedia catalogue)
    {
        for (int i = own.Length - 1; i >= 0; i--)           // backwards, so that the network numbers come off the end
        {
            WeaponMount mount = own[i];
            own[i] = null;
            if (mount == null) continue;
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
            if (catalogue != null)
            {
                catalogue.weaponMounts.Remove(mount);
                AirframePrefabBank.DropNetworkIndex(catalogue, mount);
            }
            if (mount.prefab != null && mount.prefab.transform.parent == AirframePrefabBank.Root) Object.Destroy(mount.prefab);
            Object.Destroy(mount);
        }
        if (gunInfo != null) Object.Destroy(gunInfo);
        gunInfo = null;
    }

    // ---- stations and presets ----

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes, List<WeaponMount> mounts)
    {
        WeaponManager manager = aircraft.weaponManager;
        if (manager == null) throw new InvalidOperationException("RH-68 donor has no weapon manager.");
        foreach (HardpointSet old in manager.hardpointSets ?? Array.Empty<HardpointSet>())
            if (old != null && old.hardpoints != null)
                foreach (Hardpoint point in old.hardpoints)
                    if (point != null && point.BuiltInWeapons != null)
                        foreach (Weapon weapon in point.BuiltInWeapons)
                            if (weapon != null) weapon.enabled = false;

        var relayGo = new GameObject("Rh68LidRelay");
        relayGo.transform.SetParent(aircraft.transform, false);
        BayDoor[] lids = { relayGo.AddComponent<Rh68BayDoorRelay>() };

        List<WeaponMount> Options(params string[] keys)
        {
            var list = new List<WeaponMount> { null };
            foreach (string key in keys)
            {
                WeaponMount found = Find(mounts, key);
                if (found != null && !list.Contains(found)) list.Add(found);
            }
            return list;
        }

        var sets = new List<HardpointSet>(Rh68Specs.Stations);
        void Add(string node, string name, string pair, bool second, List<WeaponMount> options, BayDoor[] doors = null)
        {
            Transform at = nodes[node];
            at.rotation = aircraft.transform.rotation;
            sets.Add(new HardpointSet
            {
                name = name,
                SymmetryName = pair,
                SymmetryWithPrev = second,
                precludingHardpointSets = new List<byte>(),
                weaponOptions = options,
                hardpoints = new List<Hardpoint>
                {
                    new Hardpoint
                    {
                        transform = at,
                        part = at.GetComponentInParent<UnitPart>(true),
                        bayDoors = doors ?? Array.Empty<BayDoor>(),
                        doorOpenDuration = Rh68Specs.CellLidSeconds,
                        BuiltInWeapons = Array.Empty<Weapon>(),
                        BuiltInTurrets = Array.Empty<Turret>(),
                        pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
                    },
                },
            });
        }
        Add("GunPosition", "Chin gun", "Chin gun", false, Options(GunKey));
        Add("Hardpoint_NoseVLS", "Nose cells", "Nose cells", false, Options(CellOptions), lids);
        for (int tube = 0; tube < 2; tube++)
        {
            string row = tube == 0 ? "upper tube" : "lower tube", pair = tube == 0 ? "Upper tubes" : "Lower tubes";
            Add("Hardpoint_Pod_L_" + tube, "Left " + row, pair, false, Options(TubeOptions));
            Add("Hardpoint_Pod_R_" + tube, "Right " + row, pair, true, Options(TubeOptions));
        }
        Add("Hardpoint_Wing_L", "Left pylon", "Pylons", false, Options(PylonOptions));
        Add("Hardpoint_Wing_R", "Right pylon", "Pylons", true, Options(PylonOptions));
        manager.hardpointSets = sets.ToArray();

        var presets = new List<StandardLoadout>(4);
        void Preset(string name, float fuel, string cells, params string[] pylons)
        {
            WeaponMount tubes = First(mounts, TubeOptions), hung = First(mounts, pylons);
            var list = new List<WeaponMount> { Gun, Find(mounts, cells), tubes, tubes, tubes, tubes, hung, hung };
            float stores = 0f;
            foreach (WeaponMount mount in list) if (mount != null) stores += mount.mass;
            float room = Rh68Math.FuelThatFits(fuel, stores);
            Debug.Log("[RH68] Preset " + name + ": stores " + stores.ToString("0") + " kg, fuel " + (room * 100f).ToString("0") + " %, " +
                      Rh68Math.TakeoffMass(room, stores).ToString("0") + " of " + Rh68Specs.MaxMassKg.ToString("0") + " kg.");
            fuel = room;
            presets.Add(new StandardLoadout { Name = name, loadout = new Loadout(list.ConvertAll(Loadout.Mount.FromWeaponMountSafe)), FuelRatio = fuel });
        }
        Preset("RAID", 1f, CellsKey);
        Preset("CONVOY", .8f, IrQuadKey, "RocketPod1_single", "Rocket2_4Pod");
        Preset("RADAR HUNT", .9f, IrQuadKey, "AGM1_double", "AGM1_quad");
        Preset("SCOUT", 1f, IrQuadKey, "VG_AleX_Pod", "ECMPod1");
        parameters.DefaultPlayerLoadout = presets[0].loadout;
        parameters.StandardLoadouts = presets.ToArray();
    }

    private static WeaponMount Find(List<WeaponMount> mounts, string key)
    {
        foreach (WeaponMount mount in own)
            if (mount != null && mount.jsonKey == key) return mount;
        return mounts.Find(m => m != null && (m.jsonKey == key || m.name == key));
    }

    private static WeaponMount First(List<WeaponMount> mounts, params string[] keys)
    {
        foreach (string key in keys)
        {
            WeaponMount found = Find(mounts, key);
            if (found != null) return found;
        }
        return null;
    }

    // ---- own mounts ----

    private static WeaponMount Copy(WeaponMount donor, Transform holder, string key)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = key;
        mount.disabled = mount.isEventContent = false;
        mount.dontAutomaticallyAddToEncyclopedia = true;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = key + "_Prefab";
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Renderer r in mount.prefab.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (Collider c in mount.prefab.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        mount.emptyMass = mount.emptyDrag = mount.emptyRCS = 0f;  // the launcher is part of the airframe
        return mount;
    }

    private static WeaponMount BuildGun(WeaponMount donor, Transform holder, Dictionary<string, Transform> nodes)
    {
        if (donor == null || donor.prefab == null || donor.info == null)
        {
            Debug.LogWarning("[RH68] The game has no chin turret to take the gun from.");
            return null;
        }
        WeaponMount mount = Copy(donor, holder, GunKey);
        mount.turret = true;
        gunInfo = Object.Instantiate(donor.info);
        gunInfo.name = "WI_" + GunKey;
        gunInfo.weaponName = "30 mm chin gun";
        gunInfo.shortName = "30MM";
        gunInfo.description = "One barrel of 30 mm under the nose, 420 rounds, 720 a minute. It looks where the gunner looks: 100 degrees to each side, 40 down.";
        gunInfo.muzzleVelocity = 1000f;
        mount.info = gunInfo;

        Gun gun = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        if (gun == null || turret == null) throw new InvalidOperationException("RH-68's gun donor " + donor.jsonKey + " has no turret.");
        Vector3 origin = mount.prefab.transform.position - nodes["GunPosition"].position;
        turret.transform.position = origin + nodes["ChinGunYaw"].position;
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
        turret.elevationTransform = elevation;
        elevation.position = origin + nodes["ChinGunPitch"].position;
        turret.traverseRange = Rh68Specs.GunSideDeg;
        turret.traverseRate = 110f;
        turret.elevationRate = 80f;
        turret.minElevation = -Rh68Specs.GunDownDeg;
        turret.maxElevation = Rh68Specs.GunUpDeg;
        turret.firingCones = Array.Empty<FiringCone>();
        foreach (WeaponStation station in turret.weaponStations ?? Array.Empty<WeaponStation>())
            if (station != null) station.WeaponInfo = gunInfo;

        Transform muzzle = Fs76Template.Pivot("Rh68Muzzle", elevation, origin + nodes["GunMuzzle"].position, Quaternion.identity);
        gun.muzzles = new[] { muzzle };
        foreach (ParticleSystem flash in gun.muzzleParticles ?? Array.Empty<ParticleSystem>())
        {
            if (flash == null) continue;
            flash.transform.SetParent(muzzle, false);
            flash.transform.localPosition = Vector3.zero;
            foreach (ParticleSystemRenderer r in flash.GetComponentsInChildren<ParticleSystemRenderer>(true)) r.enabled = true;
        }
        gun.info = gunInfo;
        gun.muzzleVelocity = gunInfo.muzzleVelocity;
        gun.magazineCapacity = Rh68Specs.GunRounds;
        gun.magazines = 0;
        gun.fireRate = 720f;

        mount.Initialize();
        mount.mountName = "30 mm chin gun (420)";
        mount.ammo = Rh68Specs.GunRounds;
        mount.mass = Rh68Specs.GunRounds * gunInfo.massPerRound;
        mount.drag = 0f;
        return mount;
    }

    /// <summary>
    /// Missiles that leave the nose upwards. A donor either carries a weapon for each missile, which is copied into the cells, or one launcher
    /// that counts them, which only gets more. Whether they fit a cell is hidden: they show from the moment they are fired.
    /// </summary>
    private static WeaponMount BuildCells(WeaponMount donor, Transform holder, string key, string label, int count)
    {
        if (donor == null || donor.prefab == null) return null;
        WeaponMount mount = Copy(donor, holder, key);
        mount.missileBay = true;
        // Everything the donor carries turns up as one, so that missiles, launch points and effects stay together.
        Transform tilt = Fs76Template.Pivot("Rh68CellTilt", mount.prefab.transform, mount.prefab.transform.position, mount.prefab.transform.rotation);
        for (int i = mount.prefab.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = mount.prefab.transform.GetChild(i);
            if (child != tilt) child.SetParent(tilt, true);
        }
        tilt.localRotation = Quaternion.Euler(-CellPitchDeg, 0f, 0f);

        Weapon[] stock = mount.prefab.GetComponentsInChildren<Weapon>(true);
        MissileLauncher launcher = Array.Find(stock, w => w is MissileLauncher) as MissileLauncher;
        if (launcher != null) launcher.ammo = count;
        else if (stock.Length == 0 || stock[0].transform == mount.prefab.transform)
        {
            Debug.LogWarning("[RH68] " + donor.jsonKey + " holds its missile in a way that cannot be copied: no " + label + ".");
            Object.DestroyImmediate(mount.prefab);
            Object.DestroyImmediate(mount);
            return null;
        }
        else
        {
            Weapon first = stock[0];
            if (first is MountedMissile rail && rail.deploySound == null)
            {
                rail.deploySound = SfxClips.Get("vg-atgm-launch");
                rail.deployVolume = .6f;
            }
            for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i].gameObject);
            int across = count == 12 ? 3 : 2, rows = count / across;
            for (int i = 0; i < count; i++)
            {
                Transform cell = i == 0 ? first.transform : Object.Instantiate(first.gameObject, first.transform.parent, false).transform;
                cell.name = "Cell_" + i;
                float ahead = ((rows - 1) * .5f - i / across) * CellAlongM;
                Vector3 at = new Vector3((i % across - (across - 1) * .5f) * CellAcrossM, -ahead * NoseSlope, ahead);
                cell.position = mount.prefab.transform.TransformPoint(at);
            }
        }
        mount.Initialize();
        mount.ammo = count;
        if (mount.info != null) mount.mass = mount.info.massPerRound * count;
        mount.mountName = label;
        mount.drag = mount.RCS = 0f;
        return mount;
    }
}

/// <summary>What the game takes for the bay door of the cells: it passes the wish on to the lids and turns nothing itself.</summary>
internal sealed class Rh68BayDoorRelay : BayDoor
{
    private Rh68NoseCells cells;
    private Rh68NoseCells Cells => cells != null ? cells : cells = GetComponentInParent<Rh68NoseCells>();

    public override void Awake() => enabled = false;
    public override void FixedUpdate() => enabled = false;
    public override void OpenDoor(float duration) { if (Cells != null) Cells.Hold(duration); }
    public override bool IsOpen() => Cells == null || Cells.Open01 > .95f;
    public override void SetOpenInstant(bool open) { if (Cells != null) Cells.Preview(open); }
}

/// <summary>Turns the lids of the nose cells, hides missiles that lie inside the airframe, and counts what is left on every station.</summary>
internal sealed class Rh68NoseCells : MonoBehaviour
{
    private const float HoldSeconds = 1.6f, HideEvery = .5f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart nose;
    [SerializeField] private Transform[] lids;              // front row first
    [SerializeField] private Quaternion[] shut;
    [SerializeField] private Vector3[] axes;
    [SerializeField] private Transform cells;
    [SerializeField] private Transform[] tubes, pylons;     // left upper, right upper, left lower, right lower; left, right
    [SerializeField] private Renderer[] seekers;            // as the tubes

    private static readonly List<Renderer> Drawn = new List<Renderer>();
    private float holdUntil, nextLook;
    private int lastCells = -1;
    private float shown = -1f;
    private DoorCue lidCue;

    internal float Open01 { get; private set; }
    internal int Cells { get; private set; } = -1;          // -1: nothing loaded
    internal int Rounds { get; private set; } = -1;
    internal int Hung { get; private set; } = -1;
    internal int LoadedPylons { get; private set; }
    internal readonly bool[] Tubes = new bool[4];
    internal bool HasTubes { get; private set; }

    internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        cells = nodes["Hardpoint_NoseVLS"];
        nose = cells.GetComponentInParent<UnitPart>(true);
        lids = new Transform[4];
        shut = new Quaternion[4];
        axes = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            lids[i] = nodes["NoseVlsDoor_" + i];
            shut[i] = lids[i].localRotation;
            axes[i] = lids[i].parent.InverseTransformDirection(owner.transform.right);
        }
        string[] order = { "L_0", "R_0", "L_1", "R_1" };
        tubes = Array.ConvertAll(order, o => nodes["Hardpoint_Pod_" + o]);
        seekers = Array.ConvertAll(order, o => nodes["BS_RH68_Seeker_" + o].GetComponent<Renderer>());
        pylons = new[] { nodes["Hardpoint_Wing_L"], nodes["Hardpoint_Wing_R"] };
    }

    internal void Hold(float seconds) => holdUntil = Mathf.Max(holdUntil, Time.time + Mathf.Max(seconds, HoldSeconds));

    internal void Preview(bool open)
    {
        if (aircraft != null && aircraft.networked) return;
        holdUntil = open ? float.MaxValue : 0f;
        Open01 = open ? 1f : 0f;
    }

    private void Update()
    {
        if (aircraft == null) return;
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + HideEvery;
            Hide(cells);
            foreach (Transform tube in tubes) Hide(tube);
        }
        Count(out bool selected);
        if (lastCells > Cells && Cells >= 0) Hold(HoldSeconds);
        lastCells = Cells;

        // They open as soon as the cells are chosen in the air, so that the salvo does not wait for them.
        bool whole = nose != null && !nose.IsDetached() && nose.hitPoints > 15f;
        bool open = whole && (Time.time < holdUntil || (selected && !aircraft.disabled && !aircraft.gearDeployed));
        Open01 = Mathf.MoveTowards(Open01, open ? 1f : whole ? 0f : Open01, Time.deltaTime / Rh68Specs.CellLidSeconds);
        if (Mathf.Approximately(shown, Open01)) return;
        AirframeFoley.Door(aircraft, lidCue.Step(Open01));
        shown = Open01;
        float turn = Mathf.SmoothStep(0f, Rh68Specs.CellLidOpenDeg, Open01);
        for (int i = 0; i < lids.Length; i++)
            if (lids[i] != null) lids[i].localRotation = Quaternion.AngleAxis(turn, axes[i]) * shut[i];
    }

    private void Count(out bool selected)
    {
        selected = false;
        Cells = Rounds = Hung = -1;
        HasTubes = false;
        LoadedPylons = 0;
        for (int i = 0; i < 4; i++) Tubes[i] = false;
        int loadedSides = 0;
        WeaponStation active = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        for (int s = 0; aircraft.weaponStations != null && s < aircraft.weaponStations.Count; s++)
        {
            WeaponStation station = aircraft.weaponStations[s];
            if (station == null || station.Weapons == null) continue;
            if (station.WeaponInfo != null && station.WeaponInfo.gun && s == 0) Rounds = station.Ammo;
            foreach (Weapon weapon in station.Weapons)
            {
                if (weapon == null) continue;
                Transform at = weapon.transform;
                if (at.IsChildOf(cells))
                {
                    Cells = Mathf.Max(0, Cells) + Mathf.Max(0, weapon.ammo);
                    if (station == active && weapon.ammo > 0) selected = true;
                    continue;
                }
                int tube = Array.FindIndex(tubes, t => t != null && at.IsChildOf(t));
                if (tube >= 0)
                {
                    HasTubes = true;
                    Tubes[tube] |= weapon.ammo > 0;
                    continue;
                }
                int side = Array.FindIndex(pylons, p => p != null && at.IsChildOf(p));
                if (side < 0) continue;
                Hung = Mathf.Max(0, Hung) + Mathf.Max(0, weapon.ammo);
                if (weapon.ammo > 0) loadedSides |= 1 << side;
            }
        }
        LoadedPylons = (loadedSides & 1) + (loadedSides >> 1);
        for (int i = 0; i < 4; i++)
            if (seekers[i] != null && seekers[i].forceRenderingOff == Tubes[i]) seekers[i].forceRenderingOff = !Tubes[i];
    }

    private static void Hide(Transform anchor)
    {
        if (anchor == null || anchor.childCount == 0) return;
        anchor.GetComponentsInChildren(true, Drawn);
        foreach (Renderer r in Drawn)
            if (!(r is ParticleSystemRenderer)) r.forceRenderingOff = true;
    }
}

/// <summary>The model's chin gun follows the turret the game aims.</summary>
internal sealed class Rh68GunAim : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform yaw, pitch;
    [SerializeField] private Quaternion yawRest, pitchRest;
    [SerializeField] private Vector3 yawAxis, pitchAxis, pitchAt, back;

    private Turret turret;
    private Gun gun;
    private float nextSearch, recoil;
    private int ammo;

    internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        yaw = nodes["ChinGunYaw"];
        pitch = nodes["ChinGunPitch"];
        yawRest = yaw.localRotation;
        pitchRest = pitch.localRotation;
        pitchAt = pitch.localPosition;
        yawAxis = yaw.parent.InverseTransformDirection(owner.transform.up);
        pitchAxis = yaw.InverseTransformDirection(owner.transform.right);
        back = yaw.InverseTransformDirection(-owner.transform.forward) * .025f;
    }

    private void LateUpdate()
    {
        if (aircraft == null || yaw == null || pitch == null) return;
        if (turret == null)
        {
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + .5f;
            turret = Rh68WeaponStores.FindChinTurret(aircraft);
            gun = turret != null ? turret.GetComponentInChildren<Gun>(true) : null;
            ammo = gun != null ? gun.ammo : 0;
            if (turret == null) return;
        }
        Transform aim = turret.elevationTransform != null ? turret.elevationTransform : turret.transform;
        Vector3 at = yaw.parent.InverseTransformDirection(aim.forward);
        Vector3 up = yawAxis, right = yawRest * pitchAxis;
        Vector3 ahead = Vector3.Cross(right, up);
        float turn = Mathf.Atan2(Vector3.Dot(at, right), Vector3.Dot(at, ahead)) * Mathf.Rad2Deg;
        float down = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(at, up), -1f, 1f)) * Mathf.Rad2Deg;
        yaw.localRotation = Quaternion.AngleAxis(Mathf.Clamp(turn, -Rh68Specs.GunSideDeg, Rh68Specs.GunSideDeg), yawAxis) * yawRest;
        pitch.localRotation = Quaternion.AngleAxis(Mathf.Clamp(down, -Rh68Specs.GunUpDeg, Rh68Specs.GunDownDeg), pitchAxis) * pitchRest;

        if (gun == null) return;
        if (gun.ammo < ammo) recoil = 1f;
        ammo = gun.ammo;
        recoil = Mathf.MoveTowards(recoil, 0f, 14f * Time.deltaTime);
        pitch.localPosition = pitchAt + pitch.localRotation * Quaternion.Inverse(pitchRest) * back * recoil;
    }
}
