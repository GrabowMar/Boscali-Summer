using System.Collections.Generic;
using System.Text;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class MegaplaneStores
{
    internal const string HaloMount = "AB_Paratroopers_x16", TenderMount = "VG_Skywell_Kit";
    internal const string GrozaTenderMount = "VG_Skywell_Groza", WingRemoraMount = "VG_Remora_GrozaWingBay";
    private const string Remora = "VG_Remora_ARM1_single", Manta = "VG_Manta_Wing", Scythe = "AAM2_double", GunPod = "gunpod_20mm";
    // Rows 0-5 keep their old meaning (saved loadouts and mission files list mounts by row); 6+ were appended.
    internal const int Inboard = 0, Outboard = 1, CargoSlot = 2, TenderSlot = 3, TroopSlot = 4, DroneBaySlot = 5,
        BaySlot = 6, InboardAft = 7, OutboardAft = 8, VlsForwardSlot = 9, VlsAftSlot = 10, SlotCount = 11;
    internal static string Summary { get; private set; } = "not built";
    internal const float DoorSeconds = 8f;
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
    };
    private static readonly string[] EscortMounts =
    {
        Manta, Remora, Scythe, "AAM1_double", "AAM3_double", "AAM4_double",
        "RocketPod1_single", "AGM1_single", GunPod,
    };
    // Wing cells drop single rounds on a rail (MegaplaneWingBay.SetDropRails), so only MountedMissile stores fit:
    // no rocket pods or launchers, which would fire inside the closed cell.
    private static readonly string[] WingBayMounts =
    {
        WingRemoraMount, "AGM_heavy_single", "ARM1_single", "bomb_500_single", "bomb_250_glide_double",
        "bomb_cluster1_single", "bomb_penetrator1_mount",
    };

    private static WeaponMount Mount(Encyclopedia e, string key)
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
        var cargo = new List<WeaponMount>();
        for (int i = 0; i < e.weaponMounts.Count; i++)
        {
            WeaponMount m = e.weaponMounts[i];
            if (m != null && !IsTender(m.jsonKey) && !m.Troops && m.prefab != null &&
                m.prefab.GetComponentInChildren<MountedUnit>(true) is MountedUnit c && c.definition != null)
                cargo.Add(m);
        }
        cargo.Sort((a, b) => string.Compare(a.mountName ?? a.jsonKey, b.mountName ?? b.jsonKey, StringComparison.OrdinalIgnoreCase));

        Transform exit = value;
        foreach (string side in new[] { "L", "R" })
        {
            Transform berth = nodes["Hardpoint_Hold_" + side + "_0"];
            Transform guide = nodes["HoldGuide_" + side];
            berth.rotation = Quaternion.LookRotation(berth.position - guide.position, aircraft.transform.up);
        }
        UnitPart holdPart = exit.GetComponentInParent<UnitPart>(true);
        var doorGo = new GameObject("BS_HoldDoor");
        doorGo.transform.SetParent(holdPart.transform, false);
        doorGo.transform.SetPositionAndRotation(exit.position, aircraft.transform.rotation);
        BayDoor door = doorGo.AddComponent<BayDoor>();
        door.openSpeed = 1f / DoorSeconds;
        door.closeSpeed = 1f / DoorSeconds;
        door.hingeAngle = 0f;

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

        manager.hardpointSets = new[]
        {
            Set(nodes, "INBOARD STRIKE FWD", "Hardpoint_I_", Options(StrikeMounts), null, "_0"),
            Set(nodes, "OUTBOARD ESCORT FWD", "Hardpoint_O_", Options(EscortMounts), null, "_0"),
            Set(nodes, "CARGO HOLD", "Hardpoint_Hold_", cargo, door, "_0"),
            Set(nodes, "SKYWELL TENDER", "Hardpoint_Skywell", Mounted(grozaTender), null),
            Set(nodes, "PARATROOP STICK", "Hardpoint_Hold_C_1", Options(HaloMount), door),
            Set(nodes, "WING DRONE BAY", MegaplaneWingBay.HardpointPrefix, WingBay(e), null),
            Set(nodes, "BELLY BAY", bayAnchor, Outfits(MegaplaneOutfit.Bay), null),
            Set(nodes, "INBOARD STRIKE AFT", "Hardpoint_I_", Options(StrikeMounts), null, "_3"),
            Set(nodes, "OUTBOARD ESCORT AFT", "Hardpoint_O_", Options(EscortMounts), null, "_3"),
            Set(nodes, "VLS FORWARD", Anchor(aircraft, nodes, "Hardpoint_VLS_F", "SiloMount_0"), Outfits(MegaplaneOutfit.VlsForward), null),
            Set(nodes, "VLS AFT", Anchor(aircraft, nodes, "Hardpoint_VLS_A", "SiloMount_2"), Outfits(MegaplaneOutfit.VlsAft), null),
        };

        string revoker = BayKey("Fighter1"), vortex = BayKey("SmallFighter1"), trident = BayKey(MegaplaneOutfit.Trident);
        // Each VLS row offers its own marker per missile type; a preset names both rows' keys and Find takes the one it has.
        string[] nl98 = Vls(0), r9 = Vls(1);
        string[] vlsForward = JoinArrays(nl98, r9), vlsAft = JoinArrays(r9, nl98);
        Loadout invasion = Fit(manager,
            (CargoSlot, new[] { "6x6_1_APCx1", "6x6_1_AAx1" }), (TroopSlot, new[] { HaloMount }), (TenderSlot, new[] { GrozaTenderMount }),
            (Inboard, new[] { "AGM1_double", "AGM_heavy_single" }), (Outboard, new[] { Scythe }),
            (DroneBaySlot, new[] { WingRemoraMount, "ARM1_single" }), (VlsForwardSlot, vlsForward));
        Loadout carrier = Fit(manager,
            (BaySlot, new[] { vortex, revoker }), (DroneBaySlot, new[] { WingRemoraMount, "ARM1_single" }), (TenderSlot, new[] { GrozaTenderMount }),
            (Inboard, new[] { Remora, "ARM1_double" }), (InboardAft, new[] { Remora, "AAM4_single" }),
            (Outboard, new[] { Manta, Scythe }), (OutboardAft, new[] { Manta, "AAM3_double", Scythe }), (VlsAftSlot, vlsAft));
        Loadout destroyer = Fit(manager,
            (BaySlot, new[] { trident }), (Inboard, new[] { "AGM_heavy_triple", "AGM_heavy_single" }),
            (InboardAft, new[] { "AGM_heavy_triple", "bomb_500_glide_single", "AGM_heavy_single" }), (Outboard, new[] { "AAM4_double", Scythe }),
            (OutboardAft, new[] { GunPod, "RocketPod1_single" }), (DroneBaySlot, new[] { "AGM_heavy_single" }),
            (VlsForwardSlot, vlsForward), (VlsAftSlot, vlsAft));
        parameters.DefaultPlayerLoadout = invasion;
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "CARGO GROZA", loadout = Copy(invasion), FuelRatio = 1f },
            new StandardLoadout { Name = "CARRIER GROZA", loadout = carrier, FuelRatio = 1f },
            new StandardLoadout { Name = "DESTROYER GROZA", loadout = destroyer, FuelRatio = 1f },
        };
        aircraft.gameObject.AddComponent<MegaplaneRamp>();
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

    private static string[] JoinArrays(string[] first, string[] second)
    {
        var result = new string[first.Length + second.Length];
        Array.Copy(first, 0, result, 0, first.Length);
        Array.Copy(second, 0, result, first.Length, second.Length);
        return result;
    }

    private static List<WeaponMount> Mounted(WeaponMount mount) => mount != null ? new List<WeaponMount> { mount } : new List<WeaponMount>();

    internal static string BayKey(string kind) => MegaplaneOutfits.KeyPrefix + "Bay_" + kind;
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

    // The marker mounts for the BELLY BAY and VLS rows. A fighter pair bills its two airframes, the Trident and the
    // silo loads their rounds; the batteries they switch on hold the real ammunition.
    private static void BuildOutfits(Transform holder)
    {
        foreach (AircraftDefinition fighter in MegaplaneBayTemplate.Fighters)
            outfits.Add(MegaplaneOutfits.Marker(holder, BayKey(fighter.jsonKey), fighter.unitName + " x2 (parasite)", MegaplaneOutfit.Bay,
                fighter.jsonKey, cost: 2f * fighter.value, mass: 2f * fighter.mass));
        if (MegaplaneGuns.Trident != null)
            outfits.Add(MegaplaneOutfits.Marker(holder, BayKey(MegaplaneOutfit.Trident), MegaplaneGuns.Trident.weaponName + " railgun (both bays)",
                MegaplaneOutfit.Bay, MegaplaneOutfit.Trident, MegaplaneGuns.Trident, MegaplaneGuns.RailRounds));
        foreach (string group in new[] { MegaplaneOutfit.VlsForward, MegaplaneOutfit.VlsAft })
            foreach ((string kind, WeaponInfo info, int rounds) in MegaplaneGuns.SiloKinds)
                outfits.Add(MegaplaneOutfits.Marker(holder, MegaplaneOutfits.KeyPrefix + group + "_" + kind,
                    info.weaponName + " VLS x" + 2 * rounds, group, kind, info, 2 * rounds));
    }

    // A one-off hardpoint for an outfit row, on the section that holds the equipment it switches.
    private static string Anchor(Aircraft aircraft, Dictionary<string, Transform> nodes, string name, string near)
    {
        if (!nodes.TryGetValue(near, out Transform at)) return name;
        UnitPart part = at.GetComponentInParent<UnitPart>(true);
        var anchor = new GameObject(name).transform;
        anchor.SetParent(part != null ? part.transform : aircraft.transform, false);
        anchor.SetPositionAndRotation(at.position, aircraft.transform.rotation);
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
            mount.Cargo = false;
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
        anchor.SetPositionAndRotation(aircraft.transform.TransformPoint(new Vector3(0f, 3.41f, -81.95f)), aircraft.transform.rotation);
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

    private static Loadout Copy(Loadout preset)
    {
        Loadout copy = preset.Clone();
        int count = wantsManta.Count;
        for (int i = 0; i < count; i++)
            if (wantsManta[i].Preset == preset) wantsManta.Add((copy, wantsManta[i].Set));
        return copy;
    }

    internal static void CompletePreset(AircraftDefinition definition, WeaponManager live = null)
    {
        if (definition == null || definition.unitPrefab == null || Encyclopedia.WeaponLookup == null ||
            !Encyclopedia.WeaponLookup.TryGetValue(Manta, out WeaponMount manta) || manta == null) return;
        HardpointSet[] template = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true).hardpointSets;
        foreach (int set in new[] { Outboard, OutboardAft })
        {
            if (template.Length <= set || template[set].hardpoints.Count == 0) continue;
            if (!template[set].weaponOptions.Contains(manta)) template[set].weaponOptions.Insert(1, manta);
            if (live != null && live.hardpointSets.Length > set && !live.hardpointSets[set].weaponOptions.Contains(manta))
                live.hardpointSets[set].weaponOptions.Insert(1, manta);
        }
        foreach ((Loadout preset, int set) in wantsManta)
            if (set < preset.mounts.Count && template.Length > set && template[set].hardpoints.Count > 0) preset.mounts[set] = Loadout.Mount.FromWeaponMountSafe(manta);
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

internal sealed class MegaplaneRamp : MonoBehaviour
{
    internal const float RampOpen = -23.6f, PetalOpen = 95f, BayDoorOpen = 60f;
    private Aircraft aircraft;
    private BayDoor door;
    private WeaponManager manager;
    private float aisleFreeAt;
    private float nextQueuedDrop;
    private int queuedDrops;
    private bool holdOpen;
    private readonly List<(Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end)> parts =
        new List<(Transform, Quaternion, Vector3, float, float, float)>();

    internal float Open => door != null ? door.openAmount : 0f;
    internal bool HoldOpen => holdOpen;
    internal int QueuedDrops => queuedDrops;
    internal bool HasCargo => RemainingCargo > 0 || queuedDrops > 0;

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
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "BS_HoldDoor") door = t.GetComponent<BayDoor>();
            else if (t.name == "Ramp") parts.Add((t, t.localRotation, Vector3.right, RampOpen, .48f, 1f));
            else if (t.name == "AftDoor_L") parts.Add((t, t.localRotation, Vector3.forward, -PetalOpen, 0f, .55f));
            else if (t.name == "AftDoor_R") parts.Add((t, t.localRotation, Vector3.forward, PetalOpen, 0f, .55f));
            else if (t.name == "BayDoor_L") parts.Add((t, t.localRotation, Vector3.forward, -BayDoorOpen, 0f, 1f));
            else if (t.name == "BayDoor_R") parts.Add((t, t.localRotation, Vector3.forward, BayDoorOpen, 0f, 1f));
        }
        manager = aircraft != null ? aircraft.weaponManager : null;
        if (manager != null) manager.OnWeaponsLoaded += FitCargo;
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

    internal void ToggleDropAll()
    {
        if (queuedDrops > 0)
        {
            queuedDrops = 0;
            return;
        }
        int remaining = RemainingCargo;
        if (remaining <= 0) return;
        queuedDrops = remaining;
        nextQueuedDrop = 0f;
        if (door != null && Open < .98f) door.OpenDoor(MegaplaneStores.DoorSeconds + 3f);
    }

    // shortcut: the hold (Build's cargo list, FitCargo, ReserveCargoRail, ReleaseCargoOnDestruction) still works on MountedUnit, but
    // 0.35 vehicles ride in UnitCargo and MountedUnit only launches aircraft; port the hold to UnitCargo in the cargo-hold phase.
    internal void FitCargo()
    {
        if (manager == null) return;
        HardpointSet row = null;
        for (int i = 0; i < manager.hardpointSets.Length; i++)
            if (manager.hardpointSets[i].name == "CARGO HOLD") { row = manager.hardpointSets[i]; break; }
        if (row == null) return;
        foreach (Hardpoint point in row.hardpoints)
        {
            Transform berth = point.transform;
            if (berth == null) continue;
            // RemoveMount destroys the previous clone at frame end. Enrol the
            // newly installed one even when both still parent to this berth.
            GameObject mount = point.spawnedPrefab;
            MegaplaneLod.FitCargoBerth(berth, mount);
            if (mount == null) continue;
            foreach (MountedUnit cargo in mount.GetComponentsInChildren<MountedUnit>(true))
            {
                if (cargo.fired) continue;
                // This hold uses a sequenced BayDoor. MountedUnit's native
                // wait-until-open only applies to the Tarantula's CargoRamp.
                cargo.railDelay = Mathf.Max(cargo.railDelay, MegaplaneStores.DoorSeconds + .15f);
                cargo.railDirection = MountedUnit.RailDirection.Backward;
                cargo.railVector = Vector3.back;
                float lowest = float.PositiveInfinity;
                foreach (Renderer renderer in cargo.GetComponentsInChildren<Renderer>())
                {
                    if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer) continue;
                    Bounds b = renderer.localBounds;
                    Matrix4x4 toBerth = berth.worldToLocalMatrix * renderer.localToWorldMatrix;
                    Vector3 e = b.extents;
                    float radius = Mathf.Abs(toBerth.m10)*e.x + Mathf.Abs(toBerth.m11)*e.y + Mathf.Abs(toBerth.m12)*e.z;
                    lowest = Mathf.Min(lowest, toBerth.MultiplyPoint3x4(b.center).y - radius);
                }
                if (float.IsInfinity(lowest)) continue;
                // The centre rollers project 7 cm, the outer stock rails 14 cm.
                float railTop = berth.name == "Hardpoint_Hold_C_0" ? .075f : .145f;
                cargo.transform.position += berth.up * Mathf.Clamp(railTop - lowest, -.15f, .36f);
                cargo.mountedPosition = cargo.transform.localPosition;
            }
        }
    }

    internal void ReserveCargoRail(MountedUnit cargo)
    {
        if (door == null || cargo.hardpoint == null || cargo.hardpoint.GetCargoDoor() != door) return;
        Vector3 forward = cargo.transform.forward;
        Vector3 railVelocity = cargo.transform.parent.TransformVector(cargo.railVector * cargo.railSpeed);
        float speed = -Vector3.Dot(railVelocity, forward);
        if (speed <= 0f) return;
        // Wait only for the remaining door travel instead of a full cycle when the ramp is already open.
        float remainingDoor = Open >= .98f ? .15f : Mathf.Max(.2f, (1f - Open) * MegaplaneStores.DoorSeconds + .25f);
        float vehicleLength = cargo.definition != null ? Mathf.Max(cargo.definition.length, 4f) : 6f;
        float distance = Mathf.Max(0f, Vector3.Dot(cargo.transform.position - door.transform.position, forward)) + vehicleLength * .75f;
        float start = Mathf.Max(Time.time + remainingDoor, aisleFreeAt);
        cargo.railDelay = Mathf.Max(.05f, start - Time.time);
        aisleFreeAt = start + distance / speed + .45f;
        if (door.openTimer < (aisleFreeAt - Time.time) + 1.5f) door.OpenDoor((aisleFreeAt - Time.time) + 2f);
    }

    // Courier CargoRelease: Groza's cargo berths sit on core fuselage parts that do not detach on destruction,
    // so native MountedUnit keeps vehicles trapped in the wreck unless released explicitly when disabled.
    internal static void ReleaseCargoOnDestruction(Aircraft carrier)
    {
        if (carrier == null || carrier.unitState == Unit.UnitState.Returned ||
            GameRefs.AircraftRefs.MountedUnitOnPartDetached == null) return;
        var seen = new HashSet<MountedUnit>();
        foreach (MountedUnit item in carrier.GetComponentsInChildren<MountedUnit>(true))
            if (item != null) seen.Add(item);
        if (carrier.partLookup != null)
        {
            for (int i = 0; i < carrier.partLookup.Count; i++)
            {
                UnitPart part = carrier.partLookup[i];
                if (part == null) continue;
                foreach (MountedUnit item in part.GetComponentsInChildren<MountedUnit>(true))
                    if (item != null) seen.Add(item);
            }
        }
        foreach (MountedUnit item in seen)
        {
            if (item == null || !item.gameObject.activeSelf || item.fired || item.detached) continue;
            UnitPart host = item.attachedPart;
            if (host == null || host.rb == null) continue;
            GameRefs.AircraftRefs.MountedUnitOnPartDetached.Invoke(item, new object[] { host });
        }
    }

    internal static void BeginExitCorridor(Aircraft carrier, Unit spawned)
    {
        if (carrier == null || spawned == null || spawned.gameObject.GetComponent<MegaplaneCargoCorridor>() != null) return;
        if (spawned is not GroundVehicle && spawned is not Container) return;
        if ((spawned.transform.position - carrier.transform.position).sqrMagnitude > 140f * 140f) return;
        spawned.gameObject.AddComponent<MegaplaneCargoCorridor>().Bind(carrier);
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled)
        {
            queuedDrops = 0;
            holdOpen = false;
        }
        if (door != null && (holdOpen || Time.time < aisleFreeAt || queuedDrops > 0) && door.openTimer < 1.5f)
            door.OpenDoor(2.5f);

        if (queuedDrops > 0 && aircraft != null && !aircraft.disabled && aircraft.LocalSim && Time.time >= nextQueuedDrop && Time.time >= aisleFreeAt - .15f)
        {
            nextQueuedDrop = Time.time + .25f;
            WeaponStation cargoStation = FindLoadedCargoStation();
            if (cargoStation == null)
            {
                queuedDrops = 0;
            }
            else if (cargoStation.SafetyIsOn(aircraft))
            {
                queuedDrops = 0;
                HudBus.Notice("sys", HudTone.Caution, "CARGO DROP STOPPED", "STATION SAFETY ACTIVE");
            }
            else if (cargoStation.Ready() && !cargoStation.SalvoInProgress)
            {
                int before = cargoStation.Ammo;
                cargoStation.LaunchMount(aircraft, null, default(GlobalPosition));
                if (cargoStation.Ammo < before) queuedDrops = Mathf.Max(0, queuedDrops - 1);
            }
        }

        float open = Open;

        foreach ((Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end) in parts)
            if (t != null && t.IsChildOf(transform))
            {
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, open));
                t.localRotation = rest * Quaternion.AngleAxis(angle * k, axis);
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
    private Aircraft carrier;
    private List<Collider> ours, theirs;
    private float expiresAt;

    internal void Bind(Aircraft host)
    {
        carrier = host;
        expiresAt = Time.time + Duration;
        theirs = GatherColliders(gameObject, null, 0f);
        ours = GatherColliders(host.gameObject, transform, ClearDistance);
        SetIgnore(true);
    }

    private void FixedUpdate()
    {
        if (carrier == null || Time.time >= expiresAt ||
            (transform.position - carrier.transform.position).sqrMagnitude > ClearDistance * ClearDistance)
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

// Built-in equipment the loadout chooses: the belly bay (fighter pair, Trident or cruise pallets) and the VLS
// silo pairs. Each choice is a marker mount; Hardpoint.SpawnMount instantiates its prefab under the carrier on every
// peer, and the marker tells this host what to switch on. The native loadout sync carries the choice, and
// SpawnWeapons fits the markers before OrganizeWeaponStations, where only switched-on batteries get a station.
internal sealed class MegaplaneOutfit : MonoBehaviour
{
    internal const string Bay = "bay", VlsForward = "vlsF", VlsAft = "vlsA", Trident = "trident", Cruise = "cruise";
    private static readonly string[] Groups = { Bay, VlsForward, VlsAft };

    private readonly Dictionary<string, MegaplaneOutfitMount> fitted = new Dictionary<string, MegaplaneOutfitMount>();
    private MegaplaneBay bay;
    private MegaplaneRailgun rail;
    private GameObject[] railArt, trapezeArt;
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
        rail = GetComponent<MegaplaneRailgun>();
        var railList = new List<GameObject>();
        var trapezeList = new List<GameObject>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("Railgun")) railList.Add(t.gameObject);
            else if (t.name.StartsWith("Trapeze") || t.name.StartsWith("FighterSlot_")) trapezeList.Add(t.gameObject);
            else if (liner == null && t.name == "FighterBay_Liner") liner = t.GetComponent<MeshFilter>();
        }
        railArt = railList.ToArray();
        trapezeArt = trapezeList.ToArray();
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
            bool trident = kind == Trident;
            bool cruise = kind == Cruise;
            bool fighters = kind != null && !trident && !cruise;
            foreach (GameObject art in railArt) if (art != null) art.SetActive(trident);
            foreach (GameObject art in trapezeArt) if (art != null) art.SetActive(fighters);
            if (rail != null) rail.enabled = trident;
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
        foreach (MegaplaneOutfitPart part in parts)
            if (part != null && part.Group == group) part.gameObject.SetActive(part.Kind == kind);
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
