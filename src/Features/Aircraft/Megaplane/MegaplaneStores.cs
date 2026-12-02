using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneStores
    {
        internal const string HaloMount = "AB_Paratroopers_x16", TenderMount = "VG_Skywell_Kit";
        internal const string GrozaTenderMount = "VG_Skywell_Groza", WingRemoraMount = "VG_Remora_GrozaWingBay";
        private const string Remora = "VG_Remora_ARM1_single", Manta = "VG_Manta_Wing", Scythe = "AAM2_double", GunPod = "gunpod_20mm";
        // Rows 0-5 keep their old meaning (saved loadouts and mission files list mounts by row); 6+ were appended.
        private const int Inboard = 0, Outboard = 1, CargoSlot = 2, TenderSlot = 3, TroopSlot = 4, DroneBaySlot = 5,
            BaySlot = 6, InboardAft = 7, OutboardAft = 8, VlsForwardSlot = 9, VlsAftSlot = 10, SlotCount = 11, LegacySlotCount = 6;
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
            Manta, Remora, "VG_Kestrel_Sled", Scythe, "AAM1_double", "AAM3_double", "AAM4_double",
            "RocketPod1_single", "AGM1_single", GunPod,
        };
        // Wing cells drop single rounds on a rail (MegaplaneWingBay.SetDropRails), so only MountedMissile stores fit:
        // no rocket pods or launchers, which would fire inside the closed cell.
        private static readonly string[] WingBayMounts =
        {
            WingRemoraMount, "AGM_heavy_single", "ARM1_single", "bomb_500_single", "bomb_250_glide_double",
            "bomb_cluster1_single", "bomb_penetrator1_mount",
        };

        private static WeaponMount Mount(Encyclopedia e, string key) => e.weaponMounts.FirstOrDefault(m => m != null && (m.jsonKey == key || m.name == key));

        internal static bool IsSpecialMount(WeaponMount mount) => mount != null && (mount.jsonKey is GrozaTenderMount or WingRemoraMount || MegaplaneOutfits.IsOutfit(mount));

        internal static void RegisterSpecialMounts(Encyclopedia encyclopedia)
        {
            foreach (WeaponMount mount in new[] { grozaTender, wingRemora }.Concat(outfits))
            {
                if (mount == null || Encyclopedia.WeaponLookup.ContainsKey(mount.jsonKey)) continue;
                if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
                if (!encyclopedia.IndexLookup.Contains(mount))
                {
                    ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
                    encyclopedia.IndexLookup.Add(mount);
                }
                Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
            }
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
            List<WeaponMount> cargo = e.weaponMounts.Where(m => m != null && !IsTender(m.jsonKey) && !m.Troops && m.prefab != null &&
                m.prefab.GetComponentInChildren<MountedCargo>(true) is MountedCargo c && c.cargo != null).ToList();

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

            List<WeaponMount> Options(params string[] keys) => keys.Select(k => Mount(e, k)).Where(m => m != null && m.prefab != null).ToList();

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
            string[] nl98 = Vls(0), r9 = Vls(1), vlsForward = nl98.Concat(r9).ToArray(), vlsAft = r9.Concat(nl98).ToArray();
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
                (InboardAft, new[] { "bomb_500_glide_single", "AGM_heavy_single" }), (Outboard, new[] { "AAM4_double", Scythe }),
                (OutboardAft, new[] { GunPod, "RocketPod1_single" }), (DroneBaySlot, new[] { "AGM_heavy_single" }),
                (VlsForwardSlot, vlsForward), (VlsAftSlot, vlsAft));
            parameters.loadouts = new List<Loadout> { Copy(invasion), invasion };
            parameters.StandardLoadouts = new[]
            {
                new StandardLoadout { Name = "CARGO / INVASION", loadout = Copy(invasion), FuelRatio = 1f },
                new StandardLoadout { Name = "DRONE / FIGHTER CARRIER", loadout = carrier, FuelRatio = 1f },
                new StandardLoadout { Name = "DESTROYER", loadout = destroyer, FuelRatio = 1f },
            };
            aircraft.gameObject.AddComponent<MegaplaneRamp>();
            Summary = string.Join(", ", manager.hardpointSets.Select(s => $"{s.name} x{s.hardpoints.Count} ({s.weaponOptions.Count(m => m != null)} options)"));
            Debug.Log("[Megaplane] stores: " + Summary + "; fit " + string.Join(" / ", invasion.weapons.Select(w => w != null ? w.jsonKey : "-")));
        }

        private static List<WeaponMount> Mounted(WeaponMount mount) => mount != null ? new List<WeaponMount> { mount } : new List<WeaponMount>();

        private static string BayKey(string kind) => MegaplaneOutfits.KeyPrefix + "Bay_" + kind;
        private static string VlsKey(string group, int kind) => kind < MegaplaneGuns.SiloKinds.Count
            ? MegaplaneOutfits.KeyPrefix + group + "_" + MegaplaneGuns.SiloKinds[kind].Kind : null;
        private static string[] Vls(int kind) => new[] { VlsKey(MegaplaneOutfit.VlsForward, kind), VlsKey(MegaplaneOutfit.VlsAft, kind) };
        private static List<WeaponMount> Outfits(string group) => outfits.Where(m => m.prefab.GetComponent<MegaplaneOutfitMount>().Group == group).ToList();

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
            options.AddRange(WingBayMounts.Skip(1).Select(k => Mount(e, k)).Where(m => m != null && m.prefab != null && !options.Contains(m) &&
                m.prefab.GetComponentInChildren<MountedMissile>(true) != null && m.prefab.GetComponentInChildren<MissileLauncher>(true) == null));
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
            foreach (var node in nodes.OrderBy(n => n.Key, StringComparer.Ordinal))
            {
                if (!node.Key.StartsWith(prefix, StringComparison.Ordinal) ||
                    (suffixes.Length > 0 && !suffixes.Any(s => node.Key.EndsWith(s, StringComparison.Ordinal)))) continue;
                Transform position = node.Value;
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

        private static WeaponMount Find(HardpointSet set, params string[] keys) =>
            keys.Select(key => set.weaponOptions.Find(m => m != null && m.jsonKey == key)).FirstOrDefault(m => m != null);

        // A preset: per row, the first of its keys that row offers (rows not named stay empty).
        private static Loadout Fit(WeaponManager manager, params (int Set, string[] Keys)[] rows)
        {
            HardpointSet[] sets = manager.hardpointSets;
            var preset = new Loadout { weapons = new List<WeaponMount>(new WeaponMount[sets.Length]) };
            foreach ((int set, string[] keys) in rows)
            {
                if (set >= sets.Length) continue;
                preset.weapons[set] = Find(sets[set], keys.Where(k => k != null).ToArray());
                if (keys.Length > 0 && keys[0] == Manta && (preset.weapons[set] == null || preset.weapons[set].jsonKey != Manta)) wantsManta.Add((preset, set));
            }
            return preset;
        }

        private static Loadout Copy(Loadout preset)
        {
            var copy = new Loadout { weapons = new List<WeaponMount>(preset.weapons) };
            wantsManta.AddRange(wantsManta.Where(w => w.Preset == preset).Select(w => (copy, w.Set)).ToList());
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
                if (set < preset.weapons.Count && template.Length > set && template[set].hardpoints.Count > 0) preset.weapons[set] = manta;
        }

        // One of the authored presets that this airbase and faction can arm, or null. Vanilla AI picks a random
        // mount per set, which hands the Groza random cargo, paratroops and strike stores that don't go together.
        internal static Loadout AiPreset(WeaponManager manager, Airbase airbase)
        {
            AircraftParameters parameters = manager.aircraft.definition.aircraftParameters;
            if (parameters == null || parameters.StandardLoadouts == null) return null;
            FactionHQ hq = airbase != null ? airbase.CurrentHQ : manager.aircraft.NetworkHQ;
            HardpointSet[] sets = manager.hardpointSets;
            List<StandardLoadout> legal = parameters.StandardLoadouts.Where(p => p != null && !p.disabled && p.loadout != null &&
                p.loadout.weapons.Count <= sets.Length && p.loadout.weapons.Select((m, i) => m == null || sets[i].weaponOptions.Contains(m) &&
                    WeaponChecker.MountAllowedHQ(m, hq) && (airbase == null || WeaponChecker.MountAllowedAirbase(m, airbase))).All(ok => ok)).ToList();
            return legal.Count == 0 ? null : new Loadout { weapons = new List<WeaponMount>(legal[UnityEngine.Random.Range(0, legal.Count)].loadout.weapons) };
        }

        internal static Loadout UpgradeLoadout(Loadout loadout, int slots)
        {
            if (loadout == null || slots != SlotCount) return loadout;
            List<WeaponMount> selection = UpgradeSelection(loadout.weapons, w => w != null ? w.jsonKey : null, w => w);
            return ReferenceEquals(selection, loadout.weapons) ? loadout : new Loadout { weapons = selection };
        }

        internal static List<SavedLoadout.SelectedMount> UpgradeSaved(List<SavedLoadout.SelectedMount> selection, int slots) => slots == SlotCount
            ? UpgradeSelection(selection, w => w.Key, w => new SavedLoadout.SelectedMount { Key = w.jsonKey }) : selection;

        private static List<T> UpgradeSelection<T>(List<T> selection, Func<T, string> key, Func<WeaponMount, T> wrap)
        {
            if (selection == null || selection.Count <= CargoSlot || selection.Count > SlotCount) return selection;
            bool misplacedTender = IsTender(key(selection[CargoSlot]));
            string tenderKey = selection.Count > TenderSlot ? key(selection[TenderSlot]) : null;
            bool replaceTender = grozaTender != null && (tenderKey == TenderMount ||
                misplacedTender && string.IsNullOrEmpty(tenderKey));
            bool replaceDrone = wingRemora != null && selection.Count > DroneBaySlot && key(selection[DroneBaySlot]) == Remora;
            if (selection.Count == SlotCount && !misplacedTender && !replaceTender && !replaceDrone) return selection;
            int rows = selection.Count;
            var upgraded = new List<T>(selection);
            while (upgraded.Count < SlotCount) upgraded.Add(default);
            if (misplacedTender) upgraded[CargoSlot] = default;
            if (replaceTender) upgraded[TenderSlot] = wrap(grozaTender);
            if (replaceDrone) upgraded[DroneBaySlot] = wrap(wingRemora);
            // A six-row fit from before the appended rows: one store loaded both pylon pairs, the bay came from the
            // (now retired) bay settings and the silos were always NL-98 forward, StratoLance aft.
            if (rows <= LegacySlotCount)
            {
                upgraded[InboardAft] = upgraded[Inboard];
                upgraded[OutboardAft] = upgraded[Outboard];
                upgraded[BaySlot] = Wrap(BayKey(MegaplaneSettings.LegacyBay), wrap);
                upgraded[VlsForwardSlot] = Wrap(VlsKey(MegaplaneOutfit.VlsForward, 0), wrap);
                upgraded[VlsAftSlot] = Wrap(VlsKey(MegaplaneOutfit.VlsAft, 1), wrap);
            }
            return upgraded;
        }

        private static T Wrap<T>(string key, Func<WeaponMount, T> wrap)
        {
            WeaponMount mount = outfits.Find(m => m.jsonKey == key);
            return mount != null ? wrap(mount) : default;
        }
    }

    internal sealed class MegaplaneRamp : MonoBehaviour
    {
        internal const float RampOpen = -23.6f, PetalOpen = 95f, BayDoorOpen = 60f;
        private BayDoor door;
        private WeaponManager manager;
        private float aisleFreeAt;
        private readonly List<(Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end)> parts =
            new List<(Transform, Quaternion, Vector3, float, float, float)>();
        internal float Open => door != null ? door.openAmount : 0f;

        private void Awake()
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "BS_HoldDoor") door = t.GetComponent<BayDoor>();
                else if (t.name == "Ramp") parts.Add((t, t.localRotation, Vector3.right, RampOpen, .48f, 1f));
                else if (t.name == "AftDoor_L") parts.Add((t, t.localRotation, Vector3.forward, -PetalOpen, 0f, .55f));
                else if (t.name == "AftDoor_R") parts.Add((t, t.localRotation, Vector3.forward, PetalOpen, 0f, .55f));
                else if (t.name == "BayDoor_L") parts.Add((t, t.localRotation, Vector3.forward, -BayDoorOpen, 0f, 1f));
                else if (t.name == "BayDoor_R") parts.Add((t, t.localRotation, Vector3.forward, BayDoorOpen, 0f, 1f));
            }
            manager = GetComponent<Aircraft>().weaponManager;
            if (manager != null) manager.OnWeaponsLoaded += FitCargo;
        }

        private void OnDestroy()
        {
            if (manager != null) manager.OnWeaponsLoaded -= FitCargo;
        }

        private void FitCargo()
        {
            HardpointSet row = manager.hardpointSets.FirstOrDefault(s => s.name == "CARGO HOLD");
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
                foreach (MountedCargo cargo in mount.GetComponentsInChildren<MountedCargo>(true))
                {
                    if (cargo.fired) continue;
                    // This hold uses a sequenced BayDoor. MountedCargo's native
                    // wait-until-open only applies to the Tarantula's CargoRamp.
                    cargo.railDelay = Mathf.Max(cargo.railDelay, MegaplaneStores.DoorSeconds + .15f);
                    cargo.railDirection = MountedCargo.RailDirection.Backward;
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

        internal void ReserveCargoRail(MountedCargo cargo)
        {
            if (door == null || cargo.cargoDoor != door) return;
            Vector3 forward = cargo.transform.forward;
            Vector3 railVelocity = cargo.transform.parent.TransformVector(cargo.railVector * cargo.railSpeed);
            float speed = -Vector3.Dot(railVelocity, forward);
            if (speed <= 0f) return;
            float distance = Mathf.Max(0f, Vector3.Dot(cargo.transform.position - door.transform.position, forward));
            float start = Mathf.Max(Time.time + cargo.railDelay, aisleFreeAt);
            cargo.railDelay = start - Time.time;
            aisleFreeAt = start + distance / speed + .35f;
        }

        private void Update()
        {
            if (door != null && Time.time < aisleFreeAt && door.openTimer < 1f) door.OpenDoor(2f);
            float open = Open;

            foreach ((Transform t, Quaternion rest, Vector3 axis, float angle, float start, float end) in parts)
                if (t != null && t.IsChildOf(transform))
                {
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, open));
                    t.localRotation = rest * Quaternion.AngleAxis(angle * k, axis);
                }
        }
    }
}

