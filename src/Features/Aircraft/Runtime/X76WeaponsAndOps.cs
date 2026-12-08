using System;
using System.Collections.Generic;
using UnityEngine;
using NuclearOption.SavedMission;
using BoscaliSummer.Features.Airframes.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class X76Weapons
{
    private static readonly string[] Anchors =
    {
        "Hardpoint_Bay_L", "Hardpoint_Bay_R",
        "Hardpoint_In_L", "Hardpoint_In_R",
        "Hardpoint_Out_L", "Hardpoint_Out_R"
    };

    private static readonly string[] Names =
    {
        "Port ventral bay", "Starboard ventral bay",
        "Left inboard pylon", "Right inboard pylon",
        "Left outboard pylon", "Right outboard pylon"
    };

    private static readonly string[] Groups =
    {
        "Ventral bay", "Ventral bay",
        "Inboard pylons", "Inboard pylons",
        "Outboard pylons", "Outboard pylons"
    };

    private static readonly string[] BayOptions =
    {
        "AGM1_double", "bomb_125_double", "bomb_250_glide_single",
        "AAM2_single", "AAM3_single", "ARM1_single", "ECMPod1"
    };

    private static readonly string[] InboardOptions =
    {
        "AGM1_single", "AGM1_double", "AGM1_triple", "AGM_heavy_single",
        "RocketPod1_triple", "Rocket2_4Pod", "bomb_125_double", "bomb_250_glide_single",
        "ARM1_single", "gunpod_20mm", "AAM2_single", "AAM3_single", "ECMPod1"
    };

    private static readonly string[] OutboardOptions =
    {
        "AAM1_single", "AAM1_double", "IRMS1_single", "IRMS1_double",
        "AAM2_single", "ECMPod1", "JammingPod1"
    };

    private static readonly string[][] Options =
    {
        BayOptions, BayOptions,
        InboardOptions, InboardOptions,
        OutboardOptions, OutboardOptions
    };

    private static readonly (string Name, float Fuel, string[] Stores)[] Loadouts =
    {
        ("SOF STRIKE", 0.80f, new[] { "bomb_250_glide_single", "bomb_250_glide_single", "AGM1_double", "AGM1_double", "AAM1_single", "AAM1_single" }),
        ("AIR ASSAULT", 0.85f, new[] { "AGM1_double", "AGM1_double", "RocketPod1_triple", "RocketPod1_triple", "AAM1_single", "AAM1_single" }),
        ("SEAD / RECON", 0.90f, new[] { "ARM1_single", "ARM1_single", "ECMPod1", "AGM1_double", "AAM2_single", "AAM2_single" }),
        ("INTERCEPT", 0.90f, new[] { "AAM3_single", "AAM3_single", "AAM2_single", "AAM2_single", "AAM1_double", "AAM1_double" }),
        ("RESCUE / UTILITY", 1.00f, new[] { null, null, null, null, "AAM1_single", "AAM1_single" }),
    };

    internal static void Refit(
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        List<WeaponMount> mounts)
    {
        WeaponMount Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < mounts.Count; i++)
            {
                WeaponMount m = mounts[i];
                if (m != null && (m.jsonKey == key || m.name == key)) return m;
            }
            return null;
        }

        // Disable donor built-in weapons before installing X-76 stations.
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

        var presentList = new List<int>(Anchors.Length);
        for (int i = 0; i < Anchors.Length; i++)
            if (nodes.ContainsKey(Anchors[i])) presentList.Add(i);

        BayDoor[] bayDoors = BuildBayDoors(aircraft, nodes);
        var sets = new HardpointSet[presentList.Count];
        for (int n = 0; n < sets.Length; n++)
        {
            int i = presentList[n];
            Transform anchor = nodes[Anchors[i]];
            anchor.rotation = aircraft.transform.rotation;

            BayDoor[] doors = Array.Empty<BayDoor>();
            if (i < 2 && i < bayDoors.Length && bayDoors[i] != null)
                doors = new[] { bayDoors[i] };

            var hp = new Hardpoint
            {
                transform = anchor,
                part = anchor.GetComponentInParent<UnitPart>(true),
                bayDoors = doors,
                doorOpenDuration = 1.6f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };

            if (i >= 2 && i <= 5)
            {
                string pylonKey = i switch
                {
                    2 => "BS_X76_Pylon_In_L",
                    3 => "BS_X76_Pylon_In_R",
                    4 => "BS_X76_Pylon_Out_L",
                    _ => "BS_X76_Pylon_Out_R",
                };
                if (nodes.TryGetValue(pylonKey, out Transform pylonNode) && pylonNode != null)
                    hp.Pylon = pylonNode.GetComponent<Renderer>();
            }

            var options = new List<WeaponMount> { null };
            string[] keys = Options[i];
            for (int k = 0; k < keys.Length; k++)
            {
                WeaponMount found = Find(keys[k]);
                if (found != null) options.Add(found);
            }

            sets[n] = new HardpointSet
            {
                name = Names[i],
                precludingHardpointSets = new List<byte>(),
                SymmetryWithPrev = i == 1 || i == 3 || i == 5,
                SymmetryName = Groups[i],
                hardpoints = new List<Hardpoint> { hp },
                weaponOptions = options,
            };
        }

        aircraft.weaponManager.hardpointSets = sets;

        var loadouts = new List<Loadout>(Loadouts.Length);
        var standardLoadouts = new StandardLoadout[Loadouts.Length];
        for (int k = 0; k < Loadouts.Length; k++)
        {
            var spec = Loadouts[k];
            var weapons = new List<WeaponMount>(presentList.Count);
            for (int n = 0; n < presentList.Count; n++)
            {
                int i = presentList[n];
                weapons.Add(Find(spec.Stores[i]));
            }
            var loadout = new Loadout { weapons = weapons };
            loadouts.Add(loadout);
            standardLoadouts[k] = new StandardLoadout
            {
                Name = spec.Name,
                loadout = loadout,
                FuelRatio = spec.Fuel,
            };
        }
        parameters.loadouts = loadouts;
        parameters.StandardLoadouts = standardLoadouts;
    }

    private static BayDoor[] BuildBayDoors(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var result = new BayDoor[2];
        string[] names = { "BS_X76_BayDoor_Ventral_L", "BS_X76_BayDoor_Ventral_R" };
        for (int i = 0; i < 2; i++)
        {
            if (!nodes.TryGetValue(names[i], out Transform door) || door == null) continue;
            // Ensure localEulerAngles starts at zero so BayDoor.Update's z-rotation opens outward symmetrically.
            Transform hinge = door;
            if (door.localRotation != Quaternion.identity)
            {
                var pivot = new GameObject(names[i] + "_Hinge");
                pivot.layer = door.gameObject.layer;
                pivot.transform.SetParent(door.parent, false);
                pivot.transform.SetPositionAndRotation(door.position, aircraft.transform.rotation);
                door.SetParent(pivot.transform, true);
                hinge = pivot.transform;
            }
            BayDoor bay = hinge.gameObject.AddComponent<BayDoor>();
            bay.hingeAngle = i == 0 ? 85f : -85f;
            bay.openSpeed = 2.6f;
            bay.closeSpeed = 2.0f;
            result[i] = bay;
        }
        return result;
    }
}

