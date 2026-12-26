using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Cb43Weapons
{
    private const float BayDoorOpenDeg = 92f;
    private const float BayDoorSpeed = 2.4f;
    private const float BayDoorHoldSec = 4.5f;
    private const float CargoDoorHoldSec = 20f;

    private static WeaponMount cb43SkywellMount;

    internal static bool IsSpecialMount(WeaponMount mount) =>
        mount != null && string.Equals(mount.jsonKey, Cb43Domain.SkywellMountKey, StringComparison.Ordinal);

    internal static void RegisterSpecialMounts(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || cb43SkywellMount == null) return;
        if (Encyclopedia.WeaponLookup.ContainsKey(cb43SkywellMount.jsonKey)) return;
        if (!encyclopedia.weaponMounts.Contains(cb43SkywellMount)) encyclopedia.weaponMounts.Add(cb43SkywellMount);
        if (!encyclopedia.IndexLookup.Contains(cb43SkywellMount))
        {
            ((INetworkDefinition)cb43SkywellMount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(cb43SkywellMount);
        }
        Encyclopedia.WeaponLookup[cb43SkywellMount.jsonKey] = cb43SkywellMount;
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        if (cb43SkywellMount == null) return;
        if (encyclopedia != null)
        {
            encyclopedia.weaponMounts.Remove(cb43SkywellMount);
            AirframePrefabBank.DropNetworkIndex(encyclopedia, cb43SkywellMount);
        }
        Encyclopedia.WeaponLookup.Remove(cb43SkywellMount.jsonKey);
        if (cb43SkywellMount.info != null) Object.Destroy(cb43SkywellMount.info);
        if (cb43SkywellMount.prefab != null) Object.Destroy(cb43SkywellMount.prefab);
        Object.Destroy(cb43SkywellMount);
        cb43SkywellMount = null;
    }

    internal static void Refit(
        Encyclopedia encyclopedia,
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        Transform mountHolder)
    {
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (manager == null) return;

        // Strip leftover donor FastBomber1 BayDoor components before wiring CB-43's 6 clamshell doors + Bay 3 ramp.
        foreach (BayDoor oldDoor in aircraft.GetComponentsInChildren<BayDoor>(true))
            if (oldDoor != null) Object.DestroyImmediate(oldDoor);

        // Clone VG_Skywell_Kit into VG_Skywell_CB43 (auto-detected by SkywellBoard.IsKit via "WI_VG_Skywell" prefix).
        if (cb43SkywellMount == null)
            cb43SkywellMount = BuildSkywellMount(encyclopedia, mountHolder);

        BayDoor[] bay1Doors = BuildClamshellDoors(nodes, "BayDoor_1L", "BayDoor_1R", aircraft);
        BayDoor[] bay2Doors = BuildClamshellDoors(nodes, "BayDoor_2L", "BayDoor_2R", aircraft);
        BayDoor[] bay3Doors = BuildClamshellDoors(nodes, "BayDoor_3L", "BayDoor_3R", aircraft);
        BayDoor[] comb12Doors = Combine(bay1Doors, bay2Doors);

        BayDoor cargoRampDoor = BuildCargoRampDoor(encyclopedia, aircraft, nodes);

        // Attach SkywellDeckAnchor onto Hardpoint_Bay3_Skywell -> activates SkywellZone.ExteriorSpeedMargin (+30 m/s: 170/190 m/s).
        if (nodes.TryGetValue("Hardpoint_Bay3_Skywell", out Transform skyAnchor) && skyAnchor != null)
        {
            if (skyAnchor.GetComponent<SkywellDeckAnchor>() == null)
                skyAnchor.gameObject.AddComponent<SkywellDeckAnchor>();
        }

        // Attach Bay 3 ramp controller to swing Bay3_SkywellRamp down 35 deg (-4 deg level floor) whenever Skywell or Cargo opens.
        if (nodes.TryGetValue("SkywellRamp_Hinge", out Transform rampHinge) && rampHinge != null &&
            nodes.TryGetValue("Bay3_SkywellRamp", out Transform rampMesh) && rampMesh != null)
        {
            if (rampMesh.parent != null && rampMesh.parent != rampHinge)
                rampHinge.SetParent(rampMesh.parent, true);
            rampHinge.rotation = aircraft.transform.rotation;
            if (rampMesh.parent != rampHinge) rampMesh.SetParent(rampHinge, true);
            Cb43SkywellBay bayCtrl = aircraft.gameObject.AddComponent<Cb43SkywellBay>();
            bayCtrl.Bind(aircraft, skyAnchor, rampHinge, cargoRampDoor);
        }

        var sets = new HardpointSet[Cb43Domain.HardpointSetCount];
        for (int i = 0; i < Cb43Domain.HardpointSets.Length; i++)
        {
            Cb43Domain.HardpointSetSpec spec = Cb43Domain.HardpointSets[i];
            List<WeaponMount> options = ResolveOptions(encyclopedia, spec.MountKeys);
            options.Insert(0, null);

            var set = new HardpointSet
            {
                name = spec.Name,
                weaponOptions = options,
                precludingHardpointSets = new List<byte>(spec.PrecludedIndices),
            };

            if (nodes.TryGetValue(spec.AnchorNode, out Transform hpTf) && hpTf != null)
            {
                BayDoor[] doors = i switch
                {
                    Cb43Domain.Bay1Slot => bay1Doors,
                    Cb43Domain.Bay2Slot => bay2Doors,
                    Cb43Domain.Bay3WeaponsSlot => bay3Doors,
                    Cb43Domain.Bay3SkywellSlot => Array.Empty<BayDoor>(),
                    Cb43Domain.Bay3CargoSlot => cargoRampDoor != null ? new[] { cargoRampDoor } : bay3Doors,
                    Cb43Domain.CombinedBay12Slot => comb12Doors,
                    _ => Array.Empty<BayDoor>(),
                };
                var hp = new Hardpoint
                {
                    transform = hpTf,
                    part = hpTf.GetComponentInParent<UnitPart>(true),
                    bayDoors = doors,
                    doorOpenDuration = i == Cb43Domain.Bay3CargoSlot ? CargoDoorHoldSec : BayDoorHoldSec,
                    BuiltInWeapons = Array.Empty<Weapon>(),
                    BuiltInTurrets = Array.Empty<Turret>(),
                    pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
                };

                if (i == Cb43Domain.Bay3CargoSlot)
                {
                    set.dimensions = new Vector3(Cb43Domain.CargoHoldWidthM, Cb43Domain.CargoHoldHeightM, Cb43Domain.CargoHoldLengthM);
                    set.massLimit = Cb43Domain.CargoHoldMassLimitKg;
                    var view = new GameObject("Bay3CargoView").transform;
                    view.SetParent(hpTf, false);
                    view.localPosition = new Vector3(3.2f, 2.2f, -9.2f);
                    view.LookAt(hpTf.position, aircraft.transform.up);
                    hp.editorCameraPoint = view;
                }
                set.hardpoints.Add(hp);
            }
            sets[i] = set;
        }

        manager.hardpointSets = sets;
        InstallPresets(manager, parameters);
    }

    private static WeaponMount BuildSkywellMount(Encyclopedia encyclopedia, Transform holder)
    {
        WeaponMount donor = FindMount(encyclopedia, Cb43Domain.SkywellDonorMountKey);
        if (donor == null || donor.prefab == null || donor.info == null) return null;

        WeaponMount mount = Object.Instantiate(donor);
        WeaponInfo info = Object.Instantiate(donor.info);
        mount.name = mount.jsonKey = Cb43Domain.SkywellMountKey;
        mount.mountName = "SW-02 Skywell Tender (Bay 3)";
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder, false);
        mount.prefab.name = Cb43Domain.SkywellMountKey;
        foreach (Weapon w in mount.prefab.GetComponentsInChildren<Weapon>(true))
            if (w != null) w.info = info;

        info.name = Cb43Domain.SkywellInfoName;
        info.cargo = false;
        info.useWeaponDoors = false;
        SkywellBoard.FitKitMount(mount);
        return mount;
    }

    private static BayDoor[] BuildClamshellDoors(Dictionary<string, Transform> nodes, string leftKey, string rightKey, Aircraft aircraft)
    {
        var list = new List<BayDoor>(2);
        // Unity left-hand rule around +Z (forward): port hinge (-X, panel +X) needs -angle to swing DOWN; stbd (+X, panel -X) needs +angle.
        AddDoor(leftKey, -BayDoorOpenDeg);
        AddDoor(rightKey, +BayDoorOpenDeg);
        return list.ToArray();

        void AddDoor(string key, float angleDeg)
        {
            if (nodes == null || !nodes.TryGetValue(key, out Transform tf) || tf == null) return;
            BayDoor door = tf.GetComponent<BayDoor>();
            if (door == null) door = tf.gameObject.AddComponent<BayDoor>();
            door.hingeAngle = angleDeg;
            door.openSpeed = BayDoorSpeed;
            door.closeSpeed = BayDoorSpeed;
            list.Add(door);
        }
    }

    private static BayDoor BuildCargoRampDoor(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (nodes == null || !nodes.TryGetValue("SkywellRamp_Hinge", out Transform hinge) || hinge == null)
            return null;
        UnitPart part = hinge.GetComponentInParent<UnitPart>(true);
        var host = new GameObject("CB43_Bay3CargoRampDoor");
        host.transform.SetParent(part != null ? part.transform : aircraft.transform, false);
        host.transform.SetPositionAndRotation(hinge.position, aircraft.transform.rotation);
        BayDoor door = host.AddComponent<BayDoor>();
        door.hingeAngle = 0f; // Physical ramp pitch is driven smoothly by Cb43SkywellBay.
        door.openSpeed = 1f / Cb43Domain.Bay3RampOpenSeconds;
        door.closeSpeed = 1f / Cb43Domain.Bay3RampCloseSeconds;

        // Reuse C-75 Mercator hydraulic ramp audio if available.
        if (encyclopedia != null && encyclopedia.aircraft != null)
        {
            for (int i = 0; i < encyclopedia.aircraft.Count; i++)
            {
                AircraftDefinition ad = encyclopedia.aircraft[i];
                if (ad == null || ad.jsonKey != Cb43Domain.LargeHangarHostKey || ad.unitPrefab == null) continue;
                CargoRamp ramp = ad.unitPrefab.GetComponentInChildren<CargoRamp>(true);
                if (ramp == null || ramp.doorAudioSource == null) break;
                AudioSource stock = ramp.doorAudioSource;
                AudioSource s = host.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.outputAudioMixerGroup = stock.outputAudioMixerGroup;
                s.volume = stock.volume;
                s.spatialBlend = stock.spatialBlend;
                s.rolloffMode = stock.rolloffMode;
                s.minDistance = stock.minDistance;
                s.maxDistance = stock.maxDistance;
                door.doorAudioSource = s;
                door.openStartSound = ramp.openStartSound;
                door.closeStartSound = ramp.closeStartSound;
                break;
            }
        }
        return door;
    }

    private static BayDoor[] Combine(BayDoor[] a, BayDoor[] b)
    {
        var result = new BayDoor[a.Length + b.Length];
        Array.Copy(a, 0, result, 0, a.Length);
        Array.Copy(b, 0, result, a.Length, b.Length);
        return result;
    }

    private static WeaponMount FindMount(Encyclopedia e, string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (string.Equals(key, Cb43Domain.SkywellMountKey, StringComparison.Ordinal)) return cb43SkywellMount;
        if (e == null || e.weaponMounts == null) return null;
        for (int i = 0; i < e.weaponMounts.Count; i++)
        {
            WeaponMount m = e.weaponMounts[i];
            if (m != null && (m.jsonKey == key || m.name == key)) return m;
        }
        return null;
    }

    private static List<WeaponMount> ResolveOptions(Encyclopedia e, string[] keys)
    {
        var list = new List<WeaponMount>(keys.Length);
        for (int i = 0; i < keys.Length; i++)
        {
            WeaponMount m = FindMount(e, keys[i]);
            if (m != null && m.prefab != null && !list.Contains(m)) list.Add(m);
        }
        return list;
    }

    private static void InstallPresets(WeaponManager manager, AircraftParameters parameters)
    {
        Loadout BuildPreset(params (int slot, string[] candidates)[] picks)
        {
            var loadout = new Loadout(new List<Loadout.Mount>(new Loadout.Mount[manager.hardpointSets.Length]));

            for (int p = 0; p < picks.Length; p++)
            {
                int slot = picks[p].slot;
                if (slot < 0 || slot >= manager.hardpointSets.Length) continue;
                List<WeaponMount> opts = manager.hardpointSets[slot].weaponOptions;
                WeaponMount chosen = null;
                string[] cands = picks[p].candidates;
                for (int c = 0; c < cands.Length && chosen == null; c++)
                {
                    for (int o = 0; o < opts.Count; o++)
                        if (opts[o] != null && opts[o].jsonKey == cands[c]) { chosen = opts[o]; break; }
                }
                if (chosen != null)
                    loadout.mounts[slot] = Loadout.Mount.FromWeaponMountSafe(chosen);
            }
            return loadout;
        }

        Loadout standoff = BuildPreset(
            (Cb43Domain.Bay1Slot, new[] { "CruiseMissile1_internalx4", "bomb_500_glide_internalx6" }),
            (Cb43Domain.Bay2Slot, new[] { "CruiseMissile20kt_internalx2", "CruiseMissile1_internalx4" }),
            (Cb43Domain.Bay3WeaponsSlot, new[] { "AShM3_internalx4_stack", "BallisticMissile1_internalx2", "bomb_penetrator1_internalx4" }));

        Loadout skywell = BuildPreset(
            (Cb43Domain.Bay1Slot, new[] { "AAM4x8", "AAM2x8", "CruiseMissile1_internalx4" }),
            (Cb43Domain.Bay2Slot, new[] { "CruiseMissile1_internalx4", "VG_DropTank_Heavy", "bomb_500_glide_internalx6" }),
            (Cb43Domain.Bay3SkywellSlot, new[] { Cb43Domain.SkywellMountKey }));

        Loadout heavyStrike = BuildPreset(
            (Cb43Domain.CombinedBay12Slot, new[] { "bomb_250_glide_rotaryx30", "bomb_250_rotaryx30" }),
            (Cb43Domain.Bay3WeaponsSlot, new[] { "bomb_penetrator1_internalx4", "bomb_demolition_bayx2" }));

        Loadout cargoAssault = BuildPreset(
            (Cb43Domain.Bay1Slot, new[] { "ARM1_internalx4", "AAM4x8" }),
            (Cb43Domain.Bay2Slot, new[] { "UCAV1_internal_A2G", "VG_Glaive2D_CruiseMissile1_internalx2" }),
            (Cb43Domain.Bay3CargoSlot, new[] { "AB_Paratroopers_x16", Cb43Domain.UnitCargoMountKey }));

        Loadout theaterBallistic = BuildPreset(
            (Cb43Domain.Bay1Slot, new[] { "BallisticMissile1_internalx2", "CruiseMissile1_internalx4" }),
            (Cb43Domain.Bay2Slot, new[] { "BallisticMissile1_internalx2", "CruiseMissile20kt_internalx2" }),
            (Cb43Domain.Bay3WeaponsSlot, new[] { "BallisticMissile1_internalx2", "AShM3_internalx4_stack" }));

        Loadout maritimeStrike = BuildPreset(
            (Cb43Domain.Bay1Slot, new[] { "AShM3_internalx4_stack", "AShM1_internalx4_stack", "CruiseMissile1_internalx4" }),
            (Cb43Domain.Bay2Slot, new[] { "AShM3_internalx4_stack", "AShM1_internalx4_stack", "CruiseMissile1_internalx4" }),
            (Cb43Domain.Bay3WeaponsSlot, new[] { "AShM3_internalx4_stack", "AShM1_internalx4_stack" }));

        parameters.DefaultPlayerLoadout = standoff;
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "STRATEGIC STANDOFF", loadout = standoff, FuelRatio = 1f },
            new StandardLoadout { Name = "MARITIME STRIKE", loadout = maritimeStrike, FuelRatio = 1f },
            new StandardLoadout { Name = "THEATER BALLISTIC", loadout = theaterBallistic, FuelRatio = 1f },
            new StandardLoadout { Name = "STRATEGIC SKYWELL", loadout = skywell, FuelRatio = 1f },
            new StandardLoadout { Name = "HEAVY PENETRATOR", loadout = heavyStrike, FuelRatio = 1f },
            new StandardLoadout { Name = "CONTESTED AIRDROP", loadout = cargoAssault, FuelRatio = 0.90f },
        };
    }
}

