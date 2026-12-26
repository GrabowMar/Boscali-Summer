using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Armed special-operations combat &amp; covert transport payload manager for SV-78 «Shearwater»:
///  - Station 0: Faceted stealth 30 mm chin precision chaingun turret (`BS_SV78_ChinGun30mm`, optional clean)
///  - Stations 1 and 2: Inboard low-observable wing hardpoints (`Hardpoint_L1/R1`, strictly inboard of proprotor sweep!)
///  - Stations 3 and 4: Mid-wing self-defense / strike hardpoints (`Hardpoint_L2/R2`, behind airplane-mode rotor plane!)
///    with detachable stealth pylon shoes (`BS_SV78_PylonShoe_*`) that automatically vanish when clean!
///  - Station 5: Pressurised stealth cabin (`Hardpoint_Cabin`) carrying 8 SOF operators (`BS_SV78_SofTeam_x8`),
///    8 HALO paratroopers (`AB_Paratroopers_x8`), or 1,500 kg tactical supply pallet (`BS_SV78_StealthSupply`),
///    with donor UH-90/pallet meshes hidden so SV-78's own seated `Int_CabinSoldiers` &amp; strapped `Int_CabinCargo`
///    display cleanly inside the cabin with zero floating/clipping!
/// </summary>
internal static class Sv78TransportStores
{
    internal const string ChinGunKey = "BS_SV78_ChinGun30mm";
    internal const string SofTeamKey = "BS_SV78_SofTeam_x8";
    internal const string Halo8Key = "AB_Paratroopers_x8";
    internal const string SupplyKey = "BS_SV78_StealthSupply";

    private const string TurretDonorPrimary = "turret_30mm_chaingun";
    private const string TurretDonorFallback = "turret_20mm_rotary";
    private const string TroopsDonorPrimary = "Troopsx8_UtilityHelo1_R";
    private const string TroopsDonorFallback = "Troopsx8_UtilityHelo1_F";
    private const string Halo16Key = "AB_Paratroopers_x16";
    // shortcut: game 0.35 has neither donor (cargo is UnitCargo + CargoLoad now), so the pallet and STEALTH CARGO stay
    // off; give the cabin a UnitCargo hold (with a side-door deploy) when the SV-78 is next reworked.
    private const string SupplyDonorPrimary = "MunitionsSmallPallet2x1";
    private const string SupplyDonorFallback = "MunitionsPallet1x1";

    private static readonly string[] InboardOptions =
    {
        "AGM1_single", "AGM1_double", "AGM1_quad", "AGM2_6Pod", "AGM_heavy_single",
        "ARM1_single", "RocketPod1_single", "Rocket2_4Pod",
        "bomb_125_double", "bomb_250_glide_single",
        "AAM1_double", "AAM2_single", "ECMPod1", "VG_Aegis_Pod",
    };

    private static readonly string[] MidWingOptions =
    {
        "AAM1_single", "AAM1_double", "IRMS1_single", "IRMS1_double", "AAM2_single",
        "AGM1_single", "AGM1_double", "RocketPod1_single", "Rocket2_4Pod",
        "bomb_125_double", "bomb_glide1_single",
        "ECMPod1", "JammingPod1", "VG_Aegis_Pod", "VG_AleX_Pod",
    };

    private static WeaponMount chinGunMount;
    private static WeaponMount sofTeamMount;
    private static WeaponMount halo8Mount;
    private static WeaponMount supplyMount;
    private static WeaponInfo chinGunInfo;

