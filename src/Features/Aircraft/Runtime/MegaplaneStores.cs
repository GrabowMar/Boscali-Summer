using BoscaliSummer.Core.Math;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Defines the Groza's loadout screen: hardpoint rows, which stores each accepts, preset and AI loadouts, and the upgrade
/// of older saved loadouts to the current rows.
/// </summary>
internal static class MegaplaneStores
{
    internal const string HaloMount = "AB_Paratroopers_x16", TenderMount = "VG_Skywell_Kit";
    internal const string GrozaTenderMount = "VG_Skywell_Groza", WingRemoraMount = "VG_Remora_GrozaWingBay";
    // The game's one cargo mount (a UnitCargo hold) and the hardpoint Build adds for it.
    private const string CargoMount = "UnitCargo", CargoHardpoint = "Hardpoint_Hold_Cargo";
    private const string Remora = "VG_Remora_ARM1_single", Manta = "VG_Manta_Wing", Scythe = "AAM2_double", GunPod = "gunpod_20mm", Jammer = "JammingPod1",
        AntiShipRack = "AShM1_internalx6", CruiseRack = "CruiseMissile1_internalx4";
    internal const string BigRadar = "Radar_CJ1";
    // Rows 0-5 keep their old meaning (saved loadouts and mission files list mounts by row); 6+ were appended.
    internal const int Inboard = 0, Outboard = 1, CargoSlot = 2, TenderSlot = 3, TroopSlot = 4, DroneBaySlot = 5,
        BaySlot = 6, InboardAft = 7, OutboardAft = 8, VlsForwardSlot = 9, VlsAftSlot = 10, RadarSlot = 11, SlotCount = 12;
    internal static string Summary { get; private set; } = "not built";
    internal const float DoorSeconds = 8f;
    // The level deck between the slope down to the ramp hinge and the reactor's shield wall, and where its middle lies along the hull.
    private static readonly Vector3 HoldSize = new Vector3(13f, 6f, 32f);
    private const float HoldMiddle = -33.1f, HoldLimit = 400000f;
    private const float LaserCost = 40f, LaserMass = 60000f;
    private const float DoorHold = 25f;
    private static WeaponMount grozaTender, wingRemora;
    private static readonly List<WeaponMount> outfits = new List<WeaponMount>();
    // Preset rows that asked for the Manta before Vanguard registered it (CompletePreset fills them in).
    private static readonly List<(Loadout Preset, int Set)> wantsManta = new List<(Loadout, int)>();

    private static readonly string[] StrikeMounts =
    {
        Remora, "VG_Hamilcar_AGM_heavy_single", "AGM_heavy_single", "AGM1_double", "ARM1_double", "ARM2_single",
        "bomb_250_glide_double", "bomb_500_glide_single", "bomb_penetrator1_mount", "AAM4_single",
        // No new laser-guided stores: the Groza carries no designator.
        "AGM_heavy_triple", "AGM2_6Pod", "bomb_cluster1_single", "bomb_500_double", "bomb_250_triple", GunPod,
        "AShM1_single", "AShM2_double", Jammer, "ECMPod1",
        // The mod's own: radar decoys, the blackout bomb, the gliding torpedo.
        "VG_MaldX_AGM_heavy_triple", "VG_Blackout_Single", "VG_Orca_AGM_heavy_triple",
    };
    private static readonly string[] EscortMounts =
    {
        Manta, Remora, Scythe, "AAM1_double", "AAM3_double", "AAM4_double",
        "RocketPod1_single", "AGM1_single", GunPod, "AAM2_triple", Jammer, "ECMPod1", "VG_Aegis_Pod", "VG_AleX_Pod",
    };
    // Wing cells drop single rounds on a rail (MegaplaneWingBay.SetDropRails), so only MountedMissile stores fit:
    // no rocket pods or launchers, which would fire inside the closed cell.
    private static readonly string[] WingBayMounts =
    {
        WingRemoraMount, "AGM_heavy_single", "ARM1_single", "bomb_500_single", "bomb_250_glide_double",
        "bomb_cluster1_single", "bomb_penetrator1_mount",
        // The bombers' own racks: measured, each fits a cell of 8.8 x 5.7 x 3.6 m.
        "AGM_heavy_internalx8", AntiShipRack, CruiseRack, "BallisticMissile1_internalx2",
        "AAM4x8", "ARM1_internalx4", "bomb_500_glide_internalx6", "bomb_penetrator1_internalx4",
        "VG_Blackout_Single", "VG_HawcX_BallisticMissile1_internalx2",
    };

    internal static WeaponMount Mount(Encyclopedia e, string key)
    {
        if (key == null) return null;
        List<WeaponMount> mounts = e.weaponMounts;
        for (int i = 0; i < mounts.Count; i++)
        {
            WeaponMount m = mounts[i];
            if (m != null && (m.jsonKey == key || m.name == key)) return m;
        }
        return null;
    }

    internal static bool IsSpecialMount(WeaponMount mount) => mount != null && (mount.jsonKey is GrozaTenderMount or WingRemoraMount || MegaplaneOutfits.IsOutfit(mount));

    internal static void RegisterSpecialMounts(Encyclopedia encyclopedia)
    {
        RegisterMount(encyclopedia, grozaTender);
        RegisterMount(encyclopedia, wingRemora);
        for (int i = 0; i < outfits.Count; i++) RegisterMount(encyclopedia, outfits[i]);
    }

    private static void RegisterMount(Encyclopedia encyclopedia, WeaponMount mount)
    {
        if (mount == null || Encyclopedia.WeaponLookup.ContainsKey(mount.jsonKey)) return;
        if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
        if (!encyclopedia.IndexLookup.Contains(mount))
        {
            ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(mount);
        }
        Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
    }

