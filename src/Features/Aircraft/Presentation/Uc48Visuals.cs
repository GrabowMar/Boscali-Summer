using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the UC-48.</summary>
internal static class Uc48Visuals
{
    private const string SkinName = "UC48_Skin_", ScarName = "UC48_SkinDmg_";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    // Names of the liveries and of the bundle's materials. A faction flies the first one that is its own.
    private static readonly string[] LiveryNames = { "Columbia", "BDF", "PALA", "Halyard" };

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();

    /// <summary>The table of the model's joints.</summary>
    internal static string Rig { get; private set; }

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null && Rig != null;
        }
    }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Uc48Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[UC48] " + Uc48Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = bundle.LoadAsset<GameObject>(Uc48Domain.AirframePrefabName);
        if (model != null) AssetStore.UseGameShaders(model);
        TextAsset rig = bundle.LoadAsset<TextAsset>(Uc48Domain.RigAssetName);
        Rig = rig != null ? rig.text : null;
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
        model = null;
        Rig = null;
        loaded = false;
        AssetStore.ReleaseBundle(Uc48Domain.BundleName, true);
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
        art.name = "UC48Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters stockParameters, AircraftParameters parameters)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("UC-48 found no aircraft skin on the donor.");
        Material clean = materials[SkinName + LiveryNames[0]], scarred = materials[ScarName + LiveryNames[0]];
        var paint = new Material(stock) { name = SkinName + "Live", hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, clean.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.Livery, clean.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.Normal, clean.GetTexture(ShaderIds.BumpMap));
        paint.SetTexture(ShaderIds.Metallic, clean.GetTexture(ShaderIds.MetallicGlossMap));
        paint.SetTexture(ShaderIds.AO, clean.GetTexture(ShaderIds.OcclusionMap));
        paint.SetTexture(ShaderIds.BasecolorDmg, scarred.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.NormalDmg, scarred.GetTexture(ShaderIds.BumpMap));

        var skins = new List<Renderer>(96);
        var slots = new List<byte>(96);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            Material[] all = r.sharedMaterials;
            bool painted = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || !all[i].name.StartsWith("UC48_", StringComparison.Ordinal)) continue;
                if (all[i].name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    all[i] = paint;
                    painted = true;
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
            if (painted) r.sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Uc48LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        AssetReferenceLiveryData any = stockParameters.liveries[0].assetReference;
        Faction[] factions = Resources.FindObjectsOfTypeAll<Faction>();
        parameters.liveries = new List<AircraftParameters.Livery>(LiveryNames.Length);
        for (int i = 0; i < LiveryNames.Length; i++)
        {
            int side = i == 2 ? 2 : i < 2 ? 0 : -1;
            Faction own = side < 0 ? null : Array.Find(factions, f => f != null && LiveryIndex(f.factionName) == side);
            parameters.liveries.Add(new AircraftParameters.Livery { name = LiveryNames[i], faction = own, assetReference = any });
        }
    }

    private static int LiveryIndex(string faction) =>
        string.IsNullOrEmpty(faction) ? -1
        : faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ? 2
        : faction.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
        : -1;

    internal static Texture Sheet(string liveryName, string faction)
    {
        int i = liveryName == null ? -1 : Array.IndexOf(LiveryNames, liveryName);
        if (i < 0) i = Mathf.Max(0, LiveryIndex(faction));
        return materials.TryGetValue(SkinName + LiveryNames[i], out Material sheet) ? sheet.GetTexture(ShaderIds.BaseMap) : null;
    }

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the UC-48 in the livery the player picked, or the faction's.</summary>
internal sealed class Uc48LiverySwapper : MonoBehaviour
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
        if (!hasApplied || !aircraft.NetworkLiveryKey.Equals(applied)) SyncFromNetworkKey();
    }

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        List<AircraftParameters.Livery> liveries = aircraft.definition.aircraftParameters.liveries;
        string name = key.Type == LiveryKey.KeyType.Builtin && key.Index >= 0 && key.Index < liveries.Count ? liveries[key.Index].name
            : key.Type == LiveryKey.KeyType.AppData ? key.AppDataName : null;
        string faction = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        Texture sheet = Uc48Visuals.Sheet(name, faction);
        applied = key;
        hasApplied = true;
        if (sheet == null) return;
        foreach (AirframeSkin part in parts)
            if (part != null) part.Paint(sheet);
    }
}
