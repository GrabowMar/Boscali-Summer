using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the VX-77.</summary>
internal static class Vx77Visuals
{
    private const string SkinName = "VX77_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] LiveryNames = { "BDF Slate", "PALA Night" }; // BDF first, as the paint sheets below

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();
    private static Texture2D[] paintSheets;

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null;
        }
    }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Vx77Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[VX77] " + Vx77Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = bundle.LoadAsset<GameObject>(Vx77Domain.AirframePrefabName);
        if (model != null) AssetStore.UseGameShaders(model);
        foreach (Material material in bundle.LoadAllAssets<Material>())
        {
            AssetStore.UseGameShader(material);
            materials[material.name] = material;
        }
    }

    internal static void Release()
    {
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Vx77Domain.BundleName, true);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "VX77Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(Vx77Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Material stock = Cb43Visuals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("VX-77 found no aircraft skin on the donor.");

        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out Renderer r)) continue;
            Material[] all = r.sharedMaterials;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else Cb43Visuals.EnsureNonSkinPbrKeywords(all[i]);
            }
        }

        // The bundle lists its materials, not their textures: the paint comes off the two skins the author tool made.
        Material art = materials[SkinName], night = materials[SkinName + "_PALA"];
        Texture normal = art.GetTexture(ShaderIds.BumpMap), metal = art.GetTexture("_MetallicGlossMap"), occlusion = art.GetTexture("_OcclusionMap");
        Texture2D scars = AirframeInternals.Map(Vx77Domain.InternalsBundleName, "Damage");
        Texture2D dents = AirframeInternals.Map(Vx77Domain.InternalsBundleName, "NormalDmg");
        paintSheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)night.GetTexture(ShaderIds.BaseMap) };
        var paint = new Material(stock) { name = SkinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        Cb43Visuals.ResetSkinScalars(paint);
        paint.SetTexture("_Basecolor", paintSheets[0]);
        paint.SetTexture(ShaderIds.Livery, paintSheets[0]);
        paint.SetTexture("_Normal", normal);
        paint.SetTexture("_Metallic", metal);
        paint.SetTexture("_AO", occlusion);
        if (scars != null) paint.SetTexture("_BasecolorDmg", scars);
        if (dents != null) paint.SetTexture("_NormalDmg", dents);
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Vx77LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        AssetReferenceLiveryData any = parameters.liveries[0].assetReference;
        Faction[] factions = Resources.FindObjectsOfTypeAll<Faction>();
        parameters.liveries = new List<AircraftParameters.Livery>(LiveryNames.Length);
        for (int i = 0; i < LiveryNames.Length; i++)
        {
            Faction own = Array.Find(factions, f => f != null && LiveryIndex(f.factionName) == i);
            parameters.liveries.Add(new AircraftParameters.Livery { name = LiveryNames[i], faction = own, assetReference = any });
        }
    }

    private static int LiveryIndex(string faction) =>
        string.IsNullOrEmpty(faction) ? -1
        : faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ? 1
        : faction.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
        : -1;

    internal static Texture2D Sheet(string liveryName, string faction)
    {
        if (paintSheets == null) return null;
        int i = liveryName == null ? -1 : Array.IndexOf(LiveryNames, liveryName);
        if (i < 0) i = Mathf.Max(0, LiveryIndex(faction));
        return paintSheets[i];
    }

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the VX-77 in the livery the player picked, or the faction's.</summary>
internal sealed class Vx77LiverySwapper : MonoBehaviour
{
    private Aircraft aircraft;
    private AirframeSkin[] parts;
    private LiveryKey applied;
    private bool hasApplied;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        parts = GetComponentsInChildren<AirframeSkin>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update()
    {
        if (aircraft != null && (!hasApplied || !aircraft.NetworkLiveryKey.Equals(applied))) SyncFromNetworkKey();
    }

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        List<AircraftParameters.Livery> liveries = aircraft.definition.aircraftParameters.liveries;
        string name = key.Type == LiveryKey.KeyType.Builtin && key.Index >= 0 && key.Index < liveries.Count ? liveries[key.Index].name
            : key.Type == LiveryKey.KeyType.AppData ? key.AppDataName : null;
        string faction = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        Texture2D sheet = Vx77Visuals.Sheet(name, faction);
        applied = key;
        hasApplied = true;
        if (sheet == null) return;
        foreach (AirframeSkin part in parts)
            if (part != null) part.Paint(sheet);
    }
}