    internal static void Build(Encyclopedia e, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        WeaponManager manager = aircraft.GetComponentInChildren<WeaponManager>(true);
        if (manager == null || !nodes.TryGetValue("HoldExit", out Transform value)) { Summary = "no weapon manager or no hold art"; return; }
        if (grozaTender == null) grozaTender = CopyMount(Mount(e, TenderMount), GrozaTenderMount, aircraft.transform.parent);
        if (wingRemora == null) wingRemora = CopyMount(Mount(e, Remora), WingRemoraMount, aircraft.transform.parent);
        if (grozaTender != null) FitSkywellAnchor(aircraft, nodes);
        string bayAnchor = Anchor(aircraft, nodes, "Hardpoint_Bay", "FighterSlot_F");
        if (outfits.Count == 0)
        {
            BuildOutfits(aircraft.transform.parent);
            if (nodes.TryGetValue(bayAnchor, out Transform anchor))
            {
                WeaponMount cruise = MegaplaneCruiseBank.Build(Mount(e, MegaplaneCruiseBank.Donor), aircraft.transform.parent, anchor, nodes);
                if (cruise != null) outfits.Add(cruise);
            }
        }
        MegaplaneWingBay.Install(aircraft, nodes);
        Transform exit = value;
        UnitPart holdPart = exit.GetComponentInParent<UnitPart>(true);
        // Game 0.35 cargo: one vanilla UnitCargo hold on the deck. The ramp stays free: shut, it slopes up under the tail.
        Transform root = aircraft.transform;
        var holdPoint = new GameObject(CargoHardpoint).transform;
        holdPoint.SetParent(holdPart.transform, false);
        holdPoint.SetPositionAndRotation(root.TransformPoint(new Vector3(0f, root.InverseTransformPoint(nodes["Hardpoint_Hold_C_1"].position).y, HoldMiddle)), root.rotation);
        nodes[CargoHardpoint] = holdPoint;
        // Where the game's cargo screen puts the camera: over the slope to the ramp, looking in.
        var holdView = new GameObject("HoldView").transform;
        holdView.SetParent(holdPoint, false);
        holdView.localPosition = new Vector3(6.4f, 7.6f, -21.5f);
        holdView.LookAt(holdPoint.TransformPoint(new Vector3(-1.2f, .8f, 0f)), root.up);
        var doorGo = new GameObject("BS_HoldDoor");
        doorGo.transform.SetParent(holdPart.transform, false);
        doorGo.transform.SetPositionAndRotation(exit.position, aircraft.transform.rotation);
        BayDoor door = doorGo.AddComponent<BayDoor>();
        door.openSpeed = 1f / DoorSeconds;
        door.closeSpeed = 1f / DoorSeconds;
        door.hingeAngle = 0f;
        RampMotor(e, door);

        List<WeaponMount> Options(params string[] keys)
        {
            var list = new List<WeaponMount>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                WeaponMount m = Mount(e, keys[i]);
                if (m != null && m.prefab != null) list.Add(m);
            }
            return list;
        }

        // Vehicles and boxes, or two more fighters on the stern air deck: both fill the same room.
        List<WeaponMount> holdOptions = Options(CargoMount);
        holdOptions.AddRange(Outfits(MegaplaneOutfit.Stern));
        manager.hardpointSets = new[]
        {
            Set(nodes, "INBOARD STRIKE FWD", "Hardpoint_I_", Options(StrikeMounts), null, "_0"),
            Set(nodes, "OUTBOARD ESCORT FWD", "Hardpoint_O_", Options(EscortMounts), null, "_0"),
            Set(nodes, "CARGO HOLD", CargoHardpoint, holdOptions, door),
            Set(nodes, "SKYWELL TENDER", "Hardpoint_Skywell", Mounted(grozaTender), null),
            Set(nodes, "PARATROOP STICK", "Hardpoint_Hold_C_1", Options(HaloMount), door),
            Set(nodes, "WING DRONE BAY", MegaplaneWingBay.HardpointPrefix, WingBay(e), null),
            Set(nodes, "BELLY BAY", bayAnchor, Outfits(MegaplaneOutfit.Bay), null),
            Set(nodes, "INBOARD STRIKE AFT", "Hardpoint_I_", Options(StrikeMounts), null, "_3"),
            Set(nodes, "OUTBOARD ESCORT AFT", "Hardpoint_O_", Options(EscortMounts), null, "_3"),
            Set(nodes, "VLS FORWARD", Anchor(aircraft, nodes, "Hardpoint_VLS_F", "SiloMount_0"), Outfits(MegaplaneOutfit.VlsForward), null),
            Set(nodes, "VLS AFT", Anchor(aircraft, nodes, "Hardpoint_VLS_A", "SiloMount_2"), Outfits(MegaplaneOutfit.VlsAft), null),
            Set(nodes, "CROWN RADAR", Anchor(aircraft, nodes, "Hardpoint_Radar", "Fuselage_Forward", new Vector3(0f, 11.2f, 58f)), Options(BigRadar, "Radome1"), null),
        };

        HardpointSet cargoRow = manager.hardpointSets[CargoSlot];
        cargoRow.dimensions = HoldSize;
        cargoRow.massLimit = HoldLimit;
        foreach (Hardpoint point in cargoRow.hardpoints) point.editorCameraPoint = holdView;

