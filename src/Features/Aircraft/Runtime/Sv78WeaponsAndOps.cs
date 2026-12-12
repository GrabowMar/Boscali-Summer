using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Unarmed covert special-operations cabin payload manager for SV-78 «Shearwater»:
///  - Zero external weapons, guns, or pylons (nothing hangs outside the stealth hull!)
///  - Internal cabin station carrying 8 SOF operators (fast-rope / rappel / exfil), 8 HALO paratroopers
///    (`AB_Paratroopers_x8`), or 1,000 kg internal supply cargo, plus clean Ferry preset.
/// </summary>
internal static class Sv78TransportStores
{
    internal const string Halo8Key = "AB_Paratroopers_x8";
    private const string Halo16Key = "AB_Paratroopers_x16";

    private static WeaponMount halo8Mount;
    private static WeaponMount fastRope8Mount;

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Transform holder)
    {
        if (encyclopedia == null || encyclopedia.weaponMounts == null) return;
        if (halo8Mount == null)
        {
            WeaponMount donorHalo = FindMount(encyclopedia.weaponMounts, Halo16Key);
            if (donorHalo != null)
                halo8Mount = CloneTroopMount(donorHalo, Halo8Key, "SOF HALO Team (x8)", 8, 960f, holder);
        }
        if (fastRope8Mount == null)
        {
            // Find vanilla 8-trooper MountedTroops bench (Ibis) if present
            for (int i = 0; i < encyclopedia.weaponMounts.Count; i++)
            {
                WeaponMount m = encyclopedia.weaponMounts[i];
                if (m == null || !m.Troops || m.jsonKey == Halo16Key || m.jsonKey == Halo8Key) continue;
                fastRope8Mount = m;
                break;
            }
        }
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || halo8Mount == null) return;
        if (!encyclopedia.weaponMounts.Contains(halo8Mount))
            encyclopedia.weaponMounts.Add(halo8Mount);
        if (!encyclopedia.IndexLookup.Contains(halo8Mount))
        {
            ((INetworkDefinition)halo8Mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(halo8Mount);
        }
        Encyclopedia.WeaponLookup[Halo8Key] = halo8Mount;
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.weaponMounts.RemoveAll(m => m != null && m.jsonKey == Halo8Key);
    }

    internal static void Reset()
    {
        if (halo8Mount != null)
        {
            Encyclopedia.WeaponLookup.Remove(Halo8Key);
            Object.Destroy(halo8Mount);
            halo8Mount = null;
        }
        fastRope8Mount = null;
    }

    internal static void Refit(
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        List<WeaponMount> mounts)
    {
        // Unarmed transport: disable every donor gun/missile weapon completely!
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

        if (!nodes.TryGetValue("Hardpoint_Cabin", out Transform cabinAnchor) || cabinAnchor == null)
        {
            aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();
            return;
        }
        cabinAnchor.rotation = aircraft.transform.rotation;

        var options = new List<WeaponMount> { null };
        if (fastRope8Mount != null) options.Add(fastRope8Mount);
        if (halo8Mount != null) options.Add(halo8Mount);
        // Add compact internal stealth supply cargo mount (<= 1,400 kg) for the dedicated CARGO preset!
        WeaponMount primaryCargo = null;
        for (int i = 0; i < mounts.Count; i++)
        {
            WeaponMount m = mounts[i];
            if (m == null || m.Troops || m.jsonKey == Halo8Key || m.jsonKey == Halo16Key) continue;
            if (m.Cargo && m.emptyMass <= 1400f && options.Count < 6)
            {
                if (primaryCargo == null) primaryCargo = m;
                options.Add(m);
            }
        }

        var hp = new Hardpoint
        {
            transform = cabinAnchor,
            part = cabinAnchor.GetComponentInParent<UnitPart>(true),
            bayDoors = Array.Empty<BayDoor>(),
            doorOpenDuration = 10f,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };

        aircraft.weaponManager.hardpointSets = new[]
        {
            new HardpointSet
            {
                name = "Pressurised Cabin (8 Ops / Cargo)",
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = false,
                SymmetryName = "Cabin",
                hardpoints = new List<Hardpoint> { hp },
                weaponOptions = options,
            }
        };

        var loadouts = new List<Loadout>(5);
        var standards = new List<StandardLoadout>(5);
        void AddPreset(string name, float fuel, WeaponMount mount)
        {
            var lo = new Loadout { weapons = new List<WeaponMount> { mount } };
            loadouts.Add(lo);
            standards.Add(new StandardLoadout { Name = name, loadout = lo, FuelRatio = fuel });
        }

        AddPreset("TEAM (8 OPS FAST-ROPE)", 1.00f, fastRope8Mount != null ? fastRope8Mount : halo8Mount);
        AddPreset("HALO (8 PARATROOPERS)", 1.00f, halo8Mount != null ? halo8Mount : fastRope8Mount);
        if (primaryCargo != null)
            AddPreset("CARGO (1000 KG SUPPLY)", 1.00f, primaryCargo);
        AddPreset("EXFIL (30% FUEL)", 0.30f, fastRope8Mount);
        AddPreset("FERRY / CLEAN", 1.00f, null);

        parameters.loadouts = loadouts;
        parameters.StandardLoadouts = standards.ToArray();
    }

    private static WeaponMount FindMount(List<WeaponMount> mounts, string key)
    {
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && (mounts[i].jsonKey == key || mounts[i].name == key))
                return mounts[i];
        return null;
    }

    private static WeaponMount CloneTroopMount(WeaponMount donor, string key, string displayName, int count, float massKg, Transform holder)
    {
        WeaponMount clone = Object.Instantiate(donor);
        clone.name = key;
        clone.jsonKey = key;
        clone.mountName = displayName;
        clone.ammo = count;
        clone.emptyMass = massKg * 0.1f;
        clone.Troops = true;
        if (donor.prefab != null && holder != null)
        {
            GameObject prefabCopy = Object.Instantiate(donor.prefab, holder, false);
            prefabCopy.name = key + "_Prefab";
            foreach (MountedTroops mt in prefabCopy.GetComponentsInChildren<MountedTroops>(true))
            {
                if (mt == null) continue;
                mt.ammo = count;
                mt.mass = massKg;
            }
            clone.prefab = prefabCopy;
        }
        return clone;
    }
}

