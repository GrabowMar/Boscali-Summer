using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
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
            Transform[] all = GetComponentsInChildren<Transform>(true);
            railArt = all.Where(t => t.name.StartsWith("Railgun")).Select(t => t.gameObject).ToArray();
            trapezeArt = all.Where(t => t.name.StartsWith("Trapeze") || t.name.StartsWith("FighterSlot_")).Select(t => t.gameObject).ToArray();
            parts = GetComponentsInChildren<MegaplaneOutfitPart>(true);
            cruiseDoors = GetComponentsInChildren<MegaplaneCruiseDoor>(true);
            Transform hangar = all.FirstOrDefault(t => t.name == "FighterBay_Liner");
            if (hangar != null) liner = hangar.GetComponent<MeshFilter>();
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
                Transform anchor = current.transform.parent;
                if (!rows.Any(row => row.hardpoints.Any(hp => hp.transform == anchor && hp.GetMount() != null)))
                    Clear(current);
            }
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
}