        string revoker = BayKey("Fighter1"), vortex = BayKey("SmallFighter1"), railgun = BayKey(MegaplaneOutfit.Railgun);
        // Each VLS row offers its own marker per missile type; a preset names both rows' keys and Find takes the one it has.
        string[] nl98 = Vls(0), r9 = Vls(1);
        string[] vlsForward = JoinArrays(nl98, r9), vlsAft = JoinArrays(r9, nl98);
        Loadout invasion = Fit(manager,
            (TroopSlot, new[] { HaloMount }), (TenderSlot, new[] { GrozaTenderMount }),
            (Inboard, new[] { "AGM1_double", "AGM_heavy_single" }), (Outboard, new[] { Scythe }),
            (DroneBaySlot, new[] { WingRemoraMount, "ARM1_single" }), (VlsForwardSlot, vlsForward));
        Loadout carrier = Fit(manager,
            (BaySlot, new[] { vortex, revoker }), (CargoSlot, new[] { SternKey("Fighter1"), SternKey("SmallFighter1") }), (DroneBaySlot, new[] { WingRemoraMount, "ARM1_single" }), (TenderSlot, new[] { GrozaTenderMount }),
            (Inboard, new[] { Remora, "ARM1_double" }), (InboardAft, new[] { Remora, "AAM4_single" }),
            (Outboard, new[] { Manta, Scythe }), (OutboardAft, new[] { Manta, "AAM3_double", Scythe }), (VlsAftSlot, vlsAft));
        Loadout destroyer = Fit(manager,
            (BaySlot, new[] { railgun }), (Inboard, new[] { "AGM_heavy_triple", "AGM_heavy_single" }),
            (InboardAft, new[] { "AGM_heavy_triple", "bomb_500_glide_single", "AGM_heavy_single" }), (Outboard, new[] { "AAM4_double", Scythe }),
            (OutboardAft, new[] { GunPod, "RocketPod1_single" }), (DroneBaySlot, new[] { AntiShipRack, "AGM_heavy_single" }),
            (VlsForwardSlot, vlsForward), (VlsAftSlot, vlsAft));
        Loadout shield = Fit(manager,
            (BaySlot, new[] { BayKey(MegaplaneOutfit.Laser) }), (Inboard, new[] { "AAM4_single" }), (InboardAft, new[] { "AAM4_single" }),
            (Outboard, new[] { "AAM4_double", Scythe }), (OutboardAft, new[] { "AAM3_double", Scythe }), (DroneBaySlot, new[] { "ARM1_single" }),
            (VlsForwardSlot, JoinArrays(r9, nl98)), (VlsAftSlot, vlsAft));
        Loadout arsenal = Fit(manager,
            (BaySlot, new[] { MegaplaneCruiseBank.Key }), (Inboard, new[] { "bomb_500_glide_single", "AGM_heavy_single" }),
            (InboardAft, new[] { "ARM1_double", "AGM_heavy_single" }), (Outboard, new[] { Scythe }), (OutboardAft, new[] { Scythe }),
            (DroneBaySlot, new[] { CruiseRack, "bomb_penetrator1_mount", "AGM_heavy_single" }), (VlsForwardSlot, vlsForward), (VlsAftSlot, JoinArrays(nl98, r9)));
        Loadout awacs = Fit(manager,
            (RadarSlot, new[] { BigRadar, "Radome1" }), (Inboard, new[] { Jammer }), (InboardAft, new[] { "ARM1_double" }), (Outboard, new[] { "AAM4_double", Scythe }),
            (OutboardAft, new[] { "AAM3_double", Scythe }), (DroneBaySlot, new[] { WingRemoraMount, "ARM1_single" }), (BaySlot, new[] { vortex, revoker }),
            (TenderSlot, new[] { GrozaTenderMount }), (VlsAftSlot, vlsAft));
        invasion.mounts[CargoSlot] = Cargo(manager, "6x6_1_APC", "6x6_1_AA");
        parameters.DefaultPlayerLoadout = invasion;
        parameters.StandardLoadouts = new[] // the first four are MegaplaneRole's, in its order
        {
            new StandardLoadout { Name = "CARGO GROZA", loadout = Copy(invasion), FuelRatio = 1f },
            new StandardLoadout { Name = "CARRIER GROZA", loadout = carrier, FuelRatio = 1f },
            new StandardLoadout { Name = "DESTROYER GROZA", loadout = destroyer, FuelRatio = 1f },
            new StandardLoadout { Name = "AWACS GROZA", loadout = awacs, FuelRatio = 1f },
            new StandardLoadout { Name = "SHIELD GROZA", loadout = shield, FuelRatio = 1f },
            new StandardLoadout { Name = "ARSENAL GROZA", loadout = arsenal, FuelRatio = 1f },
        };
        aircraft.gameObject.AddComponent<MegaplaneRamp>();
        if (nodes.TryGetValue("Hardpoint_Radar", out Transform crown)) aircraft.gameObject.AddComponent<MegaplaneSurfaceRadar>().Bind(crown, nodes["CrownArray"].gameObject);
        var sb = new StringBuilder();
        for (int i = 0; i < manager.hardpointSets.Length; i++)
        {
            HardpointSet s = manager.hardpointSets[i];
            if (i > 0) sb.Append(", ");
            int nonNull = 0;
            for (int j = 0; j < s.weaponOptions.Count; j++) if (s.weaponOptions[j] != null) nonNull++;
            sb.Append(s.name).Append(" x").Append(s.hardpoints.Count).Append(" (").Append(nonNull).Append(" options)");
        }
        Summary = sb.ToString();
        sb.Clear();
        for (int i = 0; i < invasion.mounts.Count; i++)
        {
            if (i > 0) sb.Append(" / ");
            WeaponMount fitted = invasion.mounts[i].WeaponMount;
            sb.Append(fitted != null ? fitted.jsonKey : "-");
        }
        Debug.Log("[Megaplane] stores: " + Summary + "; fit " + sb);
    }

    // The hold door sounds like the C-75's ramp.
    private static void RampMotor(Encyclopedia e, BayDoor door)
    {
        foreach (AircraftDefinition type in e.aircraft)
        {
            if (type == null || type.jsonKey != "CargoJet1" || type.unitPrefab == null) continue;
            CargoRamp ramp = type.unitPrefab.GetComponentInChildren<CargoRamp>(true);
            if (ramp == null || ramp.doorAudioSource == null) return;
            door.doorAudioSource = CopySound(ramp.doorAudioSource, door.gameObject, 2f);
            door.openStartSound = ramp.openStartSound;
            door.closeStartSound = ramp.closeStartSound;
            return;
        }
    }

    internal static AudioSource CopySound(AudioSource stock, GameObject on, float reach)
    {
        AudioSource sound = on.AddComponent<AudioSource>();
        sound.playOnAwake = false;
        sound.outputAudioMixerGroup = stock.outputAudioMixerGroup;
        sound.volume = stock.volume;
        sound.spatialBlend = stock.spatialBlend;
        sound.rolloffMode = stock.rolloffMode;
        sound.minDistance = reach * stock.minDistance;
        sound.maxDistance = reach * stock.maxDistance;
        return sound;
    }

    private static string[] JoinArrays(string[] first, string[] second)
    {
        var result = new string[first.Length + second.Length];
        Array.Copy(first, 0, result, 0, first.Length);
        Array.Copy(second, 0, result, first.Length, second.Length);
        return result;
    }

    private static List<WeaponMount> Mounted(WeaponMount mount) => mount != null ? new List<WeaponMount> { mount } : new List<WeaponMount>();

    internal static string BayKey(string kind) => MegaplaneOutfits.KeyPrefix + "Bay_" + kind;
    private static string SternKey(string kind) => MegaplaneOutfits.KeyPrefix + "Stern_" + kind;
    private static string VlsKey(string group, int kind) => kind < MegaplaneGuns.SiloKinds.Count
        ? MegaplaneOutfits.KeyPrefix + group + "_" + MegaplaneGuns.SiloKinds[kind].Kind : null;
    private static string[] Vls(int kind) => new[] { VlsKey(MegaplaneOutfit.VlsForward, kind), VlsKey(MegaplaneOutfit.VlsAft, kind) };

    internal static List<WeaponMount> Outfits(string group)
    {
        var list = new List<WeaponMount>();
        for (int i = 0; i < outfits.Count; i++)
            if (outfits[i].prefab.GetComponent<MegaplaneOutfitMount>().Group == group) list.Add(outfits[i]);
        return list;
    }

    // The marker mounts for the BELLY BAY and VLS rows. A fighter pair bills its two airframes, the railgun and the
    // silo loads their rounds; the batteries they switch on hold the real ammunition.
    private static void BuildOutfits(Transform holder)
    {
        foreach (AircraftDefinition fighter in MegaplaneBayTemplate.Fighters)
        {
            outfits.Add(MegaplaneOutfits.Marker(holder, BayKey(fighter.jsonKey), fighter.unitName + " x2 (parasite)", MegaplaneOutfit.Bay,
                fighter.jsonKey, cost: 2f * fighter.value, mass: 2f * fighter.mass));
            outfits.Add(MegaplaneOutfits.Marker(holder, SternKey(fighter.jsonKey), fighter.unitName + " x2 (stern air deck)", MegaplaneOutfit.Stern,
                fighter.jsonKey, cost: 2f * fighter.value, mass: 2f * fighter.mass));
        }
        if (MegaplaneGuns.Perun != null)
            outfits.Add(MegaplaneOutfits.Marker(holder, BayKey(MegaplaneOutfit.Railgun), MegaplaneGuns.Perun.weaponName + " railgun",
                MegaplaneOutfit.Bay, MegaplaneOutfit.Railgun, MegaplaneGuns.Perun, MegaplaneGuns.RailRounds));
        if (MegaplaneGuns.Zarnitsa != null)
            outfits.Add(MegaplaneOutfits.Marker(holder, BayKey(MegaplaneOutfit.Laser), MegaplaneGuns.Zarnitsa.weaponName + " laser",
                MegaplaneOutfit.Bay, MegaplaneOutfit.Laser, MegaplaneGuns.Zarnitsa, 1, LaserCost, LaserMass));
        foreach (string group in new[] { MegaplaneOutfit.VlsForward, MegaplaneOutfit.VlsAft })
            foreach ((string kind, WeaponInfo info, int rounds) in MegaplaneGuns.SiloKinds)
                outfits.Add(MegaplaneOutfits.Marker(holder, MegaplaneOutfits.KeyPrefix + group + "_" + kind,
                    info.weaponName + " VLS x" + 2 * rounds, group, kind, info, 2 * rounds));
    }

    // A one-off hardpoint for an outfit row, on the section that holds the equipment it switches, or at a point of the hull on it.
    private static string Anchor(Aircraft aircraft, Dictionary<string, Transform> nodes, string name, string near, Vector3? hull = null)
    {
        if (!nodes.TryGetValue(near, out Transform at)) return name;
        UnitPart part = at.GetComponentInParent<UnitPart>(true);
        var anchor = new GameObject(name).transform;
        anchor.SetParent(part != null ? part.transform : aircraft.transform, false);
        anchor.SetPositionAndRotation(hull.HasValue ? aircraft.transform.TransformPoint(hull.Value) : at.position, aircraft.transform.rotation);
        nodes[name] = anchor;
        return name;
    }

    // The Groza's own Remora copy first (saved fits and presets name it), then vanilla drop-rail stores.
    private static List<WeaponMount> WingBay(Encyclopedia e)
    {
        List<WeaponMount> options = Mounted(wingRemora);
        for (int i = 1; i < WingBayMounts.Length; i++)
        {
            WeaponMount m = Mount(e, WingBayMounts[i]);
            if (m != null && m.prefab != null && !options.Contains(m) &&
                m.prefab.GetComponentInChildren<MountedMissile>(true) != null &&
                m.prefab.GetComponentInChildren<MissileLauncher>(true) == null)
                options.Add(m);
        }
        return options;
    }

    private static bool IsTender(string key) => key is TenderMount or GrozaTenderMount;

    private static WeaponMount CopyMount(WeaponMount donor, string key, Transform holder)
    {
        if (donor == null || donor.prefab == null || donor.info == null) return null;
        WeaponMount mount = Object.Instantiate(donor);
        // The wing-bay Remora keeps the rack Remora's info, so both load into one weapon station (MegaplaneCargoStationPatch).
        WeaponInfo info = key == GrozaTenderMount ? Object.Instantiate(donor.info) : donor.info;
        mount.name = mount.jsonKey = key;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder);
        mount.prefab.name = key;
        foreach (Weapon weapon in mount.prefab.GetComponentsInChildren<Weapon>(true)) weapon.info = info;
        if (key == GrozaTenderMount)
        {
            info.name = "WI_VG_Skywell_Groza";
            info.cargo = false;
            info.useWeaponDoors = false;
            SkywellBoard.FitKitMount(mount);
        }
        else mount.mountName = "Remora (Wing Bay)";
        return mount;
    }

    private static void FitSkywellAnchor(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        // Under the tail cone, aft of the petal doors: the hold exit and the cargo ramp stay clear (Artwork/skywell_pod.py ANCHOR).
        if (!nodes.TryGetValue("Fuselage_TailCone", out Transform tail)) return;
        UnitPart part = tail.GetComponentInParent<UnitPart>(true);
        if (part == null) return;
        var anchor = new GameObject("Hardpoint_Skywell").transform;
        anchor.SetParent(part.transform, false);
        anchor.SetPositionAndRotation(aircraft.transform.TransformPoint(new Vector3(0f, 3.41f, -93.15f)), aircraft.transform.rotation);
        // The keel sits where the tail bumper was and takes its job.
        if (nodes.TryGetValue("TailBumper", out Transform bumper)) bumper.gameObject.SetActive(false);
        anchor.gameObject.AddComponent<SkywellDeckAnchor>();
        nodes[anchor.name] = anchor;
        MegaplaneSkywellPod.Build(anchor, part.gameObject.layer, aircraft.GetComponentsInChildren<MeshRenderer>(true));
    }

    private static HardpointSet Set(Dictionary<string, Transform> nodes, string name, string prefix, List<WeaponMount> options, BayDoor door, params string[] suffixes)
    {
        options.Insert(0, null);
        var set = new HardpointSet { name = name, weaponOptions = options, precludingHardpointSets = new List<byte>() };
        bool wingBay = prefix == MegaplaneWingBay.HardpointPrefix;
        var matched = new List<KeyValuePair<string, Transform>>();
        foreach (KeyValuePair<string, Transform> node in nodes)
        {
            if (!node.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (suffixes.Length > 0)
            {
                bool ends = false;
                for (int s = 0; s < suffixes.Length; s++)
                    if (node.Key.EndsWith(suffixes[s], StringComparison.Ordinal)) { ends = true; break; }
                if (!ends) continue;
            }
            matched.Add(node);
        }
        matched.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        for (int i = 0; i < matched.Count; i++)
        {
            Transform position = matched[i].Value;
            BayDoor doorForPosition = wingBay ? position.GetComponentInParent<BayDoor>(true) : door;
            var hardpoint = new Hardpoint
            {
                transform = position, part = position.GetComponentInParent<UnitPart>(true),
                bayDoors = doorForPosition == null ? Array.Empty<BayDoor>() : new[] { doorForPosition },
                doorOpenDuration = wingBay ? MegaplaneWingBay.DoorHold : DoorHold,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(), pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
            set.hardpoints.Add(hardpoint);
        }
        if (set.hardpoints.Count == 0) set.weaponOptions.Clear();
        return set;
    }

    private static WeaponMount Find(HardpointSet set, string[] keys)
    {
        for (int k = 0; k < keys.Length; k++)
        {
            string key = keys[k];
            if (key == null) continue;
            for (int i = 0; i < set.weaponOptions.Count; i++)
            {
                WeaponMount m = set.weaponOptions[i];
                if (m != null && m.jsonKey == key) return m;
            }
        }
        return null;
    }

    // A preset: per row, the first of its keys that row offers (rows not named stay empty).
    private static Loadout Fit(WeaponManager manager, params (int Set, string[] Keys)[] rows)
    {
        HardpointSet[] sets = manager.hardpointSets;
        var preset = new Loadout(new List<Loadout.Mount>(new Loadout.Mount[sets.Length]));
        foreach ((int set, string[] keys) in rows)
        {
            if (set >= sets.Length) continue;
            WeaponMount found = Find(sets[set], keys);
            preset.mounts[set] = Loadout.Mount.FromWeaponMountSafe(found);
            if (keys.Length > 0 && keys[0] == Manta && (found == null || found.jsonKey != Manta)) wantsManta.Add((preset, set));
        }
        return preset;
    }

    // The hold row loaded with these vehicles (unit keys); the hold drops what it can't fit when it spawns.
    private static Loadout.Mount Cargo(WeaponManager manager, params string[] units)
    {
        WeaponMount hold = Find(manager.hardpointSets[CargoSlot], new[] { CargoMount });
        return hold == null ? Loadout.Mount.Empty : new Loadout.Mount(hold, new CargoLoad(new List<string>(units)));
    }

    private static Loadout Copy(Loadout preset)
    {
        Loadout copy = preset.Clone();
        int count = wantsManta.Count;
        for (int i = 0; i < count; i++)
            if (wantsManta[i].Preset == preset) wantsManta.Add((copy, wantsManta[i].Set));
        return copy;
    }

    private static readonly int[] MantaSets = { Outboard, OutboardAft };
    private static AircraftDefinition completedDef;
    private static WeaponMount completedManta;
    private static int completedWantCount = -1;

    internal static void CompletePreset(AircraftDefinition definition, WeaponManager live = null)
    {
        if (definition == null || definition.unitPrefab == null || Encyclopedia.WeaponLookup == null ||
            !Encyclopedia.WeaponLookup.TryGetValue(Manta, out WeaponMount manta) || manta == null) return;
        if (live == null && ReferenceEquals(completedDef, definition) && ReferenceEquals(completedManta, manta) &&
            completedWantCount == wantsManta.Count) return;
        HardpointSet[] template = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true).hardpointSets;
        for (int i = 0; i < MantaSets.Length; i++)
        {
            int set = MantaSets[i];
            if (template.Length <= set || template[set].hardpoints.Count == 0) continue;
            if (!template[set].weaponOptions.Contains(manta)) template[set].weaponOptions.Insert(1, manta);
            if (live != null && live.hardpointSets.Length > set && !live.hardpointSets[set].weaponOptions.Contains(manta))
                live.hardpointSets[set].weaponOptions.Insert(1, manta);
        }
        foreach ((Loadout preset, int set) in wantsManta)
            if (set < preset.mounts.Count && template.Length > set && template[set].hardpoints.Count > 0) preset.mounts[set] = Loadout.Mount.FromWeaponMountSafe(manta);
        completedDef = definition;
        completedManta = manta;
        completedWantCount = wantsManta.Count;
    }

    // One of the authored presets that this airbase and faction can arm, or null. Vanilla AI picks a random
    // mount per set, which hands the Groza random cargo, paratroops and strike stores that don't go together.
    internal static Loadout AiPreset(WeaponManager manager, Airbase airbase)
    {
        AircraftParameters parameters = manager.aircraft.definition.aircraftParameters;
        if (parameters == null || parameters.StandardLoadouts == null) return null;
        FactionHQ hq = airbase != null ? airbase.CurrentHQ : manager.aircraft.NetworkHQ;
        HardpointSet[] sets = manager.hardpointSets;
        var legal = new List<StandardLoadout>(parameters.StandardLoadouts.Length);
        for (int pIdx = 0; pIdx < parameters.StandardLoadouts.Length; pIdx++)
        {
            StandardLoadout p = parameters.StandardLoadouts[pIdx];
            if (p == null || p.disabled || p.loadout == null || p.loadout.mounts.Count > sets.Length) continue;
            bool ok = true;
            for (int i = 0; i < p.loadout.mounts.Count; i++)
            {
                WeaponMount m = p.loadout.mounts[i].WeaponMount;
                if (m == null) continue;
                if (!sets[i].weaponOptions.Contains(m) || !WeaponChecker.MountAllowedHQ(m, hq) ||
                    (airbase != null && !WeaponChecker.MountAllowedAirbase(m, airbase)))
                {
                    ok = false;
                    break;
                }
            }
            if (ok) legal.Add(p);
        }
        return legal.Count == 0 ? null : legal[UnityEngine.Random.Range(0, legal.Count)].loadout.Clone();
    }

    internal static Loadout UpgradeLoadout(Loadout loadout, int slots)
    {
        if (loadout == null || slots != SlotCount) return loadout;
        List<Loadout.Mount> selection = UpgradeSelection(loadout.mounts, m => m.WeaponMount != null ? m.WeaponMount.jsonKey : null,
            Loadout.Mount.FromWeaponMountSafe);
        return ReferenceEquals(selection, loadout.mounts) ? loadout : new Loadout(selection);
    }

    internal static List<SavedMount> UpgradeSaved(List<SavedMount> selection, int slots) => slots == SlotCount
        ? UpgradeSelection(selection, w => w is SavedWeaponMount saved ? saved.Key : null, SavedMount.FromWeaponMount) : selection;

    // wrap(null) is the empty row (Loadout.Mount.Empty, SavedMount.Empty); kept entries are copied as they are, cargo loads included.
    private static List<T> UpgradeSelection<T>(List<T> selection, Func<T, string> key, Func<WeaponMount, T> wrap)
    {
        if (selection == null || selection.Count <= CargoSlot || selection.Count > SlotCount) return selection;
        bool misplacedTender = IsTender(key(selection[CargoSlot]));
        string tenderKey = selection.Count > TenderSlot ? key(selection[TenderSlot]) : null;
        bool replaceTender = grozaTender != null && (tenderKey == TenderMount ||
            misplacedTender && string.IsNullOrEmpty(tenderKey));
        bool replaceDrone = wingRemora != null && selection.Count > DroneBaySlot && key(selection[DroneBaySlot]) == Remora;
        if (selection.Count == SlotCount && !misplacedTender && !replaceTender && !replaceDrone) return selection;
        var upgraded = new List<T>(selection);
        while (upgraded.Count < SlotCount) upgraded.Add(wrap(null));
        if (misplacedTender) upgraded[CargoSlot] = wrap(null);
        if (replaceTender) upgraded[TenderSlot] = wrap(grozaTender);
        if (replaceDrone) upgraded[DroneBaySlot] = wrap(wingRemora);
        return upgraded;
    }
}