/// <summary>
/// Controls both sliding plug doors (port & starboard, 1.40 m aft slide, 120 kt interlock)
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
    internal float HoistCableLength => HoistAmount * MaxHoistCableM;

    internal string DoorsBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            bool centerIntact = centerPart == null || !centerPart.IsDetached();
            if (!centerIntact) return "CABIN DAMAGED";
            return Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, true) ? null : "OVERSPEED (> 120 KT)";
        }
    }

    internal string HoistBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            bool centerIntact = centerPart == null || !centerPart.IsDetached();
            if (!centerIntact) return "CABIN DAMAGED";
            return Sv78OpsSafety.CanDeployHoist(aircraft.speed, true) ? null : "OVERSPEED (> 87 KT)";
        }
    }

    internal void Configure(UnitPart center) => centerPart = center;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null && centerPart == null)
        {
            foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
                if (part != null && part.name == "fuselage_R") { centerPart = part; break; }
        }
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
        bool centerIntact = centerPart == null || !centerPart.IsDetached();
        if (open && (aircraft.disabled || !Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, centerIntact)))
            return;
        if (DoorsRequested == open) return;
        DoorsRequested = open;
        if (!open) HoistRequested = false;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(open ? "DEPRESSURIZING: PLUG DOORS SLIDING OPEN" : "PLUG DOORS SEALED & PRESSURIZED");
    }

    internal void SetHoistRequested(bool deploy)
    {
        bool centerIntact = centerPart == null || !centerPart.IsDetached();
        if (deploy && (aircraft.disabled || !Sv78OpsSafety.CanDeployHoist(aircraft.speed, centerIntact)))
            return;
        if (HoistRequested == deploy) return;
        HoistRequested = deploy;
        if (deploy) DoorsRequested = true;
        if (GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(deploy ? "DUAL HOIST & FAST-ROPE BARS DEPLOYING" : "RESCUE HOISTS STOWING");
    }

    internal void ApplyRemoteDoors(bool open) => DoorsRequested = open;
    internal void ApplyRemoteHoist(bool deploy) => HoistRequested = deploy;

    internal void EnsureDoorsOpenForInsertion()
    {
        if (DoorsRequested) return;
        bool centerIntact = centerPart == null || !centerPart.IsDetached();
        if (aircraft != null && !aircraft.disabled && Sv78OpsSafety.CanOpenSideDoors(aircraft.speed, centerIntact))
            SetDoorsRequested(true);
    }

    private void Update()
    {
        if (aircraft == null) return;
        bool centerIntact = centerPart == null || !centerPart.IsDetached();

        if (GameAccess.IsServer())
        {
            if (HoistRequested && (aircraft.disabled || Sv78OpsSafety.ShouldAutoStowHoist(aircraft.speed, centerIntact)))
            {
                HoistRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) Sv78Control.Say("HOISTS AUTO-STOWED: SPEED LIMIT");
                Sv78Net.Broadcast(aircraft);
            }
            if (DoorsRequested && (aircraft.disabled || Sv78OpsSafety.ShouldAutoCloseSideDoors(aircraft.speed, centerIntact)))
            {
                DoorsRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) Sv78Control.Say("PLUG DOORS AUTO-SEALED: > 128 KT");
                Sv78Net.Broadcast(aircraft);
            }
        }

        float dt = Time.deltaTime;
        DoorAmount = Mathf.MoveTowards(DoorAmount, DoorsRequested ? 1f : 0f, dt / DoorCycleSeconds);
        float hoistGoal = HoistRequested && DoorAmount > 0.35f ? 1f : 0f;
        HoistAmount = Mathf.MoveTowards(HoistAmount, hoistGoal, dt / HoistCycleSeconds);
    }
}