internal sealed class X76RescueAndRampOps : MonoBehaviour
{
    private const float HoistCycleSeconds = 1.8f;
    private const float RampCycleSeconds = 2.2f;
    internal const float MaxHoistCableM = 12f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart centerPart;
    [SerializeField] private UnitPart tailPart;

    internal bool HoistRequested { get; private set; }
    internal bool RampRequested { get; private set; }
    internal bool HoistDeployed => HoistAmount > 0.05f;
    internal bool RampOpen => RampAmount > 0.05f;

    internal float HoistAmount { get; private set; }
    internal float HoistCableLength => HoistAmount * MaxHoistCableM;
    internal float RampAmount { get; private set; }
    internal float RampAngleDeg => RampAmount * X76LinkageMath.MaxRampAngleDeg;

    internal string HoistBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            bool centerIntact = centerPart == null || !centerPart.IsDetached();
            if (!centerIntact) return "FUSELAGE DAMAGED";
            return X76OpsSafety.CanDeployHoist(aircraft.speed, true) ? null : "OVERSPEED (> 87 KT)";
        }
    }

    internal string RampBlockedReason
    {
        get
        {
            if (aircraft == null) return "UNAVAILABLE";
            bool tailIntact = tailPart == null || !tailPart.IsDetached();
            if (!tailIntact) return "TAIL DAMAGED";
            return X76OpsSafety.CanOpenCargoRamp(aircraft.speed, true) ? null : "OVERSPEED (> 185 KT)";
        }
    }

    internal void Configure(UnitPart center, UnitPart tail)
    {
        centerPart = center;
        tailPart = tail;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null && (centerPart == null || tailPart == null))
        {
            foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
            {
                if (part == null) continue;
                if (centerPart == null && part.name == "fuselage_R") centerPart = part;
                else if (tailPart == null && part.name == "nozzle_main") tailPart = part;
            }
        }
    }

    internal void RequestToggleHoist()
    {
        if (aircraft == null) return;
        if (!HoistRequested && HoistBlockedReason != null)
        {
            if (GameManager.IsLocalAircraft(aircraft))
                X76Control.Say("RESCUE HOIST BLOCKED: " + HoistBlockedReason);
            return;
        }
        X76Net.Request(aircraft, X76Net.HoistAction, (byte)(HoistRequested ? 0 : 1));
    }

    internal void RequestToggleRamp()
    {
        if (aircraft == null) return;
        if (!RampRequested && RampBlockedReason != null)
        {
            if (GameManager.IsLocalAircraft(aircraft))
                X76Control.Say("CARGO RAMP BLOCKED: " + RampBlockedReason);
            return;
        }
        X76Net.Request(aircraft, X76Net.RampAction, (byte)(RampRequested ? 0 : 1));
    }

    internal void SetHoistRequested(bool deploy)
    {
        bool centerIntact = centerPart == null || !centerPart.IsDetached();
        if (deploy && (aircraft.disabled || !X76OpsSafety.CanDeployHoist(aircraft.speed, centerIntact)))
            return;
        if (HoistRequested == deploy) return;
        HoistRequested = deploy;
        if (GameManager.IsLocalAircraft(aircraft))
            X76Control.Say(deploy ? "RESCUE DOOR & HOIST DEPLOYING" : "RESCUE HOIST STOWING");
    }

    internal void SetRampRequested(bool open)
    {
        bool tailIntact = tailPart == null || !tailPart.IsDetached();
        if (open && (aircraft.disabled || !X76OpsSafety.CanOpenCargoRamp(aircraft.speed, tailIntact)))
            return;
        if (RampRequested == open) return;
        RampRequested = open;
        if (GameManager.IsLocalAircraft(aircraft))
            X76Control.Say(open ? "CARGO RAMP OPENING" : "CARGO RAMP CLOSING");
    }

    internal void ApplyRemoteHoist(bool deploy) => HoistRequested = deploy;
    internal void ApplyRemoteRamp(bool open) => RampRequested = open;

    internal void EnsureRampOpenForCargo()
    {
        if (RampRequested) return;
        bool tailIntact = tailPart == null || !tailPart.IsDetached();
        if (aircraft != null && !aircraft.disabled && X76OpsSafety.CanOpenCargoRamp(aircraft.speed, tailIntact))
            SetRampRequested(true);
    }

    private void Update()
    {
        if (aircraft == null) return;

        bool centerIntact = centerPart == null || !centerPart.IsDetached();
        bool tailIntact = tailPart == null || !tailPart.IsDetached();

        if (GameAccess.IsServer())
        {
            if (HoistRequested && (aircraft.disabled || X76OpsSafety.ShouldAutoStowHoist(aircraft.speed, centerIntact)))
            {
                HoistRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) X76Control.Say("HOIST AUTO-STOWED: SPEED LIMIT");
                X76Net.Broadcast(aircraft);
            }
            if (RampRequested && (aircraft.disabled || X76OpsSafety.ShouldAutoCloseCargoRamp(aircraft.speed, tailIntact)))
            {
                RampRequested = false;
                if (GameManager.IsLocalAircraft(aircraft)) X76Control.Say("CARGO RAMP AUTO-CLOSED: SPEED LIMIT");
                X76Net.Broadcast(aircraft);
            }
        }

        float dt = Time.deltaTime;
        HoistAmount = Mathf.MoveTowards(HoistAmount, HoistRequested ? 1f : 0f, dt / HoistCycleSeconds);
        RampAmount = Mathf.MoveTowards(RampAmount, RampRequested ? 1f : 0f, dt / RampCycleSeconds);
    }
}