/// <summary>
/// Opens the Groza's tail doors and cargo ramp and rolls vehicles and crates out of the hold: by parachute in the air, down
/// the lowered ramp once she stands still.
/// </summary>
internal sealed class MegaplaneRamp : MonoBehaviour
{
    internal const float RampOpen = -23.6f, PetalOpen = 95f;
    private const float ToRunway = 32.5f; // further down than level: under the parked ship the lip stands on the runway
    private Aircraft aircraft;
    private MegaplaneAirDeck airDeck;
    private BayDoor door;
    private WeaponManager manager;
    private float nextDrop, holdUntil, lowered;
    private bool dropping, holdOpen;
    private Transform ramp;
    private readonly List<(Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end)> parts =
        new List<(Transform, Quaternion, Vector3, float, float, float)>();

    internal float Open => door != null ? door.openAmount : 0f;
    internal BayDoor Door => door;
    internal bool HoldOpen => holdOpen;
    internal int QueuedDrops => dropping ? RemainingCargo : 0;
    internal bool HasCargo => RemainingCargo > 0;

    internal int RemainingCargo
    {
        get
        {
            if (aircraft == null || aircraft.weaponStations == null) return 0;
            int total = 0;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation s = aircraft.weaponStations[i];
                if (s != null && s.Cargo && s.Ammo > 0) total += s.Ammo;
            }
            return total;
        }
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        airDeck = GetComponent<MegaplaneAirDeck>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "BS_HoldDoor") door = t.GetComponent<BayDoor>();
            else if (t.name == "Ramp") parts.Add((ramp = t, t.localRotation, Vector3.right, RampOpen, .48f, 1f));
            else if (t.name == "AftDoor_L") parts.Add((t, t.localRotation, Vector3.forward, -PetalOpen, 0f, .55f));
            else if (t.name == "AftDoor_R") parts.Add((t, t.localRotation, Vector3.forward, PetalOpen, 0f, .55f));
        }
        manager = aircraft != null ? aircraft.weaponManager : null;
        if (manager != null) manager.OnWeaponsLoaded += FitCargo;
    }

    private void Start()
    {
        if (door != null && !aircraft.networked) door.OpenDoor(float.MaxValue); // on show in the hangar, as the C-75's
    }

    private void OnDestroy()
    {
        if (manager != null) manager.OnWeaponsLoaded -= FitCargo;
    }

    internal void ToggleHoldOpen()
    {
        holdOpen = !holdOpen;
        if (door != null)
            door.OpenDoor(holdOpen ? 3f : 0f);
    }

    internal void ToggleDropAll() => dropping = !dropping && RemainingCargo > 0;

    // Carried vehicles hide with the hold interior's LOD. The cargo screen adds and removes them one by one.
    internal void FitCargo()
    {
        if (manager == null) return;
        foreach (HardpointSet row in manager.hardpointSets)
            if (row.name == "CARGO HOLD")
                foreach (Hardpoint point in row.hardpoints)
                {
                    if (point.transform == null) continue;
                    MegaplaneLod.FitCargoBerth(point.transform, point.spawnedPrefab);
                    if (point.spawnedPrefab == null || !point.spawnedPrefab.TryGetComponent(out UnitCargo hold)) continue;
                    hold.OnCargoChanged -= FitCargo;
                    hold.OnCargoChanged += FitCargo;
                }
    }

    // The game snaps a load to the centre line at the rear edge of the hold and lets go a few metres on. Here that edge is
    // the ramp hinge, 20 m inside the hull: each load rolls out along its own lane and leaves past the ramp lip. In the air
    // it goes out under parachutes; on the ground it waits for her to stop, and the winch lets it down the ramp.
    internal static async UniTask RollOut(CarriedUnit load)
    {
        CancellationToken cancel = load.destroyCancellationToken;
        Transform t = load.transform, deck = t.parent;
        var carrier = (Aircraft)load.attachedUnit;
        UnitDefinition unit = load.definition;
        MegaplaneRamp own = carrier.GetComponent<MegaplaneRamp>();
        while (!cancel.IsCancellationRequested && !carrier.disabled && carrier.radarAlt < 5f && own.lowered < 1f)
        {
            own.holdUntil = Time.time + 3f;
            await UniTask.Yield();
        }
        if (cancel.IsCancellationRequested || carrier.disabled) return; // nothing drives out of a wreck
        bool ground = own.lowered >= 1f;
        Vector3 lane = t.localPosition;
        Quaternion level = t.localRotation;
        float half = unit.length * .5f, speed = 0f, slope = 0f, drop = 0f;
        float hinge = deck.InverseTransformPoint(own.ramp.position).z;
        float lip = deck.InverseTransformPoint(own.door.transform.position).z - half - 1f;
        if (ground)
        {
            slope = Mathf.Tan(ToRunway * Mathf.Deg2Rad);
            Vector3 foot = deck.TransformPoint(new Vector3(lane.x, lane.y - unit.spawnOffset.y, hinge - 17f));
            drop = Physics.Raycast(foot, Vector3.down, out RaycastHit hit, 40f, (int)PhysicsLayers.StaticsMask) ? hit.distance : 12f;
            lip = hinge - drop / slope - half - 1f;
        }
        float Floor(float z) => -Mathf.Min(drop, slope * Mathf.Max(0f, hinge - z));
        while (!cancel.IsCancellationRequested && t.localPosition.z > lip)
        {
            speed = ground ? Mathf.Min(speed + 2f * Time.deltaTime, 4f) : speed + Scalar.Pull * Time.deltaTime;
            if (ground) own.holdUntil = Time.time + 3f;
            float z = t.localPosition.z - speed * Time.deltaTime, front = Floor(z + half), rear = Floor(z - half);
            t.localPosition = new Vector3(lane.x, lane.y + (front + rear) * .5f, z);
            t.localRotation = Quaternion.AngleAxis(Mathf.Atan2(rear - front, unit.length) * Mathf.Rad2Deg, Vector3.right) * level;
            await UniTask.Yield();
        }
        await UniTask.WaitForFixedUpdate();
        if (cancel.IsCancellationRequested) return;
        if (carrier.IsServer)
        {
            Vector3 velocity = load.part.rb.GetPointVelocity(t.position) - t.forward * speed;
            load.gameObject.SetActive(false);
            Unit dropped = NetworkSceneSingleton<Spawner>.i.SpawnUnit(unit, t.position, t.rotation, velocity, carrier, carrier.GetPlayer());
            if (dropped.TryGetComponent(out Rigidbody body)) body.linearVelocity = velocity;
            if (dropped is GroundVehicle vehicle)
            {
                if (ground) vehicle.DeployFromRamp(carrier);
                else vehicle.RpcAirdrop(carrier);
            }
            else if (dropped is Container box)
            {
                if (ground) box.DeployFromRamp(carrier);
                else box.RpcAirdrop(carrier);
            }
            dropped.gameObject.AddComponent<ImpactDetector>().Initialize(unit.impactTolerance, removeWhenSlow: true);
            if (ground) RollClear(body, carrier, dropped is GroundVehicle ? carrier.maxRadius + 45f : 125f).Forget();
        }
        Object.Destroy(load.gameObject);
    }

    // A vehicle wakes up only once it is maxRadius + 40 m from the ship that brought it, and the next load needs the room.
    private static async UniTask RollClear(Rigidbody body, Aircraft carrier, float clear)
    {
        float spread = UnityEngine.Random.Range(-.35f, .35f);
        while (body != null && carrier != null && carrier.radarAlt < 1f && (body.position - carrier.transform.position).sqrMagnitude < clear * clear)
        {
            Vector3 push = ((carrier.transform.right * spread - carrier.transform.forward) * 8f - body.linearVelocity) * 3f;
            push.y = 0f;
            body.AddForce(push, ForceMode.Acceleration);
            await UniTask.WaitForFixedUpdate();
        }
    }

    internal static void BeginExitCorridor(Aircraft carrier, Unit spawned)
    {
        if (carrier == null || spawned == null || spawned.gameObject.GetComponent<MegaplaneCargoCorridor>() != null) return;
        if (spawned is not GroundVehicle && spawned is not Container) return;
        if ((spawned.transform.position - carrier.transform.position).sqrMagnitude > 140f * 140f) return;
        MegaplaneRamp ramp = carrier.GetComponent<MegaplaneRamp>();
        if (ramp != null && ramp.door != null) spawned.gameObject.AddComponent<MegaplaneCargoCorridor>().Bind(carrier, ramp.door.transform);
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) dropping = holdOpen = false;
        bool inUse = holdOpen || dropping || Time.time < holdUntil;
        bool parked = aircraft != null && aircraft.networked && aircraft.radarAlt < .5f && aircraft.speed < 3f;
        lowered = Mathf.MoveTowards(lowered, inUse && parked && Open > .99f ? 1f : 0f, Time.deltaTime / 5f);
        // The tail doors wait until the ramp is up from the runway.
        if (door != null && (inUse || lowered > 0f || airDeck != null && airDeck.WantsRamp) && door.openTimer < 1.5f)
            door.OpenDoor(2.5f);

        if (dropping && aircraft.LocalSim && Time.time >= nextDrop)
        {
            nextDrop = Time.time + .25f;
            WeaponStation cargoStation = FindLoadedCargoStation();
            if (cargoStation == null) dropping = false;
            else if (cargoStation.SafetyIsOn(aircraft))
            {
                dropping = false;
                HudBus.Notice("sys", HudTone.Caution, "CARGO DROP STOPPED", "STATION SAFETY ACTIVE");
            }
            else if (cargoStation.Ready() && !cargoStation.SalvoInProgress) cargoStation.LaunchMount(aircraft, null, default(GlobalPosition));
        }

        float open = Open;

        foreach ((Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end) in parts)
            if (t != null && t.IsChildOf(transform))
            {
                float turn = angle * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, open));
                if (t == ramp) turn -= ToRunway * Mathf.SmoothStep(0f, 1f, lowered);
                t.localRotation = rest * Quaternion.AngleAxis(turn, axis);
            }
    }

    private WeaponStation FindLoadedCargoStation()
    {
        if (aircraft == null || aircraft.weaponStations == null) return null;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation s = aircraft.weaponStations[i];
            if (s != null && s.Cargo && s.Ammo > 0) return s;
        }
        return null;
    }
}