namespace BoscaliSummer.Features.Megaplane
{
    // The three berths converge on one ramp. Native RailLaunch reads railDelay
    // before its first await. Restore the normal value for the next rearm.
    [HarmonyPatch]
    internal static class MegaplaneCargoReleasePatch
    {
        // Fire calls RailLaunch once, after checking fired and the hardpoint's
        // attached part. Repeated fire and detached stores never reserve a slot.
        private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(MountedCargo), "RailLaunch",
            new[] { typeof(Unit), typeof(Unit) });
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MountedCargo __instance, Unit owner, out float? __state)
        {
            __state = null;
            if (owner is not Aircraft aircraft || !MegaplaneModule.Is(aircraft)) return;
            try
            {
                if (!aircraft.TryGetComponent(out MegaplaneRamp ramp)) return;
                __state = __instance.railDelay;
                ramp.ReserveCargoRail(__instance);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.CargoRail", e); }
        }

        private static void Postfix(MountedCargo __instance, float? __state)
        {
            if (__state.HasValue && __instance != null) __instance.railDelay = __state.Value;
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.InitializeWeaponManager))]
    internal static class MegaplaneLoadoutPatch
    {
        private static void Prefix(WeaponManager __instance)
        {
            Aircraft aircraft = __instance.aircraft;
            if (!MegaplaneModule.Is(aircraft)) return;
            MegaplaneStores.CompletePreset(aircraft.definition, __instance);
            Loadout fit = MegaplaneStores.UpgradeLoadout(aircraft.loadout, __instance.hardpointSets.Length);
            if (fit != aircraft.loadout) aircraft.Networkloadout = fit;
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    internal static class MegaplaneAiLoadoutPatch
    {
        private static void Postfix(WeaponManager __instance, Airbase parentAirbase, ref Loadout __result)
        {
            if (!MegaplaneModule.Is(__instance.aircraft)) return;
            try
            {
                Loadout preset = MegaplaneStores.AiPreset(__instance, parentAirbase);
                if (preset != null) __result = preset;
            }
            catch (Exception error) { PatchGuard.Report("Megaplane.AiLoadout", error); }
        }
    }

    [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), typeof(WeaponManager))]
    internal static class MegaplaneSavedLoadoutPatch
    {
        private static bool Prefix(SavedLoadout __instance, WeaponManager weaponManager, ref Loadout __result)
        {
            try
            {
                Aircraft aircraft = weaponManager.GetComponentInParent<Aircraft>(true);
                if (!MegaplaneModule.Is(aircraft)) return true;
                List<SavedLoadout.SelectedMount> normalized = MegaplaneStores.UpgradeSaved(__instance.Selected, weaponManager.hardpointSets.Length);
                if (ReferenceEquals(normalized, __instance.Selected)) return true;
                __result = new SavedLoadout { Selected = normalized }.CreateLoadout(weaponManager);
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report("Megaplane.SavedLoadout", error);
                return true;
            }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(WeaponManager), "StationExistsForWeaponInfo")]
    internal static class MegaplaneCargoStationPatch
    {
        private static bool Prefix(WeaponManager __instance, WeaponInfo weaponInfo, ref WeaponStation existingStation, ref bool __result)
        {
            Aircraft aircraft = __instance.aircraft;
            if (!MegaplaneModule.Is(aircraft)) return true;
            existingStation = weaponInfo == null ? null : System.Linq.Enumerable.FirstOrDefault(aircraft.weaponStations, s => s.WeaponInfo == weaponInfo);
            __result = existingStation != null;
            return false;
        }
    }
}
