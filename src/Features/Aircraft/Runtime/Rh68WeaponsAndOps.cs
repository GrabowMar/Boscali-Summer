using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Pure recon &amp; heavy Shuriken-class internal-strike weapon stations for RH-68 «Sparrowhawk»
/// (ZERO cargo, ZERO passenger cabin, ZERO external wing pylons):
///  - Station 0 (`GunPosition`): Comanche 180°-retractable chin stealth turret (`BS_RH68_ChinGun30mm` 30 mm AP / `BS_RH68_ChinGun20mm` 20 mm rotary)
///  - Stations 1–4 (`Hardpoint_Flank_L/R` + `Hardpoint_Flank_Out_L/R`): Thunder twin 88° gull-flap flank bays + dual-tier swing-out parallelogram arms
///  - Stations 5 &amp; 6 (`Hardpoint_Belly_L/R`): Shuriken 98° split-door ventral bay + pantograph drop-trapeze
///  - Station 7 (`Hardpoint_NoseVLS`): Thunder 3×4 (12-cell) dorsal-nose sliding micro-VLS cassette (`BS_RH68_VlsIrmS1x4` / `BS_RH68_VlsAam1x4`)
/// </summary>
internal static class Rh68WeaponStores
{
    internal const string ChinGun30Key = "BS_RH68_ChinGun30mm";
    internal const string ChinGunKey = "BS_RH68_ChinGun20mm";
    internal const string VlsIrmQuadKey = "BS_RH68_VlsIrmS1x4";
    internal const string VlsAamQuadKey = "BS_RH68_VlsAam1x4";

    private const string Turret30Donor = "turret_30mm_chaingun";
    private const string Turret20Donor = "turret_20mm_rotary";
    internal const int ChinGun30Rounds = 360;
    internal const int ChinGunRounds = 600;

    private static readonly string[] FlankUpperOptions =
    {
        "AGM1_quad", "AGM2_6Pod", "AGM1_triple", "AGM1_double",
        "VG_Wasp_Pod", "VG_Hornet_Pod", "RocketPod1_triple", "Rocket2_4Pod", "RocketPod1_single",
        "ARM1_single", "AGM_heavy_single", "bomb_250_glide_single",
        "AAM1_double", "IRMS1_double", "AAM2_single",
        "VG_Kestrel_Sled", "VG_Aegis_Pod", "VG_AleX_Pod", "ECMPod1",
    };

    private static readonly string[] FlankLowerOptions =
    {
        "VG_Wasp_Pod", "VG_Hornet_Pod", "AGM1_quad", "AGM2_6Pod", "AGM1_triple", "AGM1_double",
        "RocketPod1_triple", "Rocket2_4Pod", "RocketPod1_single",
        "ARM1_single", "AGM_heavy_single", "bomb_250_glide_single",
        "AAM1_double", "IRMS1_double", "AAM2_single",
        "VG_Kestrel_Sled", "VG_Aegis_Pod", "VG_AleX_Pod", "ECMPod1",
    };

    private static readonly string[] BellyTrapezeOptions =
    {
        "bomb_250_glide_double", "bomb_250_glide_single", "bomb_500_glide_single", "bomb_500_single", "bomb_125_double",
        "ARM1_single", "ARM2_single", "AGM_heavy_single", "AGM_heavy_double",
        "AGM1_quad", "AGM1_triple", "AGM2_6Pod", "AGM1_double",
        "VG_Crockett_Double", "VG_Crockett_Single", "VG_Tecton_Mount", "VG_Kestrel_Sled",
        "VG_Wasp_Pod", "VG_Hornet_Pod", "RocketPod1_triple", "Rocket2_4Pod", "RocketPod1_single",
        "AAM2_single", "AAM1_double", "IRMS1_double",
        "VG_Aegis_Pod", "VG_AleX_Pod", "ECMPod1", "JammingPod1",
    };

    private static readonly string[] NoseVlsOptions =
    {
        VlsIrmQuadKey, VlsAamQuadKey, "IRMS1_double", "AAM1_double", "IRMS1_single", "AAM1_single",
        "VG_Aegis_Pod", "VG_Wasp_Pod", "VG_AleX_Pod", "ECMPod1",
    };

    private static readonly string[] StubInboardOptions =
    {
        "RocketPod1_single", "RocketPod1_triple", "VG_Hornet_Pod", "VG_Wasp_Pod", "Rocket2_4Pod",
        "AGM1_quad", "AGM2_6Pod", "AGM_heavy_single", "ARM1_single", "ARM2_single",
        "bomb_250_glide_double", "bomb_250_glide_single", "bomb_500_glide_single",
        "VG_Crockett_Single", "VG_Tecton_Mount", "VG_Kestrel_Sled",
        "AAM2_single", "AAM1_double", "IRMS1_double", "ECMPod1",
    };

    private static readonly string[] StubOutboardOptions =
    {
        "AGM1_quad", "AGM1_triple", "AGM2_6Pod", "AGM_heavy_single", "ARM1_single",
        "VG_Wasp_Pod", "VG_Hornet_Pod", "Rocket2_4Pod", "RocketPod1_single",
        "AAM1_double", "IRMS1_double", "AAM2_single",
        "VG_Aegis_Pod", "VG_AleX_Pod", "ECMPod1",
    };

    private static WeaponMount chinGun30Mount;
    private static WeaponInfo chinGun30Info;
    private static WeaponMount chinGunMount;
    private static WeaponInfo chinGunInfo;
    private static WeaponMount vlsIrmQuadMount;
    private static WeaponMount vlsAamQuadMount;