// Brief collision exclusion between a freshly released cargo vehicle/container and the Groza's aft hull
// so loads rolling off the ramp never snag or detonate against the ramp lip or tail cone.
internal sealed class MegaplaneCargoCorridor : MonoBehaviour
{
    private const float Duration = 2.6f, ClearDistance = 42f;
    private Transform exit;
    private List<Collider> ours, theirs;
    private float expiresAt;

    internal void Bind(Aircraft host, Transform holdExit)
    {
        exit = holdExit;
        expiresAt = Time.time + Duration;
        theirs = GatherColliders(gameObject, null, 0f);
        ours = GatherColliders(host.gameObject, transform, ClearDistance);
        SetIgnore(true);
    }

    private void FixedUpdate()
    {
        if (exit == null || Time.time >= expiresAt || (transform.position - exit.position).sqrMagnitude > ClearDistance * ClearDistance)
        {
            SetIgnore(false);
            Destroy(this);
        }
    }

    private void OnDestroy() => SetIgnore(false);

    private void SetIgnore(bool ignore)
    {
        if (ours == null || theirs == null) return;
        for (int i = 0; i < ours.Count; i++)
        {
            Collider a = ours[i];
            if (a == null) continue;
            for (int j = 0; j < theirs.Count; j++)
            {
                Collider b = theirs[j];
                if (b != null) Physics.IgnoreCollision(a, b, ignore);
            }
        }
    }