    internal static Turret FindChinTurret(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.weaponStations == null) return null;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation ws = aircraft.weaponStations[i];
            if (ws == null || ws.Weapons == null || ws.Weapons.Count == 0) continue;
            for (int w = 0; w < ws.Weapons.Count; w++)
            {
                Weapon wep = ws.Weapons[w];
                if (wep == null) continue;
                Turret t = wep.GetComponentInParent<Turret>(true);
                if (t != null) return t;
            }
        }
        return null;
    }

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Transform holder, Dictionary<string, Transform> nodes)
    {
        if (encyclopedia == null || encyclopedia.weaponMounts == null) return;
        List<WeaponMount> mounts = encyclopedia.weaponMounts;

        if (chinGunMount == null)
        {
            WeaponMount donorTurret = FindMount(mounts, TurretDonorPrimary);
            if (donorTurret == null) donorTurret = FindMount(mounts, TurretDonorFallback);
            if (donorTurret != null)
                chinGunMount = BuildChinTurretMount(donorTurret, holder, nodes);
        }

        if (sofTeamMount == null)
        {
            WeaponMount donorTroops = FindMount(mounts, TroopsDonorPrimary);
            if (donorTroops == null) donorTroops = FindMount(mounts, TroopsDonorFallback);
            if (donorTroops == null)
            {
                for (int i = 0; i < mounts.Count; i++)
                {
                    WeaponMount m = mounts[i];
                    if (m != null && m.Troops && m.jsonKey != Halo16Key && m.jsonKey != Halo8Key)
                    {
                        donorTroops = m;
                        break;
                    }
                }
            }
            if (donorTroops != null)
                sofTeamMount = CloneTroopMount(donorTroops, SofTeamKey, "SOF Assault Team (x8)", 8, 720f, holder);
        }

        if (halo8Mount == null)
        {
            WeaponMount donorHalo = FindMount(mounts, Halo16Key);
            if (donorHalo != null)
                halo8Mount = CloneTroopMount(donorHalo, Halo8Key, "SOF HALO Team (x8)", 8, 960f, holder);
        }

        if (supplyMount == null)
        {
            WeaponMount donorSupply = FindMount(mounts, SupplyDonorPrimary);
            if (donorSupply == null) donorSupply = FindMount(mounts, SupplyDonorFallback);
            if (donorSupply != null)
                supplyMount = CloneSupplyMount(donorSupply, SupplyKey, "463L Stealth Supply Pallet", 1500f, holder);
        }
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        RegisterOne(encyclopedia, chinGunMount, ChinGunKey);
        RegisterOne(encyclopedia, sofTeamMount, SofTeamKey);
        RegisterOne(encyclopedia, halo8Mount, Halo8Key);
        RegisterOne(encyclopedia, supplyMount, SupplyKey);
    }

    private static void RegisterOne(Encyclopedia encyclopedia, WeaponMount mount, string key)
    {
        if (mount == null) return;
        if (!encyclopedia.weaponMounts.Contains(mount))
            encyclopedia.weaponMounts.Add(mount);
        if (!encyclopedia.IndexLookup.Contains(mount))
        {
            ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(mount);
        }
        Encyclopedia.WeaponLookup[key] = mount;
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.weaponMounts.RemoveAll(m => m != null && (
            m.jsonKey == ChinGunKey || m.jsonKey == SofTeamKey || m.jsonKey == Halo8Key || m.jsonKey == SupplyKey));
    }

    internal static void Reset(Encyclopedia catalogue)
    {
        // Reverse registration order, so each mount is the last index entry and leaves no null slot.
        DestroyMount(ref supplyMount, SupplyKey, catalogue);
        DestroyMount(ref halo8Mount, Halo8Key, catalogue);
        DestroyMount(ref sofTeamMount, SofTeamKey, catalogue);
        DestroyMount(ref chinGunMount, ChinGunKey, catalogue);
        if (chinGunInfo != null) { Object.Destroy(chinGunInfo); chinGunInfo = null; }
    }

    private static void DestroyMount(ref WeaponMount mount, string key, Encyclopedia catalogue)
    {
        if (mount == null) return;
        Encyclopedia.WeaponLookup.Remove(key);
        if (catalogue != null)
        {
            catalogue.weaponMounts.Remove(mount);
            AirframePrefabBank.DropNetworkIndex(catalogue, mount);
        }
        if (mount.prefab != null && mount.prefab.transform.parent == AirframePrefabBank.Root)
            Object.Destroy(mount.prefab);
        Object.Destroy(mount);
        mount = null;
    }

    internal static void Refit(
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        List<WeaponMount> mounts)
    {
        // Disable donor VTOLTrainer1 built-in weapons cleanly before installing SV-78 stations
        if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
        {
            foreach (HardpointSet oldSet in aircraft.weaponManager.hardpointSets)
            {
                if (oldSet?.hardpoints == null) continue;
                foreach (Hardpoint oldHp in oldSet.hardpoints)
                {
                    if (oldHp?.BuiltInWeapons == null) continue;
                    foreach (Weapon w in oldHp.BuiltInWeapons)
                        if (w != null) w.enabled = false;
                }
            }
        }

        WeaponMount OptMount(string key) => string.IsNullOrEmpty(key) ? null : FindMount(mounts, key);
        List<WeaponMount> BuildOptions(string[] keys)
        {
            var list = new List<WeaponMount>(keys.Length + 1) { null };
            for (int i = 0; i < keys.Length; i++)
            {
                WeaponMount found = OptMount(keys[i]);
                if (found != null && !list.Contains(found)) list.Add(found);
            }
            return list;
        }

        Hardpoint MakeHardpoint(string anchorKey, string pylonShoeKey)
        {
            if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
            anchor.rotation = aircraft.transform.rotation;
            Renderer pylonRen = null;
            if (!string.IsNullOrEmpty(pylonShoeKey) && nodes.TryGetValue(pylonShoeKey, out Transform pTf) && pTf != null)
                pylonRen = pTf.GetComponent<Renderer>();
            Hardpoint.HardpointPylon[] pylonOpts = pylonRen != null
                ? new[] { new Hardpoint.HardpointPylon { renderer = pylonRen, mount = null, cargo = false } }
                : Array.Empty<Hardpoint.HardpointPylon>();
            if (pylonRen != null) pylonRen.enabled = false;
            return new Hardpoint
            {
                transform = anchor,
                part = anchor.GetComponentInParent<UnitPart>(true),
                bayDoors = Array.Empty<BayDoor>(),
                doorOpenDuration = 6f,
                Pylon = pylonRen,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = pylonOpts,
            };
        }

        var sets = new List<HardpointSet>(6);

        // Station 0: Faceted Stealth 30 mm Chin Chaingun Turret
        Hardpoint hpGun = MakeHardpoint("GunPosition", null);
        if (hpGun != null && chinGunMount != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Chin 30mm Stealth Turret",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Chin Turret",
                hardpoints = new List<Hardpoint> { hpGun },
                weaponOptions = new List<WeaponMount> { null, chinGunMount },
            });
        }

        // Stations 1 and 2: Inboard Low-Observable Wing Stations (L1 / R1, strictly inboard of proprotor sweep!)
        List<WeaponMount> inbOpts = BuildOptions(InboardOptions);
        Hardpoint hpL1 = MakeHardpoint("Hardpoint_L1", "BS_SV78_PylonShoe_L1");
        Hardpoint hpR1 = MakeHardpoint("Hardpoint_R1", "BS_SV78_PylonShoe_R1");
        if (hpL1 != null && hpR1 != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Inboard Station",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Inboard Wing",
                hardpoints = new List<Hardpoint> { hpL1 },
                weaponOptions = inbOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Inboard Station",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Inboard Wing",
                hardpoints = new List<Hardpoint> { hpR1 },
                weaponOptions = new List<WeaponMount>(inbOpts),
            });
        }

        // Stations 3 and 4: Mid-Wing Stealth Self-Defense / Strike Stations (L2 / R2)
        List<WeaponMount> midOpts = BuildOptions(MidWingOptions);
        Hardpoint hpL2 = MakeHardpoint("Hardpoint_L2", "BS_SV78_PylonShoe_L2");
        Hardpoint hpR2 = MakeHardpoint("Hardpoint_R2", "BS_SV78_PylonShoe_R2");
        if (hpL2 != null && hpR2 != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Mid-Wing Station",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Mid-Wing",
                hardpoints = new List<Hardpoint> { hpL2 },
                weaponOptions = midOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Mid-Wing Station",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Mid-Wing",
                hardpoints = new List<Hardpoint> { hpR2 },
                weaponOptions = new List<WeaponMount>(midOpts),
            });
        }

        // Station 5: Pressurised Stealth SOF Cabin (8 Ops / 8 HALO / 1,500 kg Supply Pallet / Clean)
        Hardpoint hpCabin = MakeHardpoint("Hardpoint_Cabin", null);
        if (hpCabin != null)
        {
            var cabinOpts = new List<WeaponMount>(4) { null };
            if (sofTeamMount != null) cabinOpts.Add(sofTeamMount);
            if (halo8Mount != null) cabinOpts.Add(halo8Mount);
            if (supplyMount != null) cabinOpts.Add(supplyMount);
            sets.Add(new HardpointSet
            {
                name = "Pressurised Cabin (8 Ops / Cargo)",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Cabin",
                hardpoints = new List<Hardpoint> { hpCabin },
                weaponOptions = cabinOpts,
            });
        }

        aircraft.weaponManager.hardpointSets = sets.ToArray();

        // Standard combat & special-operations loadouts (Preset 0 = SOF ASSAULT armed with gun + AGMs + AAMs + 8 SOF!)
        var standards = new List<StandardLoadout>(6);

        void AddPreset(string name, float fuel, WeaponMount gun, string inbKey, string midKey, WeaponMount cabin)
        {
            var list = new List<WeaponMount>(sets.Count);
            if (hpGun != null && chinGunMount != null) list.Add(gun);
            if (hpL1 != null && hpR1 != null)
            {
                WeaponMount m = OptMount(inbKey);
                list.Add(m);
                list.Add(m);
            }
            if (hpL2 != null && hpR2 != null)
            {
                WeaponMount m = OptMount(midKey);
                list.Add(m);
                list.Add(m);
            }
            if (hpCabin != null) list.Add(cabin);

            var lo = new Loadout(list.ConvertAll(Loadout.Mount.FromWeaponMountSafe));
            standards.Add(new StandardLoadout { Name = name, loadout = lo, FuelRatio = fuel });
        }

        WeaponMount defaultTroops = sofTeamMount != null ? sofTeamMount : halo8Mount;
        WeaponMount defaultHalo = halo8Mount != null ? halo8Mount : sofTeamMount;
        AddPreset("SOF ASSAULT", 1.00f, chinGunMount, "AGM1_double", "AAM1_double", defaultTroops);
        AddPreset("GUNSHIP / CAS", 0.85f, chinGunMount, "AGM1_quad", "Rocket2_4Pod", defaultTroops);
        AddPreset("SEAD / STRIKE", 0.90f, chinGunMount, "ARM1_single", "AAM2_single", defaultHalo);
        AddPreset("HALO DROP", 1.00f, chinGunMount, "AGM1_double", "AAM1_single", defaultHalo);
        if (supplyMount != null)
            AddPreset("STEALTH CARGO", 1.00f, chinGunMount, null, "AAM1_single", supplyMount);
        AddPreset("CLEAN STEALTH", 1.00f, chinGunMount, null, null, defaultTroops);

        // GUNSHIP / CAS stays the default player fit (it was loadouts[1] before 0.35).
        parameters.DefaultPlayerLoadout = standards[1].loadout;
        parameters.StandardLoadouts = standards.ToArray();
    }

    private static WeaponMount FindMount(List<WeaponMount> mounts, string key)
    {
        if (mounts == null || string.IsNullOrEmpty(key)) return null;
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && (mounts[i].jsonKey == key || mounts[i].name == key))
                return mounts[i];
        return null;
    }

    private static WeaponMount BuildChinTurretMount(WeaponMount donor, Transform holder, Dictionary<string, Transform> nodes)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = ChinGunKey;
        mount.jsonKey = ChinGunKey;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.turret = true;

        if (donor.info != null)
        {
            chinGunInfo = Object.Instantiate(donor.info);
            chinGunInfo.name = "WI_" + ChinGunKey;
            chinGunInfo.weaponName = "M230-S 30mm Stealth Chaingun";
            chinGunInfo.shortName = "30MM";
            chinGunInfo.description = "Low-observable faceted 30 mm precision chin chaingun for close-in SOF LZ suppression and self-defense.";
            mount.info = chinGunInfo;
        }

        if (donor.prefab != null && holder != null)
        {
            GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
            prefabCopy.name = ChinGunKey + "_Prefab";
            prefabCopy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            DisableAllRenderersAndColliders(prefabCopy);

            Gun gun = prefabCopy.GetComponentInChildren<Gun>(true);
            Turret turret = prefabCopy.GetComponentInChildren<Turret>(true);
            if (gun != null && chinGunInfo != null) gun.info = chinGunInfo;
            if (turret != null)
            {
                turret.traverseRange = 110f;
                turret.traverseRate = 85f;
                turret.elevationRate = 55f;
                turret.minElevation = -60f;
                turret.maxElevation = 8f;
            }

            if (gun != null && nodes != null &&
                nodes.TryGetValue("GunPosition", out Transform gunPos) && gunPos != null &&
                nodes.TryGetValue("GunMuzzle", out Transform gunMuzzle) && gunMuzzle != null)
            {
                Vector3 origin = prefabCopy.transform.position - gunPos.position;
                if (turret != null &&
                    nodes.TryGetValue("BS_SV78_GunTurret_Yaw", out Transform yawTf) && yawTf != null &&
                    nodes.TryGetValue("BS_SV78_GunTurret_Pitch", out Transform pitchTf) && pitchTf != null)
                {
                    turret.transform.position = origin + yawTf.position;
                    Transform elev = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
                    turret.elevationTransform = elev;
                    elev.position = origin + pitchTf.position;
                }
                var muzzleGo = new GameObject("Sv78ChinMuzzle");
                muzzleGo.transform.SetParent(gun.transform, false);
                muzzleGo.transform.SetPositionAndRotation(origin + gunMuzzle.position, Quaternion.identity);
                gun.muzzles = new[] { muzzleGo.transform };
                if (gun.muzzleParticles != null)
                {
                    for (int i = 0; i < gun.muzzleParticles.Length; i++)
                        if (gun.muzzleParticles[i] != null) gun.muzzleParticles[i].transform.position = muzzleGo.transform.position;
                }
            }
            mount.prefab = prefabCopy;
        }

        mount.emptyMass = 95f;
        mount.emptyDrag = 0.004f;
        mount.emptyRCS = 0.002f;
        mount.Initialize();
        mount.mountName = "30mm Stealth Chaingun (575 rds)";
        mount.mass = mount.emptyMass + (mount.info != null ? mount.ammo * mount.info.massPerRound : 180f);
        mount.drag = mount.emptyDrag;
        return mount;
    }

    private static WeaponMount CloneTroopMount(WeaponMount donor, string key, string displayName, int count, float massKg, Transform holder)
    {
        WeaponMount clone = Object.Instantiate(donor);
        clone.name = key;
        clone.jsonKey = key;
        clone.mountName = displayName;
        clone.ammo = count;
        clone.emptyMass = 0f;
        clone.mass = massKg;
        clone.emptyDrag = 0f;
        clone.drag = 0f;
        clone.emptyRCS = 0f;
        clone.Troops = true;
        clone.Cargo = false;
        if (donor.prefab != null && holder != null)
        {
            GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
            prefabCopy.name = key + "_Prefab";
            prefabCopy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Hide vanilla UH-90 Ibis / paratrooper donor meshes so zero floating/clipping soldiers ever appear:
            // SV-78 renders its own bespoke 8 seated SOF operators (`Int_CabinSoldiers`) squarely on `Int_JumpSeats`!
            DisableAllRenderersAndColliders(prefabCopy);
            foreach (MountedTroops mt in prefabCopy.GetComponentsInChildren<MountedTroops>(true))
            {
                if (mt == null) continue;
                // MountedTroops.Awake refills ammo from captureStrength, so the donor's size must be overwritten too.
                mt.captureStrength = count;
                mt.ammo = count;
                mt.mass = massKg;
            }
            clone.prefab = prefabCopy;
        }
        return clone;
    }

    private static WeaponMount CloneSupplyMount(WeaponMount donor, string key, string displayName, float massKg, Transform holder)
    {
        WeaponMount clone = Object.Instantiate(donor);
        clone.name = key;
        clone.jsonKey = key;
        clone.mountName = displayName;
        clone.ammo = 1;
        clone.emptyMass = 0f;
        clone.mass = massKg;
        clone.emptyDrag = 0f;
        clone.drag = 0f;
        clone.emptyRCS = 0f;
        clone.Cargo = true;
        clone.Troops = false;
        if (donor.prefab != null && holder != null)
        {
            GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
            prefabCopy.name = key + "_Prefab";
            prefabCopy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Hide donor pallet visual while mounted inside the cabin (SV-78 shows its own strapped `Int_CabinCargo`
            // 463L stealth pallet; releasing still spawns the real vanilla supply pallet unit cleanly!).
            DisableAllRenderersAndColliders(prefabCopy);
            clone.prefab = prefabCopy;
        }
        return clone;
    }

    private static void DisableAllRenderersAndColliders(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;
    }
}