    internal static Turret FindChinTurret(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.weaponStations == null || aircraft.weaponStations.Count == 0) return null;
        WeaponStation ws = aircraft.weaponStations[0];
        if (ws == null || ws.Weapons == null) return null;
        for (int w = 0; w < ws.Weapons.Count; w++)
        {
            Weapon wep = ws.Weapons[w];
            if (wep == null) continue;
            Turret t = wep.GetComponentInParent<Turret>(true);
            if (t != null) return t;
        }
        return null;
    }

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Transform holder, Dictionary<string, Transform> nodes)
    {
        if (encyclopedia == null || encyclopedia.weaponMounts == null) return;
        List<WeaponMount> mounts = encyclopedia.weaponMounts;

        if (chinGun30Mount == null)
        {
            WeaponMount donor30 = FindMount(mounts, Turret30Donor);
            if (donor30 == null) donor30 = FindMount(mounts, Turret20Donor);
            if (donor30 != null)
            {
                chinGun30Mount = BuildChinTurretMount(
                    donor30, holder, nodes, ChinGun30Key,
                    "M230-S 30mm Stealth", "30MM",
                    "Retractable 180°-stowing 30×113 mm armor-piercing stealth chin autocannon (360 rds, 720 rpm) concealed behind serrated RAM chin doors.",
                    "M230-S 30mm AP (360 rds)",
                    ChinGun30Rounds, 720f, 1100f, 148f, out chinGun30Info);
            }
        }

        if (chinGunMount == null)
        {
            WeaponMount donor20 = FindMount(mounts, Turret20Donor);
            if (donor20 == null) donor20 = FindMount(mounts, Turret30Donor);
            if (donor20 != null)
            {
                chinGunMount = BuildChinTurretMount(
                    donor20, holder, nodes, ChinGunKey,
                    "XM301-S 20mm Stealth Rotary", "20MM",
                    "Retractable 180°-stowing 20×102 mm 3-barrel rotary chin cannon (600 rds, 1,500 rpm) concealed behind serrated RAM chin doors.",
                    "XM301-S 20mm Rotary (600 rds)",
                    ChinGunRounds, 1500f, 1030f, 125f, out chinGunInfo);
            }
        }

        if (vlsIrmQuadMount == null)
        {
            WeaponMount irmDonor = FindMount(mounts, "IRMS1_double");
            if (irmDonor != null)
                vlsIrmQuadMount = BuildVlsQuadMount(irmDonor, holder, VlsIrmQuadKey, "VLS IRM-S1 x4");
        }

        if (vlsAamQuadMount == null)
        {
            WeaponMount aamDonor = FindMount(mounts, "AAM1_double");
            if (aamDonor != null)
                vlsAamQuadMount = BuildVlsQuadMount(aamDonor, holder, VlsAamQuadKey, "VLS MMR-S3 x4");
        }
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        RegisterCustomMount(encyclopedia, chinGun30Mount);
        RegisterCustomMount(encyclopedia, chinGunMount);
        RegisterCustomMount(encyclopedia, vlsIrmQuadMount);
        RegisterCustomMount(encyclopedia, vlsAamQuadMount);
    }

    private static void RegisterCustomMount(Encyclopedia encyclopedia, WeaponMount mount)
    {
        if (encyclopedia == null || mount == null) return;
        if (!encyclopedia.weaponMounts.Contains(mount))
            encyclopedia.weaponMounts.Add(mount);
        if (!encyclopedia.IndexLookup.Contains(mount))
        {
            ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(mount);
        }
        if (!string.IsNullOrEmpty(mount.jsonKey))
            Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.weaponMounts.RemoveAll(m => m != null && (
            m.jsonKey == ChinGun30Key ||
            m.jsonKey == ChinGunKey ||
            m.jsonKey == VlsIrmQuadKey ||
            m.jsonKey == VlsAamQuadKey));
    }

    internal static void Reset(Encyclopedia catalogue)
    {
        // Reverse registration order so IndexLookup tail trims cleanly.
        DestroyCustomMount(catalogue, ref vlsAamQuadMount);
        DestroyCustomMount(catalogue, ref vlsIrmQuadMount);
        DestroyCustomMount(catalogue, ref chinGunMount);
        DestroyCustomMount(catalogue, ref chinGun30Mount);
        if (chinGunInfo != null) { Object.Destroy(chinGunInfo); chinGunInfo = null; }
        if (chinGun30Info != null) { Object.Destroy(chinGun30Info); chinGun30Info = null; }
    }

    private static void DestroyCustomMount(Encyclopedia catalogue, ref WeaponMount mount)
    {
        if (mount == null) return;
        if (!string.IsNullOrEmpty(mount.jsonKey))
            Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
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
        if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
        {
            foreach (HardpointSet oldSet in aircraft.weaponManager.hardpointSets)
            {
                if (oldSet == null || oldSet.hardpoints == null) continue;
                foreach (Hardpoint oldHp in oldSet.hardpoints)
                {
                    if (oldHp == null || oldHp.BuiltInWeapons == null) continue;
                    foreach (Weapon w in oldHp.BuiltInWeapons)
                        if (w != null) w.enabled = false;
                }
            }
        }

        WeaponMount OptMount(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (key == ChinGun30Key && chinGun30Mount != null) return chinGun30Mount;
            if (key == ChinGunKey && chinGunMount != null) return chinGunMount;
            if (key == VlsIrmQuadKey && vlsIrmQuadMount != null) return vlsIrmQuadMount;
            if (key == VlsAamQuadKey && vlsAamQuadMount != null) return vlsAamQuadMount;
            return FindMount(mounts, key);
        }

        WeaponMount FirstAvailable(params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                WeaponMount found = OptMount(keys[i]);
                if (found != null) return found;
            }
            return null;
        }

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

        var zoneRelays = new Rh68BayDoorRelay[4];
        for (int z = 0; z < 4; z++)
        {
            var relayGo = new GameObject("Rh68BayRelay_Z" + z);
            relayGo.transform.SetParent(aircraft.transform, false);
            Rh68BayDoorRelay relay = relayGo.AddComponent<Rh68BayDoorRelay>();
            relay.Configure(z);
            zoneRelays[z] = relay;
        }

        Hardpoint MakeInternalHardpoint(string anchorKey, int zoneIndex)
        {
            if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
            anchor.rotation = aircraft.transform.rotation;
            BayDoor[] doors = zoneIndex >= 0 && zoneIndex < zoneRelays.Length && zoneRelays[zoneIndex] != null
                ? new BayDoor[] { zoneRelays[zoneIndex] }
                : Array.Empty<BayDoor>();
            return new Hardpoint
            {
                transform = anchor,
                part = anchor.GetComponentInParent<UnitPart>(true),
                bayDoors = doors,
                doorOpenDuration = 4.5f,
                Pylon = null,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
        }

        Transform EnsureFlankOutboardAnchor(string outKey, string inKey, string armOutKey, string armKey, float sideSign)
        {
            if (nodes.TryGetValue(outKey, out Transform existing) && existing != null) return existing;
            if (!nodes.TryGetValue(inKey, out Transform inboard) || inboard == null) return null;
            Transform parent = nodes.TryGetValue(armOutKey, out Transform armOut) && armOut != null
                ? armOut
                : (nodes.TryGetValue(armKey, out Transform arm) && arm != null ? arm : inboard.parent);
            var go = new GameObject(outKey) { layer = inboard.gameObject.layer };
            Transform tf = go.transform;
            tf.SetParent(parent, false);
            // Horizontal side-by-side outboard rail at identical elevation (ZERO downward drop into stub wing).
            tf.position = inboard.position + aircraft.transform.TransformVector(new Vector3(sideSign * 0.224f, 0f, 0f));
            tf.rotation = aircraft.transform.rotation;
            nodes[outKey] = tf;
            return tf;
        }

        var sets = new List<HardpointSet>(12);

        // Station 0: Comanche 180°-Retractable Stealth Chin Turret (30 mm AP or 20 mm Rotary)
        Hardpoint hpGun = MakeInternalHardpoint("GunPosition", 0);
        WeaponMount primaryGun = chinGun30Mount != null ? chinGun30Mount : chinGunMount;
        WeaponMount rotaryGun = chinGunMount != null ? chinGunMount : chinGun30Mount;
        if (hpGun != null && primaryGun != null)
        {
            var gunOpts = new List<WeaponMount>(3) { null };
            if (chinGun30Mount != null) gunOpts.Add(chinGun30Mount);
            if (chinGunMount != null && !gunOpts.Contains(chinGunMount)) gunOpts.Add(chinGunMount);
            sets.Add(new HardpointSet
            {
                name = "Chin Stealth Cannon",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Chin Turret",
                hardpoints = new List<Hardpoint> { hpGun },
                weaponOptions = gunOpts,
            });
        }

        // Stations 1 & 2: Twin Thunder Flank Inboard Horizontal Rails (88° gull-flap + 3-stage telescopic horizontal boom)
        List<WeaponMount> flankUpperOpts = BuildOptions(FlankUpperOptions);
        Hardpoint hpFlankL = MakeInternalHardpoint("Hardpoint_Flank_L", 1);
        Hardpoint hpFlankR = MakeInternalHardpoint("Hardpoint_Flank_R", 1);
        if (hpFlankL != null && hpFlankR != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Flank Inboard Rail",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Flank Inboard Rails",
                hardpoints = new List<Hardpoint> { hpFlankL },
                weaponOptions = flankUpperOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Flank Inboard Rail",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Flank Inboard Rails",
                hardpoints = new List<Hardpoint> { hpFlankR },
                weaponOptions = new List<WeaponMount>(flankUpperOpts),
            });
        }

        // Stations 3 & 4: Twin Thunder Flank Outboard Horizontal Rails (side-by-side Stage-3 telescopic rail, ZERO wing clip!)
        EnsureFlankOutboardAnchor("Hardpoint_Flank_Out_L", "Hardpoint_Flank_L", "BayFlankArmOut_L", "BayFlankArm_L", -1f);
        EnsureFlankOutboardAnchor("Hardpoint_Flank_Out_R", "Hardpoint_Flank_R", "BayFlankArmOut_R", "BayFlankArm_R", 1f);
        List<WeaponMount> flankLowerOpts = BuildOptions(FlankLowerOptions);
        Hardpoint hpFlankOutL = MakeInternalHardpoint("Hardpoint_Flank_Out_L", 1);
        Hardpoint hpFlankOutR = MakeInternalHardpoint("Hardpoint_Flank_Out_R", 1);
        if (hpFlankOutL != null && hpFlankOutR != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Flank Outboard Rail",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Flank Outboard Rails",
                hardpoints = new List<Hardpoint> { hpFlankOutL },
                weaponOptions = flankLowerOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Flank Outboard Rail",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Flank Outboard Rails",
                hardpoints = new List<Hardpoint> { hpFlankOutR },
                weaponOptions = new List<WeaponMount>(flankLowerOpts),
            });
        }

        // Stations 5 & 6: Shuriken Ventral Internal Drop-Trapeze Bay (98° split doors)
        List<WeaponMount> bellyOpts = BuildOptions(BellyTrapezeOptions);
        Hardpoint hpBellyL = MakeInternalHardpoint("Hardpoint_Belly_L", 2);
        Hardpoint hpBellyR = MakeInternalHardpoint("Hardpoint_Belly_R", 2);
        if (hpBellyL != null && hpBellyR != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Ventral Trapeze",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Ventral Trapeze",
                hardpoints = new List<Hardpoint> { hpBellyL },
                weaponOptions = bellyOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Ventral Trapeze",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Ventral Trapeze",
                hardpoints = new List<Hardpoint> { hpBellyR },
                weaponOptions = new List<WeaponMount>(bellyOpts),
            });
        }

        // Station 7: Thunder 3×4 (12-Cell) Dorsal-Nose Micro-VLS Cassette
        List<WeaponMount> vlsOpts = BuildOptions(NoseVlsOptions);
        Hardpoint hpVls = MakeInternalHardpoint("Hardpoint_NoseVLS", 3);
        if (hpVls != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Dorsal-Nose Micro-VLS (12-Cell)",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Nose VLS",
                hardpoints = new List<Hardpoint> { hpVls },
                weaponOptions = vlsOpts,
            });
        }

        // Stations 8–11: Shuriken Lower Swept-Anhedral Stub Weapon Wings (empty on pure-stealth presets; full Beast Mode on Overkill!)
        List<WeaponMount> stubInOpts = BuildOptions(StubInboardOptions);
        Hardpoint hpStubInL = MakeInternalHardpoint("Hardpoint_StubIn_L", 4);
        Hardpoint hpStubInR = MakeInternalHardpoint("Hardpoint_StubIn_R", 4);
        if (hpStubInL != null && hpStubInR != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Shuriken Stub Inboard",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Stub Inboard",
                hardpoints = new List<Hardpoint> { hpStubInL },
                weaponOptions = stubInOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Shuriken Stub Inboard",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Stub Inboard",
                hardpoints = new List<Hardpoint> { hpStubInR },
                weaponOptions = new List<WeaponMount>(stubInOpts),
            });
        }

        List<WeaponMount> stubOutOpts = BuildOptions(StubOutboardOptions);
        Hardpoint hpStubOutL = MakeInternalHardpoint("Hardpoint_StubOut_L", 4);
        Hardpoint hpStubOutR = MakeInternalHardpoint("Hardpoint_StubOut_R", 4);
        if (hpStubOutL != null && hpStubOutR != null)
        {
            sets.Add(new HardpointSet
            {
                name = "Left Shuriken Stub Outboard",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Stub Outboard",
                hardpoints = new List<Hardpoint> { hpStubOutL },
                weaponOptions = stubOutOpts,
            });
            sets.Add(new HardpointSet
            {
                name = "Right Shuriken Stub Outboard",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = true,
                SymmetryName = "Stub Outboard",
                hardpoints = new List<Hardpoint> { hpStubOutR },
                weaponOptions = new List<WeaponMount>(stubOutOpts),
            });
        }

        aircraft.weaponManager.hardpointSets = sets.ToArray();

        // 7 Pure-Stealth + Shuriken Beast-Mode Combat Presets (ZERO cargo/pax, ZERO upper main-wing pylons)
        var standards = new List<StandardLoadout>(7);

        void AddPreset(string name, float fuel, WeaponMount gun, WeaponMount flankUp, WeaponMount flankLo, WeaponMount belly, WeaponMount vls, WeaponMount stubIn, WeaponMount stubOut)
        {
            var list = new List<WeaponMount>(sets.Count);
            if (hpGun != null && primaryGun != null) list.Add(gun);
            if (hpFlankL != null && hpFlankR != null) { list.Add(flankUp); list.Add(flankUp); }
            if (hpFlankOutL != null && hpFlankOutR != null) { list.Add(flankLo); list.Add(flankLo); }
            if (hpBellyL != null && hpBellyR != null) { list.Add(belly); list.Add(belly); }
            if (hpVls != null) list.Add(vls);
            if (hpStubInL != null && hpStubInR != null) { list.Add(stubIn); list.Add(stubIn); }
            if (hpStubOutL != null && hpStubOutR != null) { list.Add(stubOut); list.Add(stubOut); }
            var lo = new Loadout(list.ConvertAll(Loadout.Mount.FromWeaponMountSafe));
            standards.Add(new StandardLoadout { Name = name, loadout = lo, FuelRatio = fuel });
        }

        // Pure Stealth Default (0.0055 clean RCS — all 4 internal zones armed, stub wings clean!)
        AddPreset("DEEP STRIKE", 1.00f, primaryGun,
            FirstAvailable("AGM1_quad", "AGM1_double"),
            FirstAvailable("VG_Wasp_Pod", "Rocket2_4Pod", "AGM1_double"),
            FirstAvailable("bomb_250_glide_single", "ARM1_single", "AGM1_triple"),
            FirstAvailable(VlsIrmQuadKey, "IRMS1_double", "AAM1_double"),
            null, null);

        // Full 12-Station Shuriken Overkill Gunship (all 4 internal zones + all 4 slung stub-wing stations!)
        AddPreset("SHURIKEN OVERKILL", 0.92f, primaryGun,
            FirstAvailable("AGM1_quad", "AGM1_double"),
            FirstAvailable("AGM1_quad", "VG_Wasp_Pod", "AGM1_double"),
            FirstAvailable("bomb_250_glide_double", "bomb_250_glide_single", "ARM1_single"),
            FirstAvailable(VlsIrmQuadKey, "IRMS1_double", "AAM1_double"),
            FirstAvailable("RocketPod1_single", "VG_Hornet_Pod", "Rocket2_4Pod"),
            FirstAvailable("AGM1_quad", "AGM_heavy_single", "IRMS1_double"));

        AddPreset("ARMOR HUNTER", 0.90f, primaryGun,
            FirstAvailable("AGM2_6Pod", "AGM1_quad"),
            FirstAvailable("AGM1_quad", "AGM1_triple"),
            FirstAvailable("AGM_heavy_single", "AGM1_triple", "AGM1_double"),
            FirstAvailable(VlsIrmQuadKey, "IRMS1_double", "AAM1_double"),
            FirstAvailable("AGM_heavy_single", "AGM1_quad"),
            FirstAvailable("AGM1_quad", "AGM1_triple"));

        AddPreset("ROCKET STORM", 0.85f, rotaryGun,
            FirstAvailable("VG_Hornet_Pod", "RocketPod1_triple", "Rocket2_4Pod"),
            FirstAvailable("Rocket2_4Pod", "RocketPod1_single"),
            FirstAvailable("VG_Wasp_Pod", "Rocket2_4Pod", "RocketPod1_single"),
            FirstAvailable(VlsAamQuadKey, "AAM1_double", "IRMS1_double"),
            FirstAvailable("RocketPod1_triple", "RocketPod1_single", "VG_Hornet_Pod"),
            FirstAvailable("VG_Hornet_Pod", "Rocket2_4Pod", "RocketPod1_single"));

        AddPreset("SEAD / DEAD", 0.95f, primaryGun,
            FirstAvailable("ARM1_single", "AGM_heavy_single", "AGM1_quad"),
            FirstAvailable("AGM1_quad", "AGM1_triple"),
            FirstAvailable("ARM1_single", "bomb_250_glide_single"),
            FirstAvailable("VG_Aegis_Pod", VlsIrmQuadKey, "IRMS1_double"),
            FirstAvailable("ARM1_single", "AGM_heavy_single"),
            FirstAvailable("AGM1_quad", "AAM1_double"));

        // Pure Stealth Recon (0.0055 RCS — stub wings clean)
        AddPreset("STEALTH RECON", 1.00f, rotaryGun,
            FirstAvailable("AGM1_double", "AAM1_double"),
            FirstAvailable("AAM1_double", "IRMS1_double"),
            FirstAvailable("VG_AleX_Pod", "ECMPod1", "AAM1_single"),
            FirstAvailable(VlsIrmQuadKey, "IRMS1_double", "AAM1_double"),
            null, null);

        // Pure Stealth CCA Standoff (0.0055 RCS — stub wings clean)
        AddPreset("CCA STANDOFF", 1.00f, primaryGun,
            FirstAvailable("AGM_heavy_single", "ARM1_single", "AGM1_quad"),
            FirstAvailable("VG_Kestrel_Sled", "AGM1_triple", "AGM1_double"),
            FirstAvailable("bomb_500_glide_single", "bomb_250_glide_single", "ARM1_single"),
            FirstAvailable(VlsAamQuadKey, "AAM1_double", "IRMS1_double"),
            null, null);

        parameters.DefaultPlayerLoadout = standards[0].loadout; // DEEP STRIKE (pure stealth)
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

    private static WeaponMount BuildChinTurretMount(
        WeaponMount donor,
        Transform holder,
        Dictionary<string, Transform> nodes,
        string key,
        string weaponName,
        string shortName,
        string description,
        string mountLabel,
        int rounds,
        float fireRateRpm,
        float muzzleVelocity,
        float emptyMassKg,
        out WeaponInfo createdInfo)
    {
        createdInfo = null;
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = key;
        mount.jsonKey = key;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.turret = true;

        if (donor.info != null)
        {
            createdInfo = Object.Instantiate(donor.info);
            createdInfo.name = "WI_" + key;
            createdInfo.weaponName = weaponName;
            createdInfo.shortName = shortName;
            createdInfo.description = description;
            createdInfo.muzzleVelocity = muzzleVelocity;
            mount.info = createdInfo;
        }

        if (donor.prefab != null && holder != null)
        {
            GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
            prefabCopy.name = key + "_Prefab";
            prefabCopy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            DisableAllRenderersAndColliders(prefabCopy);

            Gun gun = prefabCopy.GetComponentInChildren<Gun>(true);
            Turret turret = prefabCopy.GetComponentInChildren<Turret>(true);
            if (gun != null)
            {
                if (createdInfo != null) gun.info = createdInfo;
                gun.magazineCapacity = rounds;
                gun.magazines = 0;
                gun.fireRate = fireRateRpm;
            }
            if (turret != null)
            {
                turret.traverseRange = 110f;
                turret.traverseRate = 95f;
                turret.elevationRate = 65f;
                turret.minElevation = -55f;
                turret.maxElevation = 10f;
            }

            if (gun != null && nodes != null &&
                nodes.TryGetValue("GunPosition", out Transform gunPos) && gunPos != null &&
                nodes.TryGetValue("GunMuzzle", out Transform gunMuzzle) && gunMuzzle != null)
            {
                Vector3 origin = prefabCopy.transform.position - gunPos.position;
                if (turret != null &&
                    nodes.TryGetValue("ChinGunYoke", out Transform yawTf) && yawTf != null &&
                    nodes.TryGetValue("ChinGunPitch", out Transform pitchTf) && pitchTf != null)
                {
                    // Place turret origin at deployed drop position (-0.24 m below stowed ChinGunDrop)
                    Vector3 dropVec = Vector3.down * Rh68WeaponBaysState.GunDropM;
                    turret.transform.position = origin + yawTf.position + dropVec;
                    Transform elev = turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
                    turret.elevationTransform = elev;
                    elev.position = origin + pitchTf.position + dropVec;
                }
                var muzzleGo = new GameObject("Rh68ChinMuzzle");
                muzzleGo.transform.SetParent(gun.transform, false);
                muzzleGo.transform.SetPositionAndRotation(
                    origin + gunMuzzle.position + Vector3.down * Rh68WeaponBaysState.GunDropM,
                    Quaternion.identity);
                gun.muzzles = new[] { muzzleGo.transform };
                if (gun.muzzleParticles != null)
                {
                    for (int i = 0; i < gun.muzzleParticles.Length; i++)
                    {
                        ParticleSystem ps = gun.muzzleParticles[i];
                        if (ps == null) continue;
                        ps.transform.position = muzzleGo.transform.position;
                        // DisableAllRenderersAndColliders disabled the particle renderer; re-enable muzzle flash rendering.
                        foreach (ParticleSystemRenderer psr in ps.GetComponentsInChildren<ParticleSystemRenderer>(true))
                            if (psr != null) psr.enabled = true;
                    }
                }
            }
            mount.prefab = prefabCopy;
        }

        mount.emptyMass = emptyMassKg;
        mount.emptyDrag = 0.002f;
        mount.emptyRCS = 0.001f;
        mount.Initialize();
        mount.mountName = mountLabel;
        mount.ammo = rounds;
        mount.mass = mount.emptyMass + (mount.info != null ? rounds * mount.info.massPerRound : 128f);
        mount.drag = mount.emptyDrag;
        return mount;
    }

    private static WeaponMount BuildVlsQuadMount(WeaponMount donor, Transform holder, string key, string label)
    {
        if (donor == null || donor.prefab == null || holder == null) return null;
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = key;
        mount.jsonKey = key;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.missileBay = true;
        mount.dontAutomaticallyAddToEncyclopedia = true;

        GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
        prefabCopy.name = key + "_Prefab";
        prefabCopy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        // Expand donor double-rail / launcher cleanly to 4 compact rounds inside the 3×4 Nose VLS cassette.
        Weapon[] weapons = prefabCopy.GetComponentsInChildren<Weapon>(true);
        MissileLauncher expandedLauncher = null;
        if (weapons.Length == 1 && weapons[0] is MissileLauncher ml)
        {
            ml.ammo = Math.Max(4, ml.ammo * 2);
            expandedLauncher = ml;
            mount.ammo = ml.ammo;
        }
        else if (weapons.Length == 2 && weapons[0] != null && weapons[1] != null)
        {
            Vector3[] cellOffsets =
            {
                new Vector3(-0.085f, 0f, +0.11f),
                new Vector3(+0.085f, 0f, +0.11f),
                new Vector3(-0.085f, 0f, -0.11f),
                new Vector3(+0.085f, 0f, -0.11f),
            };
            weapons[0].transform.localPosition = cellOffsets[0];
            weapons[1].transform.localPosition = cellOffsets[1];
            GameObject c2 = Object.Instantiate(weapons[0].gameObject, weapons[0].transform.parent, false);
            c2.name = weapons[0].gameObject.name + "_Vls3";
            c2.transform.localPosition = cellOffsets[2];
            GameObject c3 = Object.Instantiate(weapons[1].gameObject, weapons[1].transform.parent, false);
            c3.name = weapons[1].gameObject.name + "_Vls4";
            c3.transform.localPosition = cellOffsets[3];
            mount.ammo = 4;
        }

        mount.prefab = prefabCopy;
        mount.emptyMass = 22f;
        mount.emptyDrag = 0f;
        mount.emptyRCS = 0f;
        mount.Initialize();
        if (expandedLauncher != null)
        {
            mount.ammo = expandedLauncher.ammo;
            if (mount.info != null)
                mount.mass = mount.emptyMass + mount.info.massPerRound * expandedLauncher.ammo;
        }
        mount.mountName = label;
        mount.drag = 0f;
        mount.RCS = 0f;
        return mount;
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
/// Native <see cref="BayDoor"/> relay attached to RH-68 internal hardpoints so Nuclear Option's
/// <see cref="Hardpoint.SpringOpenBayDoors"/> and <see cref="Hardpoint.SetBayDoorsInstant"/> drive
/// <see cref="Rh68WeaponBays"/> directly without rotating any transform itself.
/// </summary>
internal sealed class Rh68BayDoorRelay : BayDoor
{
    [SerializeField] private int zoneIndex;
    private Rh68WeaponBays bays;

    internal void Configure(int zone)
    {
        zoneIndex = zone;
        enabled = false;
    }

    public override void Awake()
    {
        enabled = false;
    }

    public override void FixedUpdate()
    {
        enabled = false;
    }

    public override void OpenDoor(float duration)
    {
        ResolveBays();
        if (bays != null)
            bays.NotifyZoneFired(zoneIndex, duration > 0.5f ? duration : 4.5f);
    }

    public override bool IsOpen()
    {
        ResolveBays();
        return bays == null || bays.IsZoneReadyToFire(zoneIndex);
    }

    public override void SetOpenInstant(bool open)
    {
        ResolveBays();
        if (bays != null)
            bays.SetPreviewInstant(open);
    }

    private void ResolveBays()
    {
        if (bays == null)
            bays = GetComponentInParent<Rh68WeaponBays>();
    }
}

/// <summary>
/// Runtime controller for all 4 concealed internal weapon zones + recessed EO/IR + ground-only XVS clamshell hatch.
/// Reliably pre-deploys selected internal missile/rocket/bomb zones horizontally when airborne (preserving flush stealth
/// on ground, in EMCON Silent, and during >220 kt dash), integrates natively with <see cref="Rh68BayDoorRelay"/>,
/// and prevents firing through closed doors or showing stores before doors clear.
/// </summary>
internal sealed class Rh68WeaponBays : MonoBehaviour
{
    private const float PostFireHoldSeconds = 4.5f;
    private const float SelectReleaseGraceSeconds = 1.25f;
    private const float StoreSyncIntervalSeconds = 0.45f;

    private readonly Rh68WeaponBaysState state = new Rh68WeaponBaysState();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart centerPart;
    [SerializeField] private UnitPart nosePart;
    [SerializeField] private Transform flankAnchorL;
    [SerializeField] private Transform flankAnchorR;
    [SerializeField] private Transform flankOutAnchorL;
    [SerializeField] private Transform flankOutAnchorR;
    [SerializeField] private Transform bellyAnchorL;
    [SerializeField] private Transform bellyAnchorR;
    [SerializeField] private Transform vlsAnchor;
    [SerializeField] private Transform stubInL;
    [SerializeField] private Transform stubInR;
    [SerializeField] private Transform stubOutL;
    [SerializeField] private Transform stubOutR;

    private Rh68Propulsion propulsion;
    private Rh68StealthSystems stealth;
    private float flankHoldUntil;
    private float bellyHoldUntil;
    private float vlsHoldUntil;
    private float gunHoldUntil;
    private float flankSelectUntil;
    private float bellySelectUntil;
    private float vlsSelectUntil;
    private float nextStoreResync;
    private float nextBlockSayTime;
    private int[] lastAmmo;
    private int lastTotalAmmo = -1;
    // A weapon never moves to another anchor, so each is classified once.
    private readonly Dictionary<Weapon, int> zoneByWeapon = new Dictionary<Weapon, int>();
    private static readonly List<Renderer> StoreRenderers = new List<Renderer>();
    private int activeStubStoreCount;
    private bool lastFlankVis = true;
    private bool lastBellyVis = true;
    private bool lastVlsVis = true;
    private int lastFlankChildren = -1;
    private int lastBellyChildren = -1;
    private int lastVlsChildren = -1;
    private bool visInitialized;

    internal bool AlphaStrikeHold { get; private set; }
    internal bool HatchRequested { get; private set; }
    internal int ActiveStubStoreCount => activeStubStoreCount;

    internal float FlankDoor01 => state.FlankDoor01;
    internal float FlankArm01 => state.FlankArm01;
    internal float BellyDoor01 => state.BellyDoor01;
    internal float BellyRack01 => state.BellyRack01;
    internal float NoseVlsDoor01 => state.NoseVlsDoor01;
    internal float ChinGun01 => state.ChinGun01;
    internal float Eoir01 => state.Eoir01;
    internal float CockpitHatch01 => state.CockpitHatch01;

    internal bool FlankOpen => state.FlankOpen;
    internal bool FlankReadyToFire => state.FlankReadyToFire;
    internal bool BellyOpen => state.BellyOpen;
    internal bool BellyReadyToFire => state.BellyReadyToFire;
    internal bool NoseVlsOpen => state.NoseVlsOpen;
    internal bool NoseVlsReadyToFire => state.NoseVlsReadyToFire;
    internal bool ChinGunOut => state.ChinGunOut;
    internal bool ChinGunReadyToFire => state.ChinGunReadyToFire;
    internal bool EoirDeployed => state.EoirDeployed;
    internal bool AnyBayOpen => state.AnyBayOpen;

    internal bool IsZoneReadyToFire(int zoneIndex) => state.IsZoneReadyToFire(zoneIndex);

    internal bool CanZoneOpenNow(int zoneIndex)
    {
        float speed = aircraft != null ? aircraft.speed : 0f;
        switch (zoneIndex)
        {
            case 0: return Rh68WeaponBaysState.CanDeployChinGun(speed, NoseIntact);
            case 1: return Rh68WeaponBaysState.CanOpenFlank(speed, HullIntact);
            case 2: return Rh68WeaponBaysState.CanOpenBelly(speed, HullIntact);
            case 3: return Rh68WeaponBaysState.CanOpenNoseVls(speed, NoseIntact);
            default: return true;
        }
    }

    internal int GetStationZone(WeaponStation ws)
    {
        if (ws == null) return -1;
        return ClassifyStationZone(ws, ws.Number);
    }

    internal int GetNextLaunchZone(WeaponStation ws)
    {
        if (ws == null) return -1;
        if (ws.Weapons != null && ws.Weapons.Count > 0)
        {
            int idx = ws.weaponIndex;
            if (idx >= 0 && idx < ws.Weapons.Count && ws.Weapons[idx] != null)
            {
                int z = ClassifyWeaponZone(ws.Weapons[idx]);
                if (z >= 0) return z;
            }
            for (int i = 0; i < ws.Weapons.Count; i++)
            {
                Weapon w = ws.Weapons[i];
                if (w != null && w.IsAttached() && w.ammo > 0)
                {
                    int z = ClassifyWeaponZone(w);
                    if (z >= 0) return z;
                }
            }
        }
        return ClassifyStationZone(ws, ws.Number);
    }

    internal int GetFireInternalZoneMask(WeaponStation ws)
    {
        if (ws == null) return 0;
        int mask = 0;
        if (ws.Weapons != null && ws.Weapons.Count > 0)
        {
            for (int i = 0; i < ws.Weapons.Count; i++)
            {
                Weapon w = ws.Weapons[i];
                if (w == null || !w.IsAttached() || w.ammo <= 0) continue;
                int z = ClassifyWeaponZone(w);
                if (z >= 1 && z <= 3) mask |= 1 << z;
            }
            return mask;
        }
        int fallback = ClassifyStationZone(ws, ws.Number);
        return fallback >= 1 && fallback <= 3 ? (1 << fallback) : 0;
    }

    internal void SetPreviewInstant(bool open)
    {
        if (aircraft != null && aircraft.networked) return;
        state.SetInstantPreview(open);
        visInitialized = false;
        SyncStoreConcealment(open);
    }

    internal void ReportFireBlocked(int zoneIndex)
    {
        if (Time.unscaledTime < nextBlockSayTime || !GameManager.IsLocalAircraft(aircraft)) return;
        nextBlockSayTime = Time.unscaledTime + 1.8f;
        if (!CanZoneOpenNow(zoneIndex))
        {
            string zoneLabel = zoneIndex == 1 ? "FLANK RAILS LOCKED (>220 KT)"
                : zoneIndex == 2 ? "VENTRAL BAY LOCKED (>240 KT)"
                : zoneIndex == 3 ? "NOSE VLS LOCKED (>200 KT)"
                : "CHIN TURRET LOCKED (>210 KT)";
            Rh68Control.Say(zoneLabel);
        }
        else if (zoneIndex == 1)
        {
            Rh68Control.Say("FLANK RAILS EXTENDING...");
        }
    }

    private bool HullIntact => centerPart == null || centerPart.hitPoints > 20f;
    private bool NoseIntact => nosePart == null || (!nosePart.IsDetached() && nosePart.hitPoints > 15f);

    internal void Configure(UnitPart center, UnitPart nose, Dictionary<string, Transform> nodes)
    {
        centerPart = center;
        nosePart = nose;
        if (nodes == null) return;
        nodes.TryGetValue("Hardpoint_Flank_L", out flankAnchorL);
        nodes.TryGetValue("Hardpoint_Flank_R", out flankAnchorR);
        nodes.TryGetValue("Hardpoint_Flank_Out_L", out flankOutAnchorL);
        nodes.TryGetValue("Hardpoint_Flank_Out_R", out flankOutAnchorR);
        nodes.TryGetValue("Hardpoint_Belly_L", out bellyAnchorL);
        nodes.TryGetValue("Hardpoint_Belly_R", out bellyAnchorR);
        nodes.TryGetValue("Hardpoint_NoseVLS", out vlsAnchor);
        nodes.TryGetValue("Hardpoint_StubIn_L", out stubInL);
        nodes.TryGetValue("Hardpoint_StubIn_R", out stubInR);
        nodes.TryGetValue("Hardpoint_StubOut_L", out stubOutL);
        nodes.TryGetValue("Hardpoint_StubOut_R", out stubOutR);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Rh68Propulsion>();
        stealth = GetComponent<Rh68StealthSystems>();
    }

    internal void SetAlphaStrikeHold(bool open, bool announce = true)
    {
        if (AlphaStrikeHold == open) return;
        AlphaStrikeHold = open;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(open ? "ALPHA-STRIKE BAYS: DEPLOYING ALL 4 ZONES" : "WEAPON BAYS: SEALING FLUSH STEALTH");
    }

    internal bool CanOpenHatch => Rh68WeaponBaysState.CanOpenCockpitHatch(propulsion != null && propulsion.OnGround,
        propulsion != null ? propulsion.RotorRpmRatio : 0f, aircraft != null ? aircraft.speed : 0f);

    internal void SetHatchRequested(bool open, bool announce = true)
    {
        if (open && !CanOpenHatch)
        {
            if (announce && GameManager.IsLocalAircraft(aircraft))
                Rh68Control.Say("XVS HATCH BLOCKED: GROUND & ROTORS STOPPED ONLY");
            return;
        }
        if (HatchRequested == open) return;
        HatchRequested = open;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(open ? "XVS-4K SEGMENTED CANOPY: UNLOCKING 6 PLATES" : "XVS-4K SEGMENTED CANOPY: SEALED FLUSH");
    }

    // The host's answer, past the hatch rule it has already applied.
    internal void ApplyRemoteHatch(bool open)
    {
        if (HatchRequested == open) return;
        HatchRequested = open;
        if (GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(open ? "XVS-4K SEGMENTED CANOPY: UNLOCKING 6 PLATES" : "XVS-4K SEGMENTED CANOPY: SEALED FLUSH");
    }

    internal void NotifyZoneFired(int zoneIndex, float holdSeconds = PostFireHoldSeconds)
    {
        float until = Time.time + Math.Max(PostFireHoldSeconds, holdSeconds);
        switch (zoneIndex)
        {
            case 0: gunHoldUntil = Math.Max(gunHoldUntil, until); break;
            case 1: flankHoldUntil = Math.Max(flankHoldUntil, until); break;
            case 2: bellyHoldUntil = Math.Max(bellyHoldUntil, until); break;
            case 3: vlsHoldUntil = Math.Max(vlsHoldUntil, until); break;
        }
    }

    private void Update()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;
        float now = Time.time;

        // Detect live weapon selection & firing on any station so the matching bay pre-deploys & holds smoothly
        DetectWeaponSelectionAndFire(now, out bool selGun, out bool selFlank, out bool selBelly, out bool selVls, out int totalAmmo);
        if (totalAmmo != lastTotalAmmo)
        {
            lastTotalAmmo = totalAmmo;
            visInitialized = false; // Immediately re-sync renderers on rearm / loadout change
            zoneByWeapon.Clear();
        }

        bool alive = !aircraft.disabled && aircraft.Ignition;
        bool onGround = propulsion != null && propulsion.OnGround;
        float rpm = propulsion != null ? propulsion.RotorRpmRatio : 0f;
        bool emconSilent = stealth != null && stealth.EmconMode == Rh68EmconMode.EmconSilent;
        bool hasTargets = HasSelectedTargets();

        // Reliable bay pre-deployment:
        // - Selecting Flank / Belly / Nose-VLS while airborne & not EMCON Silent immediately pre-deploys that zone
        //   (with a 1.25 s anti-flutter grace hold) so rockets, bombs, and missiles launch reliably without needing a lock.
        // - Station 0 (Chin Gun) is selected by default at spawn, so it pre-opens only with targets, trigger pull, or Alpha-Strike.
        // - Helipad, EMCON Silent, and >220 kt cruise dash stay 100% sealed flush (0.0055 RCS).
        bool airborneArmed = alive && !onGround && !emconSilent;
        if (airborneArmed && selFlank) flankSelectUntil = now + SelectReleaseGraceSeconds;
        if (airborneArmed && selBelly) bellySelectUntil = now + SelectReleaseGraceSeconds;
        if (airborneArmed && selVls) vlsSelectUntil = now + SelectReleaseGraceSeconds;

        bool wantFlank = alive && (AlphaStrikeHold || (airborneArmed && (selFlank || now < flankSelectUntil)) || now < flankHoldUntil);
        bool wantBelly = alive && (AlphaStrikeHold || (airborneArmed && (selBelly || now < bellySelectUntil)) || now < bellyHoldUntil);
        bool wantVls = alive && (AlphaStrikeHold || (airborneArmed && (selVls || now < vlsSelectUntil)) || now < vlsHoldUntil);
        bool wantGun = alive && (AlphaStrikeHold || (airborneArmed && hasTargets && selGun) || now < gunHoldUntil);

        // Hangar preview: let native OpenCanopies showcase all 4 internal weapon zones + clamshell hatch!
        bool preview = !aircraft.networked && aircraft.canopies != null && aircraft.canopies.Length > 0 && aircraft.canopies[0] != null;
        if (preview && aircraft.canopies[0].openAmount > 0.05f)
        {
            wantFlank = wantBelly = wantVls = wantGun = true;
        }

        bool wantEoir = alive && !emconSilent && (AlphaStrikeHold || hasTargets || (!onGround && propulsion != null && propulsion.TiltDeg > 45f));

        state.Step(
            dt,
            // The AI attacks at full throttle, past every door limit: with the limits applied it never fired.
            aircraft.Player == null ? 0f : aircraft.speed,
            HullIntact,
            NoseIntact,
            wantFlank,
            wantBelly,
            wantVls,
            wantGun,
            wantEoir,
            HatchRequested || (preview && aircraft.canopies[0].openAmount > 0.05f),
            onGround || preview,
            preview ? 0f : rpm);

        SyncStoreConcealment(preview);
    }

    private void DetectWeaponSelectionAndFire(float now, out bool selGun, out bool selFlank, out bool selBelly, out bool selVls, out int totalAmmo)
    {
        selGun = selFlank = selBelly = selVls = false;
        totalAmmo = 0;
        if (aircraft.weaponStations == null || aircraft.weaponStations.Count == 0) return;
        int count = aircraft.weaponStations.Count;
        if (lastAmmo == null || lastAmmo.Length != count)
        {
            lastAmmo = new int[count];
            for (int i = 0; i < count; i++)
                lastAmmo[i] = aircraft.weaponStations[i] != null ? aircraft.weaponStations[i].Ammo : 0;
        }

        WeaponStation active = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        int stubAnchorMask = 0;
        for (int i = 0; i < count; i++)
        {
            WeaponStation ws = aircraft.weaponStations[i];
            if (ws == null) continue;
            int ammo = ws.Ammo;
            totalAmmo += ammo;
            bool fired = ammo < lastAmmo[i];
            lastAmmo[i] = ammo;

            bool selected = ws == active && ammo > 0;
            List<Weapon> weapons = ws.Weapons;
            if (weapons != null && weapons.Count > 0)
            {
                bool sequentialMounts = weapons[0] is MountedMissile || weapons[0] is MountedUnit;
                int nextZone = -1;
                if (selected && sequentialMounts)
                    nextZone = GetNextLaunchZone(ws);

                int firedZoneMask = 0;
                if (fired)
                {
                    if (sequentialMounts && ws.weaponIndex > 0 && ws.weaponIndex - 1 < weapons.Count && weapons[ws.weaponIndex - 1] != null)
                    {
                        int zPrev = ClassifyWeaponZone(weapons[ws.weaponIndex - 1]);
                        if (zPrev >= 0 && zPrev <= 3) firedZoneMask |= 1 << zPrev;
                    }
                    else
                    {
                        for (int k = 0; k < weapons.Count; k++)
                        {
                            int zk = ClassifyWeaponZone(weapons[k]);
                            if (zk >= 0 && zk <= 3) firedZoneMask |= 1 << zk;
                        }
                    }
                }

                for (int k = 0; k < weapons.Count; k++)
                {
                    Weapon w = weapons[k];
                    if (w == null) continue;
                    int wz = ClassifyWeaponZone(w);
                    if (wz == 4 && w.ammo > 0)
                        stubAnchorMask |= GetStubAnchorBit(w.transform);
                    if (selected && !sequentialMounts && w.ammo > 0)
                    {
                        if (wz == 0) selGun = true;
                        else if (wz == 1) selFlank = true;
                        else if (wz == 2) selBelly = true;
                        else if (wz == 3) selVls = true;
                    }
                }

                if (selected && sequentialMounts)
                {
                    if (nextZone == 0) selGun = true;
                    else if (nextZone == 1) selFlank = true;
                    else if (nextZone == 2) selBelly = true;
                    else if (nextZone == 3) selVls = true;
                }

                if ((firedZoneMask & (1 << 0)) != 0) gunHoldUntil = Math.Max(gunHoldUntil, now + PostFireHoldSeconds);
                if ((firedZoneMask & (1 << 1)) != 0) flankHoldUntil = Math.Max(flankHoldUntil, now + PostFireHoldSeconds);
                if ((firedZoneMask & (1 << 2)) != 0) bellyHoldUntil = Math.Max(bellyHoldUntil, now + PostFireHoldSeconds);
                if ((firedZoneMask & (1 << 3)) != 0) vlsHoldUntil = Math.Max(vlsHoldUntil, now + PostFireHoldSeconds);
            }
            else
            {
                int zone = ClassifyStationZone(ws, i);
                if (zone == 0) { if (selected) selGun = true; if (fired) gunHoldUntil = Math.Max(gunHoldUntil, now + PostFireHoldSeconds); }
                else if (zone == 1) { if (selected) selFlank = true; if (fired) flankHoldUntil = Math.Max(flankHoldUntil, now + PostFireHoldSeconds); }
                else if (zone == 2) { if (selected) selBelly = true; if (fired) bellyHoldUntil = Math.Max(bellyHoldUntil, now + PostFireHoldSeconds); }
                else if (zone == 3) { if (selected) selVls = true; if (fired) vlsHoldUntil = Math.Max(vlsHoldUntil, now + PostFireHoldSeconds); }
            }
        }
        int stubLoaded = 0;
        for (int b = 0; b < 4; b++)
            if ((stubAnchorMask & (1 << b)) != 0) stubLoaded++;
        activeStubStoreCount = stubLoaded;
    }

    private int GetStubAnchorBit(Transform wt)
    {
        if (wt == null) return 0;
        if (stubInL != null && wt.IsChildOf(stubInL)) return 1 << 0;
        if (stubInR != null && wt.IsChildOf(stubInR)) return 1 << 1;
        if (stubOutL != null && wt.IsChildOf(stubOutL)) return 1 << 2;
        if (stubOutR != null && wt.IsChildOf(stubOutR)) return 1 << 3;
        return 0;
    }

    internal int ClassifyWeaponZone(Weapon w)
    {
        if (w == null) return -1;
        if (!zoneByWeapon.TryGetValue(w, out int zone)) zoneByWeapon[w] = zone = FindWeaponZone(w);
        return zone;
    }

    private int FindWeaponZone(Weapon w)
    {
        Transform wt = w.transform;
        if ((stubInL != null && wt.IsChildOf(stubInL)) ||
            (stubInR != null && wt.IsChildOf(stubInR)) ||
            (stubOutL != null && wt.IsChildOf(stubOutL)) ||
            (stubOutR != null && wt.IsChildOf(stubOutR)))
            return 4;
        if ((flankAnchorL != null && wt.IsChildOf(flankAnchorL)) ||
            (flankAnchorR != null && wt.IsChildOf(flankAnchorR)) ||
            (flankOutAnchorL != null && wt.IsChildOf(flankOutAnchorL)) ||
            (flankOutAnchorR != null && wt.IsChildOf(flankOutAnchorR)))
            return 1;
        if ((bellyAnchorL != null && wt.IsChildOf(bellyAnchorL)) || (bellyAnchorR != null && wt.IsChildOf(bellyAnchorR))) return 2;
        if (vlsAnchor != null && wt.IsChildOf(vlsAnchor)) return 3;
        if (w.GetComponentInParent<Turret>(true) != null) return 0;
        return -1;
    }

    private int ClassifyStationZone(WeaponStation ws, int index)
    {
        if (ws != null && ws.Weapons != null && ws.Weapons.Count > 0 && ws.Weapons[0] != null)
        {
            int z = ClassifyWeaponZone(ws.Weapons[0]);
            if (z >= 0) return z;
        }
        bool hasDualFlank = flankOutAnchorL != null && flankOutAnchorR != null;
        if (index == 0) return 0;
        if (hasDualFlank) return index <= 4 ? 1 : (index <= 6 ? 2 : (index == 7 ? 3 : 4));
        return index <= 2 ? 1 : (index <= 4 ? 2 : (index == 5 ? 3 : 4));
    }

    private bool HasSelectedTargets()
    {
        if (aircraft.weaponManager == null) return false;
        List<Unit> targets = aircraft.weaponManager.GetTargetList();
        return targets != null && targets.Count > 0;
    }

    private void SyncStoreConcealment(bool preview)
    {
        bool cockpitView = IsInCockpitView();
        // Keep internal stores concealed until bay doors clear ~42 deg (zero clipping through half-shut doors!).
        bool showFlank = preview || state.FlankDoor01 >= 0.48f || state.FlankArm01 > 0.02f;
        bool showBelly = preview || state.BellyDoor01 >= 0.42f || state.BellyRack01 > 0.02f;
        // Never let mounted dorsal-nose VLS missiles poke above the glare shield in 1st-person XVS cockpit view.
        bool showVls = !cockpitView && (preview || state.NoseVlsDoor01 >= 0.35f);
        int flankChildren = (flankAnchorL != null ? flankAnchorL.childCount : 0) +
                            (flankAnchorR != null ? flankAnchorR.childCount : 0) +
                            (flankOutAnchorL != null ? flankOutAnchorL.childCount : 0) +
                            (flankOutAnchorR != null ? flankOutAnchorR.childCount : 0);
        int bellyChildren = (bellyAnchorL != null ? bellyAnchorL.childCount : 0) + (bellyAnchorR != null ? bellyAnchorR.childCount : 0);
        int vlsChildren = vlsAnchor != null ? vlsAnchor.childCount : 0;

        bool periodicResync = Time.unscaledTime >= nextStoreResync;
        if (periodicResync) nextStoreResync = Time.unscaledTime + StoreSyncIntervalSeconds;

        if (!visInitialized || periodicResync || showFlank != lastFlankVis || flankChildren != lastFlankChildren)
        {
            lastFlankVis = showFlank;
            lastFlankChildren = flankChildren;
            SetAnchorChildrenVisible(flankAnchorL, showFlank);
            SetAnchorChildrenVisible(flankAnchorR, showFlank);
            SetAnchorChildrenVisible(flankOutAnchorL, showFlank);
            SetAnchorChildrenVisible(flankOutAnchorR, showFlank);
        }
        if (!visInitialized || periodicResync || showBelly != lastBellyVis || bellyChildren != lastBellyChildren)
        {
            lastBellyVis = showBelly;
            lastBellyChildren = bellyChildren;
            SetAnchorChildrenVisible(bellyAnchorL, showBelly);
            SetAnchorChildrenVisible(bellyAnchorR, showBelly);
        }
        if (!visInitialized || periodicResync || showVls != lastVlsVis || vlsChildren != lastVlsChildren)
        {
            lastVlsVis = showVls;
            lastVlsChildren = vlsChildren;
            SetAnchorChildrenVisible(vlsAnchor, showVls);
        }
        visInitialized = true;
    }

    private bool IsInCockpitView()
    {
        Renderer[] cr = aircraft != null ? aircraft.cockpitRenderers : null;
        if (cr == null) return false;
        for (int i = 0; i < cr.Length; i++)
            if (cr[i] != null) return cr[i].enabled;
        return false;
    }

    private static void SetAnchorChildrenVisible(Transform anchor, bool visible)
    {
        if (anchor == null) return;
        for (int c = 0; c < anchor.childCount; c++)
        {
            Transform child = anchor.GetChild(c);
            if (child == null) continue;
            child.GetComponentsInChildren(true, StoreRenderers);
            foreach (Renderer r in StoreRenderers)
                if (r != null) r.forceRenderingOff = !visible;
        }
    }
}