    private static List<Collider> GatherColliders(GameObject root, Transform near, float radius)
    {
        var set = new HashSet<Collider>();
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
        {
            if (c == null || c.isTrigger) continue;
            if (near != null && c.bounds.SqrDistance(near.position) > radius * radius) continue;
            set.Add(c);
        }
        return new List<Collider>(set);
    }
}

// Built-in equipment the loadout chooses: the belly bay (fighter pair, railgun, laser or cruise pallets) and the VLS
// silo pairs. Each choice is a marker mount; Hardpoint.SpawnMount instantiates its prefab under the carrier on every
// peer, and the marker tells this host what to switch on. The native loadout sync carries the choice, and
// SpawnWeapons fits the markers before OrganizeWeaponStations, where only switched-on batteries get a station.
internal sealed class MegaplaneOutfit : MonoBehaviour
{
    internal const string Bay = "bay", Stern = "stern", VlsForward = "vlsF", VlsAft = "vlsA", Laser = "laser", Cruise = "cruise";
    internal const string Railgun = "trident"; // the gun it replaced; saved loadouts hold this key
    private static readonly string[] Groups = { Bay, Stern, VlsForward, VlsAft };

    private readonly Dictionary<string, MegaplaneOutfitMount> fitted = new Dictionary<string, MegaplaneOutfitMount>();
    private MegaplaneBay bay;
    private MegaplaneBellyGun gun;
    private GameObject[] hoistArt, railArt, laserArt, trapezeArt, sternArt;
    private MegaplaneCruiseDoor[] cruiseDoors;
    private MeshFilter liner;
    private MegaplaneOutfitPart[] parts;
    private bool cached;