/// <summary>
/// Controls both sliding plug doors (port &amp; starboard, 1.40 m aft slide, 120 kt interlock)
/// and dual rescue hoists + fold-out fast-rope bars (87 kt interlock) for SV-78 «Shearwater».
/// </summary>
internal sealed class Sv78DoorAndHoistOps : MonoBehaviour
{
    private const float DoorCycleSeconds = 1.6f;
    private const float HoistCycleSeconds = 1.8f;
    internal const float MaxHoistCableM = 14f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart centerPart;

    internal bool DoorsRequested { get; private set; }
    internal bool HoistRequested { get; private set; }
    internal bool DoorsOpen => DoorAmount > 0.05f;
    internal bool HoistDeployed => HoistAmount > 0.05f;

    internal float DoorAmount { get; private set; }
    internal float HoistAmount { get; private set; }

    // The hull (root part) has no joints and never detaches, so "intact" means it still has structure left.
    private bool CabinIntact => centerPart == null || centerPart.hitPoints > 25f;

    internal string DoorsBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            if (!CabinIntact) return "CABIN DAMAGED";
            return Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, true) ? null : "OVERSPEED (> 120 KT)";
        }
    }

    internal string HoistBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            if (!CabinIntact) return "CABIN DAMAGED";
            return Sv78OpsSafety.CanDeployHoist(aircraft.speed, true) ? null : "OVERSPEED (> 87 KT)";
        }
    }

    internal void Configure(UnitPart center) => centerPart = center;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null && centerPart == null)
            centerPart = aircraft.GetComponent<UnitPart>();
    }

    internal void RequestToggleDoors()
    {
        if (aircraft == null) return;
        if (!DoorsRequested && DoorsBlockedReason != null)
        {
            if (GameManager.IsLocalAircraft(aircraft))
                Sv78Control.Say("PLUG DOORS BLOCKED: " + DoorsBlockedReason);
            return;
        }
        Sv78Net.Request(aircraft, Sv78Net.DoorsAction, (byte)(DoorsRequested ? 0 : 1));
    }

    internal void RequestToggleHoist()
    {
        if (aircraft == null) return;
        if (!HoistRequested && HoistBlockedReason != null)
        {
            if (GameManager.IsLocalAircraft(aircraft))
                Sv78Control.Say("RESCUE HOIST BLOCKED: " + HoistBlockedReason);
            return;
        }
        Sv78Net.Request(aircraft, Sv78Net.HoistAction, (byte)(HoistRequested ? 0 : 1));
    }

    internal void SetDoorsRequested(bool open)
    {
        if (open && (aircraft.disabled || !Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, CabinIntact)))
            return;
        if (DoorsRequested == open) return;
        DoorsRequested = open;
        if (!open) HoistRequested = false;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(open ? "DEPRESSURIZING. PLUG DOORS SLIDING OPEN" : "PLUG DOORS SEALED AND PRESSURIZED");
    }

    internal void SetHoistRequested(bool deploy)
    {
        if (deploy && (aircraft.disabled || !Sv78OpsSafety.CanDeployHoist(aircraft.speed, CabinIntact)))
            return;
        if (HoistRequested == deploy) return;
        HoistRequested = deploy;
        if (deploy) DoorsRequested = true;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(deploy ? "DUAL HOIST AND FAST-ROPE BARS DEPLOYING" : "RESCUE HOISTS STOWING");
    }

    // The host's answer. It decides refusals and auto-stows, so the joined pilot is told here.
    internal void ApplyRemoteDoors(bool open)
    {
        if (DoorsRequested == open) return;
        DoorsRequested = open;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(open ? "DEPRESSURIZING. PLUG DOORS SLIDING OPEN" :
                !Sv78OpsSafety.ShouldAutoCloseSideDoors(aircraft.speed, CabinIntact) ? "PLUG DOORS SEALED AND PRESSURIZED" :
                CabinIntact ? "PLUG DOORS AUTO-SEALED ABOVE 128 KT" : "PLUG DOORS AUTO-SEALED. CABIN DAMAGED");
    }

    internal void ApplyRemoteHoist(bool deploy)
    {
        if (HoistRequested == deploy) return;
        HoistRequested = deploy;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(deploy ? "DUAL HOIST AND FAST-ROPE BARS DEPLOYING" :
                !Sv78OpsSafety.ShouldAutoStowHoist(aircraft.speed, CabinIntact) ? "RESCUE HOISTS STOWING" :
                CabinIntact ? "HOISTS AUTO-STOWED. SPEED LIMIT" : "HOISTS AUTO-STOWED. CABIN DAMAGED");
    }

    internal void EnsureDoorsOpenForInsertion()
    {
        if (DoorsRequested) return;
        if (aircraft != null && !aircraft.disabled && Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, CabinIntact))
            SetDoorsRequested(true);
    }

    private void Update()
    {
        if (aircraft == null) return;
        bool cabinIntact = CabinIntact;

        if (GameAccess.IsServer())
        {
            if (HoistRequested && (aircraft.disabled || Sv78OpsSafety.ShouldAutoStowHoist(aircraft.speed, cabinIntact)))
            {
                HoistRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) Sv78Control.Say(cabinIntact ? "HOISTS AUTO-STOWED. SPEED LIMIT" : "HOISTS AUTO-STOWED. CABIN DAMAGED");
                Sv78Net.Broadcast(aircraft);
            }
            if (DoorsRequested && (aircraft.disabled || Sv78OpsSafety.ShouldAutoCloseSideDoors(aircraft.speed, cabinIntact)))
            {
                DoorsRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) Sv78Control.Say(cabinIntact ? "PLUG DOORS AUTO-SEALED ABOVE 128 KT" : "PLUG DOORS AUTO-SEALED. CABIN DAMAGED");
                Sv78Net.Broadcast(aircraft);
            }
        }

        float dt = Time.deltaTime;
        DoorAmount = Mathf.MoveTowards(DoorAmount, DoorsRequested ? 1f : 0f, dt / DoorCycleSeconds);
        float hoistGoal = HoistRequested && DoorAmount > 0.35f ? 1f : 0f;
        HoistAmount = Mathf.MoveTowards(HoistAmount, hoistGoal, dt / HoistCycleSeconds);
    }
}
