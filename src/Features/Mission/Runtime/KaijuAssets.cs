using System;
using Mirage;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class KaijuAssets
{
    public const string NodeKey = "BS_KaijuNode";
    private const string Resource = "BoscaliSummer.Kaiju.kaiju.bundle";
    private const int NodePrefabHash = 0x4B4A4E31;

    private static GameObject body, spike, blister, node;
    private static bool loaded, nodeTried;
    private static ClientObjectManager registeredWith;
    private static NetworkIdentity[] nodeRegBuffer;

    // The model is not shipped at the moment; the menu leaves the kaiju out until a pack carries it again.
    public static bool Shipped => AssetStore.Has(Resource);
    public static GameObject Body => Load() ? body : null;
    public static GameObject Spike => Load() ? spike : null;
    public static GameObject Blister => Load() ? blister : null;

    public static GameObject Node
    {
        get
        {
            if (node == null && !nodeTried && GameAccess.EncyclopediaOrNull != null) { nodeTried = true; node = BuildNode(); }
            return node;
        }
    }

    public static void EnsureRegistered(bool force = false)
    {
        var networkManager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = networkManager != null ? networkManager.ClientObjectManager : null;
        if (objects == null || (objects == registeredWith && !force) || Node == null) return;
        NetworkIdentity identity = Node.GetComponent<NetworkIdentity>();
        if (identity == null) return;
        nodeRegBuffer ??= new[] { identity };
        nodeRegBuffer[0] = identity;
        objects.RegisterPrefabs(nodeRegBuffer, skipExisting: true);
        registeredWith = objects;
    }

    public static void Release()
    {
        if (registeredWith != null && node != null)
        {
            NetworkIdentity identity = node.GetComponent<NetworkIdentity>();
            if (identity != null) registeredWith.UnregisterPrefab(identity);
        }
        AssetStore.ReleaseBundle(Resource, true);
        if (node != null && node.transform.parent != null) UnityEngine.Object.Destroy(node.transform.parent.gameObject);
        body = spike = blister = node = null;
        nodeRegBuffer = null;
        loaded = nodeTried = false;
        registeredWith = null;
        KaijuBody.ReleaseCaches();
        KaijuBrain.ReleaseCaches();
    }

    private static bool Load()
    {
        if (loaded) return body != null;
        loaded = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 256 * 1024 * 1024);
            if (bundle == null)
            {
                Debug.LogWarning("[Kaiju] kaiju.bundle is not in the mounted asset packs; the kaiju stays off");
                return false;
            }
            foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
            {
                AssetStore.UseGameShaders(go);
                if (go.name == "KaijuBody") body = go;
                else if (go.name == "KaijuSpike") spike = go;
                else if (go.name == "KaijuBlister") blister = go;
            }
            Debug.Log("[Kaiju] kaiju.bundle loaded: body " + (body != null) + ", spike " + (spike != null) + ", blister " + (blister != null));
        }
        catch (Exception error) { Debug.LogError("[Kaiju] kaiju.bundle: " + error.Message); }
        return body != null;
    }

    private static GameObject BuildNode()
    {
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia == null) return null;
        BuildingDefinition donor = null;
        float best = float.MaxValue;
        foreach (BuildingDefinition def in encyclopedia.buildings)
        {
            if (def == null || def.unitPrefab == null || def.unitPrefab.GetComponent<Building>() == null) continue;
            GameObject p = def.unitPrefab;
            if (p.GetComponentsInChildren<UnitPart>(true).Length != 1 || p.GetComponentInChildren<Factory>(true) != null ||
                p.GetComponentInChildren<Turret>(true) != null || p.GetComponentInChildren<Radar>(true) != null) continue;
            float volume = def.length * def.width * def.height;
            if (volume > 0f && volume < best) { best = volume; donor = def; }
        }
        if (donor == null)
        {
            Debug.LogWarning("[Kaiju] no single-part building to clone as a hardpoint");
            return null;
        }

        var holder = new GameObject("KaijuTemplates");
        holder.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(holder);
        GameObject go = UnityEngine.Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = NodeKey;

        // Keep the registered donor BuildingDefinition (clones fail Encyclopedia lookup in Mirage DefinitionWriters)
        // and hide guard-node map clutter via KaijuBody.SuppressGuardMapIcons().
        Building building = go.GetComponent<Building>();
        building.capturable = false;
        building.wreckage = null;
        building.repairTime = 1e9f;

        Rigidbody rb = go.GetComponent<Rigidbody>();
        if (rb == null) rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        building.rb = rb;

        foreach (LODGroup lod in go.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(lod);
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);

        UnitPart part = go.GetComponentInChildren<UnitPart>(true);
        if (part != null)
        {
            part.damageEffects?.Clear();
            part.disintegrationEffects = Array.Empty<GameObject>();
            part.disintegrateObjects = Array.Empty<GameObject>();
            if (part.damageMaterial != null && part.damageMaterial.renderers != null)
                part.damageMaterial.renderers.Clear();
            part.transform.localPosition = Vector3.zero;
            part.gameObject.AddComponent<SphereCollider>().radius = 30f;
        }
        NetworkIdentity identity = go.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = NodePrefabHash;
        Debug.Log("[Kaiju] hardpoint template cloned from " + donor.jsonKey);
        return go;
    }
}