    internal string Fitted(string group) => fitted.TryGetValue(group, out MegaplaneOutfitMount m) && m != null ? m.Kind : null;

    private void Awake()
    {
        Cache();
        foreach (string group in Groups) if (!fitted.ContainsKey(group)) Apply(group);
    }

    private void Cache()
    {
        if (cached) return;
        cached = true;
        bay = GetComponent<MegaplaneBay>();
        gun = GetComponent<MegaplaneBellyGun>();
        List<GameObject> hoist = new(), rail = new(), laser = new(), trapeze = new(), stern = new();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            // The hoist serves both belly guns; each gun brings its own art, machinery and turret.
            string name = t.name;
            int start = name.StartsWith("Int_", StringComparison.Ordinal) ? 4 : name.StartsWith("Detail_", StringComparison.Ordinal) ? 7 : 0;
            bool Is(string set) => string.CompareOrdinal(name, start, set, 0, set.Length) == 0;
            if (Is("BellyGun_")) hoist.Add(t.gameObject);
            else if (Is("Railgun_")) rail.Add(t.gameObject);
            else if (Is("Laser_")) laser.Add(t.gameObject);
            else if (name == "AirDeck_Car" || name.StartsWith("AirDeck_Boom_") || name.StartsWith("FighterSlot_S")) stern.Add(t.gameObject);
            else if (name.StartsWith("Trapeze") || name.StartsWith("FighterSlot_")) trapeze.Add(t.gameObject);
            else if (liner == null && name == "FighterBay_Liner") liner = t.GetComponent<MeshFilter>();
        }
        hoistArt = hoist.ToArray();
        railArt = rail.ToArray();
        laserArt = laser.ToArray();
        trapezeArt = trapeze.ToArray();
        sternArt = stern.ToArray();
        parts = GetComponentsInChildren<MegaplaneOutfitPart>(true);
        cruiseDoors = GetComponentsInChildren<MegaplaneCruiseDoor>(true);
    }

    internal void Fit(MegaplaneOutfitMount mount)
    {
        Cache();
        fitted[mount.Group] = mount;
        Apply(mount.Group);
    }

    // RemoveMount destroys at frame end, after the next loadout's markers fitted: only the current marker clears.
    internal void Clear(MegaplaneOutfitMount mount)
    {
        if (!fitted.TryGetValue(mount.Group, out MegaplaneOutfitMount current) || current != mount) return;
        fitted.Remove(mount.Group);
        Apply(mount.Group);
    }

    // Old marker instances live to the end of the frame. A row just emptied in
    // the hangar must stop contributing batteries before native station assembly.
    internal void ClearEmptyRows(HardpointSet[] rows)
    {
        foreach (string group in Groups)
        {
            if (!fitted.TryGetValue(group, out MegaplaneOutfitMount current) || current == null) continue;
            if (!HasMountAtAnchor(rows, current.transform.parent))
                Clear(current);
        }
    }

    private static bool HasMountAtAnchor(HardpointSet[] rows, Transform anchor)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            List<Hardpoint> hardpoints = rows[i].hardpoints;
            for (int j = 0; j < hardpoints.Count; j++)
                if (hardpoints[j].transform == anchor && hardpoints[j].GetMount().MountType != MountType.Empty) return true;
        }
        return false;
    }

    private void Apply(string group)
    {
        string kind = Fitted(group);
        if (group == Bay)
        {
            bool rail = kind == Railgun, laser = kind == Laser;
            bool cruise = kind == Cruise;
            bool fighters = kind != null && !rail && !laser && !cruise;
            Show(hoistArt, rail || laser);
            Show(railArt, rail);
            Show(laserArt, laser);
            Show(trapezeArt, fighters);
            if (gun != null) gun.Fit(rail || laser ? kind : null);
            if (bay != null) bay.Configure(fighters ? kind : null);
            foreach (MegaplaneCruiseDoor door in cruiseDoors)
            {
                if (door == null) continue;
                GameObject rack = door.transform.parent.gameObject;
                if (cruise || rack.activeSelf) door.ResetClosed();
                rack.SetActive(cruise);
                if (!cruise) continue;
                Transform pallet = fitted[group].transform.Find("CruisePallet_" + rack.name.Substring("CruiseRack_".Length));
                if (pallet != null) pallet.GetComponent<MegaplaneCruisePallet>().Bind(door, liner);
            }
        }
        else if (group == Stern)
        {
            Show(sternArt, kind != null);
            if (bay != null) bay.ConfigureStern(kind);
        }
        foreach (MegaplaneOutfitPart part in parts)
            if (part != null && part.Group == group) part.gameObject.SetActive(part.Kind == kind);
    }

    private static void Show(GameObject[] art, bool on)
    {
        foreach (GameObject piece in art) if (piece != null) piece.SetActive(on);
    }
}