// Drives Bay3_SkywellRamp smoothly to -4 deg level floor extension (35 deg downward travel in 0.45 s)
// whenever SW-02 Skywell slides off its stow point or Bay 3 cargo doors open; hides the kit's open deck frame.
internal sealed class Cb43SkywellBay : MonoBehaviour
{
    private const float RescanSeconds = 1f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform skywellAnchor;
    [SerializeField] private Transform rampHinge;
    [SerializeField] private BayDoor cargoDoor;

    private Quaternion rampRest;
    private Transform tender;
    private Vector3 tenderRest;
    private float openFraction;
    private float nextScan;
    private Cb43Systems systems;

    internal bool IsOpen => openFraction > 0.05f;
    internal float OpenFraction => openFraction;

    internal void Bind(Aircraft ac, Transform anchor, Transform hinge, BayDoor door)
    {
        aircraft = ac;
        skywellAnchor = anchor;
        rampHinge = hinge;
        cargoDoor = door;
    }

    private void Awake()
    {
        if (rampHinge != null) rampRest = rampHinge.localRotation;
        systems = GetComponent<Cb43Systems>();
    }

    private void LateUpdate()
    {
        if (rampHinge == null) return;
        if (systems == null) systems = GetComponent<Cb43Systems>();
        if (Time.time >= nextScan) ScanTender();

        bool boardDeployed = aircraft != null &&
            SkywellBoard.Views.TryGetValue(aircraft.persistentID.Id, out SkywellView view) &&
            view.State != TenderState.Stowed;
        bool skywellOut = boardDeployed || (skywellAnchor != null && tender != null &&
            (skywellAnchor.InverseTransformPoint(tender.position) - tenderRest).magnitude > Cb43Domain.SkywellOutDistanceM);
        bool cargoOpen = cargoDoor != null && (cargoDoor.IsOpen() || cargoDoor.enabled);
        bool manualRamp = systems != null && systems.RampHeld;
        bool wantOpen = skywellOut || cargoOpen || manualRamp;

        float rate = 1f / (wantOpen ? Cb43Domain.Bay3RampOpenSeconds : Cb43Domain.Bay3RampCloseSeconds);
        openFraction = Mathf.MoveTowards(openFraction, wantOpen ? 1f : 0f, Time.deltaTime * rate);
        float targetAngle = aircraft != null && aircraft.IsLanded() && (cargoOpen || manualRamp) && !skywellOut
            ? Cb43Domain.Bay3RampParkedOpenDeg
            : Cb43Domain.Bay3RampInflightOpenDeg;
        // Unity left-hand rule around +X (stbd): aft (-Z) ramp tilts DOWNWARD for negative X rotation.
        rampHinge.localRotation = rampRest * Quaternion.AngleAxis(-targetAngle * Mathf.SmoothStep(0f, 1f, openFraction), Vector3.right);
    }

    private void ScanTender()
    {
        nextScan = Time.time + RescanSeconds;
        if (skywellAnchor == null) return;
        Transform found = null;
        foreach (Transform t in skywellAnchor.GetComponentsInChildren<Transform>(true))
        {
            if (t != null && t.name == "Tender") { found = t; break; }
        }
        if (found == null) { tender = null; return; }

        // Keep Bay 3 sleek: hide the kit's open transport pallet frame while keeping the Tender drone & tether live.
        foreach (Renderer r in skywellAnchor.GetComponentsInChildren<Renderer>(true))
        {
            if (r != null && r.enabled && !r.transform.IsChildOf(found))
                r.enabled = false;
        }
        if (found == tender) return;
        tender = found;
        tenderRest = skywellAnchor.InverseTransformPoint(tender.position);
    }
}
