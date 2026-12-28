using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Replaces the content pack's older Glaive missiles with the Glaive swarm canister, its mini-drones and racks, and makes
/// old loadout keys resolve to them.
/// </summary>
internal static class GlaiveDispenserStore
{
    private const int CarrierHash = 0x474C3244, MicroHash = 0x474C324D;

    private const string Single = "_AGM_heavy_single", Pair = "_CruiseMissile1_internalx2";

    // The content bundle is the source for the airframe and rack fit, never for a second selectable Glaive.
    internal static void Replace(List<INetworkDefinition> entries)
    {
        MissileDefinition donor = null;
        WeaponMount single = null, pair = null;
        foreach (INetworkDefinition entry in entries)
        {
            if (entry is MissileDefinition m && m.jsonKey == VanguardKeys.Glaive2S) donor = m;
            if (entry is not WeaponMount mount) continue;
            if (mount.jsonKey == VanguardKeys.Glaive2S + Single) single = mount;
            if (mount.jsonKey == VanguardKeys.Glaive2S + Pair) pair = mount;
        }
        entries.RemoveAll(entry => entry is MissileDefinition m && m.jsonKey is VanguardKeys.Glaive2A or VanguardKeys.Glaive2S ||
            entry is WeaponMount w && (w.jsonKey.StartsWith(VanguardKeys.Glaive2A + "_", System.StringComparison.Ordinal) ||
                                       w.jsonKey.StartsWith(VanguardKeys.Glaive2S + "_", System.StringComparison.Ordinal)));
        if (donor == null || single == null || pair == null)
            throw new System.InvalidOperationException("Glaive airframe or rack missing from content pack");

        GlaiveArt.Load(out GameObject body, out GameObject mini);
        MissileDefinition child = Clone(donor, mini, true);
        MissileDefinition carrier = Clone(donor, body, false);
        carrier.unitPrefab.GetComponent<GlaiveDispenser>().Payload = child;
        WeaponMount sled = BuildMount(single, VanguardKeys.Glaive2DMount, carrier);
        WeaponMount bay = BuildMount(pair, VanguardKeys.Glaive2DPair, carrier);
        entries.Add(carrier);
        entries.Add(child);
        entries.Add(sled);
        entries.Add(bay);
    }

    // The bundled hardpoint manifest and saved loadouts use the donor keys; resolve them to the canonical instances.
    internal static void RegisterAliases()
    {
        if (!Encyclopedia.Lookup.TryGetValue(VanguardKeys.Glaive2D, out UnitDefinition carrier) ||
            !Encyclopedia.WeaponLookup.TryGetValue(VanguardKeys.Glaive2DMount, out WeaponMount sled) ||
            !Encyclopedia.WeaponLookup.TryGetValue(VanguardKeys.Glaive2DPair, out WeaponMount bay)) return;
        foreach (string key in new[] { VanguardKeys.Glaive2A, VanguardKeys.Glaive2S })
        {
            Encyclopedia.Lookup[key] = carrier;
            Encyclopedia.WeaponLookup[key + Single] = sled;
            Encyclopedia.WeaponLookup[key + Pair] = bay;
        }
    }

    private static WeaponMount BuildMount(WeaponMount source, string key, MissileDefinition carrier)
    {
        WeaponMount mount = Object.Instantiate(source);
        mount.name = mount.jsonKey = key;
        mount.prefab = RuntimeStores.Template(source.prefab, key);
        mount.info = carrier.unitPrefab.GetComponent<Missile>().GetWeaponInfo();
        mount.mountName = mount.info.weaponName;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = mount.info;
            Transform old = station.transform.Find("VanguardVisual");
            Transform visual = Object.Instantiate(carrier.unitPrefab.transform.Find("VanguardVisual"), station.transform, false);
            visual.name = "VanguardVisual";
            if (old == null) continue;
            visual.localPosition = old.localPosition;
            Object.DestroyImmediate(old.gameObject);
        }
        AirframePrefabBank.SanitizeColorableMounts(mount.prefab);
        return mount;
    }

    private static MissileDefinition Clone(MissileDefinition donor, GameObject art, bool micro)
    {
        string key = micro ? VanguardKeys.GlaiveMicro : VanguardKeys.Glaive2D;
        GameObject prefab = RuntimeStores.Template(donor.unitPrefab, key);
        Missile m = prefab.GetComponent<Missile>();
        prefab.GetComponent<NetworkIdentity>().PrefabHash = micro ? MicroHash : CarrierHash;
        Object.DestroyImmediate(prefab.GetComponent<MissileSeeker>());
        Transform old = prefab.transform.Find("VanguardVisual");
        if (art != null)
        {
            if (old != null) Object.DestroyImmediate(old.gameObject);
            art.transform.SetParent(prefab.transform, false);
            art.name = "VanguardVisual";
            foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = prefab.layer;
        }
        else if (old != null)
        {
            foreach (Gun gun in old.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(gun.gameObject);
            if (micro) old.localScale *= .15f;
        }

        // The donor has a disabled legacy collider ahead of the live box. Clients disable the first collider.
        foreach (Collider c in prefab.GetComponents<Collider>())
            if (!c.enabled) Object.DestroyImmediate(c);

        var info = Object.Instantiate(m.GetWeaponInfo());
        var definition = Object.Instantiate(donor);
        info.name = "WI_" + key;
        definition.name = definition.jsonKey = key;
        definition.unitName = info.weaponName = micro ? "Glaive Mini" : GlaiveSwarm.Name;
        info.shortName = micro ? "MINI" : "GLAIVE";
        definition.description = info.description = micro ? "Autonomous Glaive mini-drone." : GlaiveSwarm.Description;
        definition.value = info.costPerRound = micro ? .02f : VanguardPrices.Munition(key);
        definition.unitPrefab = info.weaponPrefab = prefab;
        info.blastDamage = m.blastYield = micro ? GlaiveSwarm.Blast : 0f;
        info.pierceDamage = m.pierceDamage = micro ? GlaiveSwarm.Pierce : 0f;
        m.definition = definition;
        m.info = info;
        m.impactFuse = true;
        if (micro)
        {
            definition.width = .5f;
            definition.length = .25f;
            definition.height = .1f;
            definition.mass = info.massPerRound = m.mass = 1f;
            info.pK = .15f;
            BoxCollider box = prefab.GetComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = new Vector3(.8f, .4f, .7f);
            m.armorProperties = new ArmorProperties { fireTolerance = .1f, pierceTolerance = .1f, blastTolerance = .1f };
            // Mini-drones use arcade movement and the game's own damage, collision and replication paths.
            m.motors = System.Array.Empty<Missile.Motor>();
            m.flightSound = null;
            m.finArea = 0f;
            m.torque = 0f;
            prefab.GetComponent<Rigidbody>().useGravity = false;
            m.seeker = prefab.AddComponent<GlaiveMini>();
        }
        else
        {
            m.seeker = prefab.AddComponent<GlaiveDispenser>();
            prefab.AddComponent<GlaiveRig>();
        }
        m.seeker.missile = m;
        m.seeker.triggerMissileWarning = false;
        return definition;
    }
}