// On a marker mount's prefab: fits its outfit to the carrier it was spawned under.
internal sealed class MegaplaneOutfitMount : MonoBehaviour
{
    [SerializeField] internal string Group, Kind;

    private void Awake()
    {
        MegaplaneOutfit host = GetComponentInParent<MegaplaneOutfit>();
        if (host != null) host.Fit(this);
    }

    private void OnDestroy()
    {
        MegaplaneOutfit host = GetComponentInParent<MegaplaneOutfit>();
        if (host != null) host.Clear(this);
    }
}

// On a built-in battery that only exists in one outfit (a VLS silo of one missile type).
internal sealed class MegaplaneOutfitPart : MonoBehaviour
{
    [SerializeField] internal string Group, Kind;
}

internal static class MegaplaneOutfits
{
    internal const string KeyPrefix = "BS_Groza_";

    internal static bool IsOutfit(WeaponMount mount) => mount != null && mount.jsonKey != null && mount.jsonKey.StartsWith(KeyPrefix);

    // The bay loads of the destroyer role; every other one is a fighter pair.
    internal static bool IsHeavyBay(string key) => key == MegaplaneStores.BayKey(MegaplaneOutfit.Railgun) ||
        key == MegaplaneStores.BayKey(MegaplaneOutfit.Laser) || key == MegaplaneCruiseBank.Key;

    // A mount that carries no weapon of its own: its prefab is the marker. Info and ammo, when given, are what the
    // loadout bills (WeaponChecker: emptyCost + costPerRound x ammo); the batteries it switches on hold the rounds.
    internal static WeaponMount Marker(Transform holder, string key, string name, string group, string kind,
        WeaponInfo info = null, int ammo = 0, float cost = 0f, float mass = 0f)
    {
        WeaponMount mount = ScriptableObject.CreateInstance<WeaponMount>();
        mount.name = mount.jsonKey = key;
        mount.mountName = name;
        mount.prefab = MarkerPrefab(holder, key, group, kind);
        mount.info = info;
        mount.ammo = ammo;
        mount.emptyCost = cost;
        mount.emptyMass = mass;
        mount.mass = mass;
        mount.sortWeapons = false;
        mount.GearSafety = false;
        mount.GroundSafety = false;
        return mount;
    }

    internal static GameObject MarkerPrefab(Transform holder, string key, string group, string kind)
    {
        var prefab = new GameObject(key);
        prefab.transform.SetParent(holder, false);
        MegaplaneOutfitMount marker = prefab.AddComponent<MegaplaneOutfitMount>();
        marker.Group = group;
        marker.Kind = kind;
        return prefab;
    }
}
